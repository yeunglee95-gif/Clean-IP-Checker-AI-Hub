using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace AIHub
{
    internal class GateResult
    {
        public bool Pass, AdapterOk, RouteOk, IpOk, CountryOk;
        public string Adapter = "Not checked", Route = "Not checked";
        public string Ip = "Not checked", Country = "Not checked", Reason = "";
    }

    internal static partial class Gate
    {
        // Reading the routing table does not send packets to these destinations.
        // Sample both halves of the IPv4 address space to account for split defaults.
        static readonly IPAddress Low = IPAddress.Parse("1.1.1.1");
        static readonly IPAddress High = IPAddress.Parse("208.67.222.222");
        static readonly IPAddress V6 = IPAddress.Parse("2606:4700:4700::1111");
        static readonly object LookupLock = new object();

        sealed class Route
        {
            public int Index;
            public IPAddress Local, Remote;
        }

        sealed class Location
        {
            public string ip { get; set; }
            public string country { get; set; }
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
            NetworkInterface tun = null;
            NetworkInterface[] adapters = NetworkInterface.GetAllNetworkInterfaces();
            foreach (NetworkInterface n in adapters)
                if (n.OperationalStatus == OperationalStatus.Up &&
                    n.Name.Equals("Mihomo", StringComparison.OrdinalIgnoreCase)) tun = n;
            if (tun == null) return null;

            IPInterfaceProperties properties = tun.GetIPProperties();
            IPAddress local = null;
            foreach (UnicastIPAddressInformation u in properties.UnicastAddresses)
                if (u.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(u.Address) && !u.Address.Equals(IPAddress.Any))
                { local = u.Address; break; }
            if (local == null) { r.Adapter = "No IPv4"; return null; }
            r.Adapter = "Mihomo up";
            r.AdapterOk = true;
            r.Route = "Unverified";
            r.Reason = "Check that Clash Verge routes internet traffic through Mihomo.";
            int index = properties.GetIPv4Properties().Index;
            if (Selected(Low) != index || Selected(High) != index ||
                (endpoint != null && Selected(endpoint) != index))
            { r.Route = "Outside Mihomo"; return null; }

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
            r.Route = "Via Mihomo";
            r.RouteOk = true;
            return new Route { Index = index, Local = local };
        }

        static string Lookup(Route route)
        {
            // No redirect, system HTTP proxy, cache or recycled connection. Check
            // the resolved server route and bind this request to the TUN address.
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create("https://ipinfo.io/json");
            request.Proxy = null;
            request.Accept = "application/json";
            request.UserAgent = "AIHub/1.0";
            request.Timeout = request.ReadWriteTimeout = 7000;
            request.AllowAutoRedirect = request.KeepAlive = false;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.ConnectionGroupName = Guid.NewGuid().ToString("N");
            ServicePoint point = request.ServicePoint;
            BindIPEndPoint oldBind = point.BindIPEndPointDelegate;
            point.BindIPEndPointDelegate = delegate(ServicePoint p, IPEndPoint dest, int retry) {
                if (retry != 0 || dest.AddressFamily != AddressFamily.InterNetwork ||
                    Selected(dest.Address) != route.Index)
                    throw new IOException("No verified route to lookup server");
                route.Remote = dest.Address;
                return new IPEndPoint(route.Local, 0);
            };
            try
            {
                using (HttpWebResponse reply = (HttpWebResponse)request.GetResponse())
                {
                    if (reply.StatusCode != HttpStatusCode.OK || reply.ContentLength > 8192)
                        throw new IOException("Unexpected lookup response");
                    using (var reader = new StreamReader(reply.GetResponseStream(), Encoding.UTF8))
                    {
                        char[] data = new char[8193];
                        int count = reader.ReadBlock(data, 0, data.Length);
                        if (count >= data.Length) throw new IOException("Oversize response");
                        return new string(data, 0, count);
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
            lock (LookupLock) return Evaluate(allowed, ReadRoute, Lookup);
        }

        static GateResult Evaluate(string[] allowed, Func<GateResult, IPAddress, Route> read,
                                   Func<Route, string> lookup)
        {
            var r = new GateResult();
            try
            {
                Route start = read(r, null);
                if (start == null) return r;
                if (allowed == null || allowed.Length == 0)
                { r.Reason = "Add an approved exit address before checking."; return r; }
                r.Reason = "Could not verify your exit with IPinfo over HTTPS. Try again.";
                string json = lookup(start);
                if (start.Remote == null) return r;
                Route end = read(r, start.Remote);
                if (end == null) return r;
                if (start.Index != end.Index || !start.Local.Equals(end.Local))
                {
                    r.RouteOk = false;
                    r.Route = "Route changed";
                    r.Reason = "Your connection changed during the check. Try again.";
                    return r;
                }
                r.Reason = "IPinfo returned incomplete location data. Try again.";
                var value = new JavaScriptSerializer { MaxJsonLength = 8192 }.Deserialize<Location>(json);
                IPAddress ip;
                if (value == null || !IPAddress.TryParse(value.ip, out ip) ||
                    ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != value.ip) return r;
                r.Ip = value.ip;
                r.IpOk = Array.IndexOf(allowed, r.Ip) >= 0;
                if (value.country != null && value.country.Length == 2)
                {
                    r.CountryOk = value.country == "US";
                    r.Country = r.CountryOk ? "United States" : value.country;
                }
                if (!r.IpOk) r.Reason = "Select your approved server in Clash Verge and check again.";
                else if (!r.CountryOk) r.Reason = "A US location could not be confirmed. Check your connection.";
                else if (r.AdapterOk && r.RouteOk)
                {
                    r.Pass = true;
                    r.Reason = "Your approved US exit was verified.";
                }
            }
            catch (Exception)
            {
                if (String.IsNullOrEmpty(r.Reason)) r.Reason = "Network check unavailable. Try again.";
            }
            return r;
        }
    }
}
