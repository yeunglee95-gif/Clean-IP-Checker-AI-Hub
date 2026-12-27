using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AIHub
{
    internal class GateResult
    {
        internal readonly Findings Details = new Findings();
        public bool Pass, AdapterOk, RouteOk, IpOk, CountryOk;
        public string Adapter = "Not checked", Route = "Not checked";
        public string Ip = "Not checked", Country = "Not checked", Reason = "";
        // Raw exit identity from the primary location lookup, used by the DNS
        // check to compare resolver networks with the actual exit network.
        public string ExitCountry = "", ExitOrg = "";
    }

    internal static partial class Gate
    {
        // Reading the routing table does not send packets to these destinations.
        // Sample both halves of the IPv4 address space to account for split defaults.
        static readonly IPAddress Low = IPAddress.Parse("1.1.1.1");
        static readonly IPAddress High = IPAddress.Parse("208.67.222.222");
        static readonly IPAddress V6 = IPAddress.Parse("2606:4700:4700::1111");
        static readonly SemaphoreSlim LookupLock = new SemaphoreSlim(1, 1);
        // ServicePoint delegates are shared by host, including across cancelled runs.
        static readonly ConcurrentDictionary<string, SemaphoreSlim> BindLocks =
            new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);

        sealed class Route
        {
            public int Index;
            public IPAddress Local, Remote;
        }

        // Clash Verge has shipped the Mihomo TUN adapter under both "Mihomo" and
        // "Meta" (description "Meta Tunnel" / Wintun). Match only those names or
        // descriptions, never an arbitrary VPN or physical adapter.
        static bool IsTun(NetworkInterface n)
        {
            string name = n.Name ?? "";
            string description = n.Description ?? "";
            if (name.Equals("Mihomo", StringComparison.OrdinalIgnoreCase)) return true;
            bool clashName = name.Equals("Meta", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("Clash", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("ClashTUN", StringComparison.OrdinalIgnoreCase) ||
                             name.Equals("Clash Verge", StringComparison.OrdinalIgnoreCase);
            if (clashName &&
                (description.IndexOf("Tunnel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 description.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return description.IndexOf("Meta Tunnel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   description.IndexOf("Mihomo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   description.IndexOf("Clash", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        sealed class Location
        {
            public string ip { get; set; }
            public string country { get; set; }
            public string country_iso { get; set; }
            public string city { get; set; }
            public string org { get; set; }
            public string asn { get; set; }
            public string asn_org { get; set; }
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern uint GetBestInterfaceEx([In] byte[] destination, out int index);

        static int Selected(IPAddress address)
        {
            SocketAddress socket = new IPEndPoint(address, 443).Serialize();
            byte[] bytes = new byte[socket.Size];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = socket[i];
            int index;
            uint error = GetBestInterfaceEx(bytes, out index);
            // No IPv6 route is acceptable. Failure to read the table is not.
            if (address.AddressFamily == AddressFamily.InterNetworkV6 &&
                (error == 1231 || error == 1232 || error == 1168)) return -1;
            if (error != 0 || index <= 0) throw new IOException("Route unavailable");
            return index;
        }

        static Route ReadRoute(GateResult r, IPAddress endpoint)
        {
            r.AdapterOk = r.RouteOk = false;
            r.Adapter = "Not active";
            r.Route = "Not checked";
            r.Reason = "Turn on TUN mode in Clash Verge and check again.";
            NetworkInterface tun = null, present = null;
            NetworkInterface[] adapters = NetworkInterface.GetAllNetworkInterfaces();
            foreach (NetworkInterface n in adapters)
            {
                if (!IsTun(n)) continue;
                if (present == null) present = n;
                if (n.OperationalStatus == OperationalStatus.Up) { tun = n; break; }
            }
            if (tun == null)
            {
                if (present != null) r.Adapter = present.Name + " " + present.OperationalStatus;
                return null;
            }

            IPInterfaceProperties properties = tun.GetIPProperties();
            IPAddress local = null;
            foreach (UnicastIPAddressInformation u in properties.UnicastAddresses)
                if (u.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(u.Address) && !u.Address.Equals(IPAddress.Any))
                { local = u.Address; break; }
            if (local == null) { r.Adapter = tun.Name + " has no IPv4"; return null; }
            r.Adapter = tun.Name + " up";
            r.AdapterOk = true;
            r.Route = "Unverified";
            r.Reason = "Check that Clash Verge routes internet traffic through " + tun.Name + ".";
            int index = properties.GetIPv4Properties().Index;
            if (Selected(Low) != index || Selected(High) != index ||
                (endpoint != null && Selected(endpoint) != index))
            { r.Route = "Outside " + tun.Name; return null; }

            // Reject an active global IPv6 route outside the tunnel.
            bool hasV6 = false;
            foreach (NetworkInterface n in adapters)
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        (u.Address.GetAddressBytes()[0] & 0xe0) == 0x20) hasV6 = true;
            }
            if (hasV6)
            {
                int via = Selected(V6);
                if (via > 0 && (!tun.Supports(NetworkInterfaceComponent.IPv6) ||
                               via != properties.GetIPv6Properties().Index))
                {
                    r.Route = "IPv6 outside TUN";
                    r.Reason = "Check IPv6 routing in Clash Verge and try again.";
                    return null;
                }
            }
            r.Route = "Via " + tun.Name;
            r.RouteOk = true;
            return new Route { Index = index, Local = local };
        }

        static string ReadHttps(Route route, string address, int timeout, CancellationToken token)
        {
            return ReadHttps(route, address, null, timeout, 32768, token);
        }

        static string ReadHttps(Route route, string address, string postBody, int timeout, int maxLength, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (maxLength < 1024) maxLength = 1024;
            if (maxLength > 262144) maxLength = 262144;
            using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None))
            {
                budget.CancelAfter(timeout);
                var guard = BindLocks.GetOrAdd(new Uri(address).Authority, host => new SemaphoreSlim(1, 1));
                guard.Wait(budget.Token);
                try { return ReadBound(route, address, postBody, timeout, maxLength, budget.Token); }
                finally { guard.Release(); }
            }
        }

        static string ReadBound(Route route, string address, string postBody, int timeout, int maxLength, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // No redirect, system HTTP proxy, cache or recycled connection. Check
            // the resolved server route and bind this request to the TUN address.
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
            request.Proxy = null;
            request.Accept = address.EndsWith("/trace") ? "text/plain" : "application/json";
            request.UserAgent = "AIHub/1.2";
            request.Timeout = request.ReadWriteTimeout = timeout;
            request.AllowAutoRedirect = request.KeepAlive = false;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.ConnectionGroupName = Guid.NewGuid().ToString("N");
            byte[] payload = null;
            if (postBody != null)
            {
                if (postBody.Length > 4096) throw new IOException("Oversize request body");
                payload = Encoding.UTF8.GetBytes(postBody);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.ContentLength = payload.Length;
            }
            ServicePoint point = request.ServicePoint;
            BindIPEndPoint oldBind = point.BindIPEndPointDelegate;
            point.BindIPEndPointDelegate = delegate(ServicePoint p, IPEndPoint dest, int retry) {
                token.ThrowIfCancellationRequested();
                if (retry != 0 || dest.AddressFamily != AddressFamily.InterNetwork ||
                    Selected(dest.Address) != route.Index)
                    throw new IOException("No verified route to lookup server");
                route.Remote = dest.Address;
                return new IPEndPoint(route.Local, 0);
            };
            try
            {
                // Abort pending I/O too, including reads after the response headers.
                using (token.Register(() => { try { request.Abort(); } catch (Exception) { } }))
                {
                    if (payload != null)
                    {
                        using (Stream body = request.GetRequestStream())
                            body.Write(payload, 0, payload.Length);
                    }
                    using (HttpWebResponse reply = (HttpWebResponse)request.GetResponse())
                    {
                        if (reply.StatusCode != HttpStatusCode.OK || reply.ContentLength > maxLength)
                            throw new IOException("Unexpected lookup response");
                        using (var reader = new StreamReader(reply.GetResponseStream(), Encoding.UTF8))
                        {
                            char[] data = new char[maxLength + 1];
                            int count = reader.ReadBlock(data, 0, data.Length);
                            token.ThrowIfCancellationRequested();
                            if (count >= data.Length) throw new IOException("Oversize response");
                            return new string(data, 0, count);
                        }
                    }
                }
            }
            finally
            {
                point.BindIPEndPointDelegate = oldBind;
                point.CloseConnectionGroup(request.ConnectionGroupName);
            }
        }

        internal static GateResult Check(string[] allowed)
        {
            return Check(allowed, CancellationToken.None);
        }

        internal static GateResult Check(string[] allowed, CancellationToken token)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None))
            {
                // Keep the partial result so completed local checks and measurements
                // remain visible if a slow probe hits the deadline.
                var result = new GateResult();
                deadline.CancelAfter(20000);
                try
                {
                    LookupLock.Wait(deadline.Token);
                    try
                    {
                        Evaluate(allowed, result, deadline.Token);
                        deadline.Token.ThrowIfCancellationRequested();
                        return result;
                    }
                    finally { LookupLock.Release(); }
                }
                catch (OperationCanceledException)
                {
                    result.Pass = false;
                    if (String.IsNullOrEmpty(result.Reason))
                        result.Reason = token.IsCancellationRequested
                            ? "Check cancelled. Check again." : "Network check timed out. Try again.";
                    return result;
                }
            }
        }

        // Refresh fields shown by the UI from the same route used for the decision.
        static Route Snapshot(GateResult r, Route previous, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Route now;
            try
            {
                now = ReadRoute(r, previous == null ? null : previous.Remote);
                if (now != null && previous != null &&
                    (now.Index != previous.Index || !now.Local.Equals(previous.Local)))
                {
                    r.RouteOk = false;
                    r.Route = "Route changed";
                    r.Reason = "Your connection changed during the check. Try again.";
                    now = null;
                }
            }
            finally { LocalChecks.Run(r); }
            token.ThrowIfCancellationRequested();
            if (now == null) return null;
            if (r.Details.Get("core").State != "pass")
            { r.Reason = r.Details.Get("core").Text; return null; }
            return now;
        }

        static Location LookupLocation(Route route, bool backup, CancellationToken token)
        {
            try
            {
                route.Remote = null;
                string json = ReadHttps(route, backup ? "https://ifconfig.co/json" : "https://ipinfo.io/json",
                                        5500, token);
                if (route.Remote == null) return null;
                var data = new JavaScriptSerializer { MaxJsonLength = 32768 }.Deserialize<Location>(json);
                if (data == null) return null;
                if (backup)
                {
                    data.country = data.country_iso;
                    // ifconfig.co splits the network identity into ASN and organization.
                    string asn = (data.asn ?? "").Trim();
                    string asnOrg = (data.asn_org ?? "").Trim();
                    if (asn.Length > 0 && asnOrg.Length > 0)
                        data.org = asn.StartsWith("AS", StringComparison.OrdinalIgnoreCase) ? asn + " " + asnOrg : "AS" + asn + " " + asnOrg;
                    else data.org = null;
                }
                if (data.country != null) data.country = data.country.Trim().ToUpperInvariant();
                if (data.country == null || data.country.Length != 2 ||
                    data.country[0] < 'A' || data.country[0] > 'Z' ||
                    data.country[1] < 'A' || data.country[1] > 'Z') data.country = null;
                if (data.org != null)
                {
                    data.org = data.org.Trim();
                    bool validOrg = data.org.Length > 0 && data.org.Length <= 100;
                    if (validOrg) foreach (char c in data.org) if (Char.IsControl(c)) { validOrg = false; break; }
                    if (!validOrg) data.org = null;
                }
                if (data.city != null)
                {
                    data.city = data.city.Trim();
                    bool validCity = data.city.Length > 0 && data.city.Length <= 64;
                    if (validCity) foreach (char c in data.city) if (Char.IsControl(c)) { validCity = false; break; }
                    if (!validCity) data.city = null;
                }
                IPAddress address;
                if (!IPAddress.TryParse(data.ip, out address) ||
                    (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != data.ip))
                    data.ip = null;
                return data;
            }
            catch (Exception)
            {
                token.ThrowIfCancellationRequested();
                return null;
            }
        }

        static GateResult Evaluate(string[] allowed, GateResult r, CancellationToken token)
        {
            try
            {
                Route start = Snapshot(r, null, token);
                if (start == null) return r;
                if (allowed == null || allowed.Length == 0)
                { r.Reason = "Add an approved exit address before checking."; return r; }
                Location value = LookupLocation(start, false, token);
                if (Snapshot(r, start, token) == null) return r;
                // An explicit disagreement must never be discarded by trying the backup.
                if (value == null || ((value.ip == null || value.country == null) &&
                    (value.ip == null || Array.IndexOf(allowed, value.ip) >= 0) &&
                    (value.country == null || value.country == "US")))
                {
                    string firstIp = value == null ? null : value.ip;
                    value = LookupLocation(start, true, token);
                    if (Snapshot(r, start, token) == null) return r;
                    if (firstIp != null && value != null && value.ip != null && firstIp != value.ip)
                    { r.Reason = "The HTTPS checks reported different addresses. Check again."; return r; }
                }
                r.Reason = "No valid public IPv4 address was confirmed over HTTPS. Try again.";
                if (value == null) return r;
                if (value.country != null)
                {
                    r.CountryOk = value.country == "US";
                    r.Country = r.CountryOk ? "United States" : value.country;
                    if (!String.IsNullOrEmpty(value.city)) r.Country += "  \u00B7  " + value.city;
                }
                IPAddress ip;
                if (!IPAddress.TryParse(value.ip, out ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                    return r;
                r.Ip = value.ip;
                r.ExitCountry = value.country ?? "";
                r.ExitOrg = value.org ?? "";
                token.ThrowIfCancellationRequested();
                Stability.Check(r);
                r.IpOk = Array.IndexOf(allowed, r.Ip) >= 0;
                if (!r.IpOk) r.Reason = "Select your approved server in Clash Verge and check again.";
                else if (!r.CountryOk) r.Reason = "A US location could not be confirmed. Check your connection.";
                else if (r.AdapterOk && r.RouteOk)
                {
                    r.Reason = "Additional diagnostics could not finish. Check again.";
                    MoreChecks(r,start,token);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                if (String.IsNullOrEmpty(r.Reason)) r.Reason = "Network check unavailable. Try again.";
            }
            return r;
        }
    }
}

