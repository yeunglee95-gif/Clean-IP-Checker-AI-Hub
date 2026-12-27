using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AIHub
{
    // Route-bound HTTPS fetcher supplied by Gate. Returns the response body, or
    // null when the tunnel changed, the request failed, or the timeout elapsed.
    internal delegate string GateFetch(string address, string postBody, CancellationToken token, int timeout, int maxLength);

    internal static class Probe
    {
        static readonly IPAddress Sample = IPAddress.Parse("1.1.1.1");
        static bool Ready(IPAddress local, Func<IPAddress, bool> viaTun)
        {
            return local != null && local.AddressFamily == AddressFamily.InterNetwork &&
                !local.Equals(IPAddress.Any) && !IPAddress.IsLoopback(local) && viaTun(Sample);
        }

        // Windows can use a cached answer. End the wait after two seconds even if
        // the system resolver is still working, and observe any subsequent error.
        static IPAddress[] Resolve(string host)
        {
            Task<IPAddress[]> t = System.Net.Dns.GetHostAddressesAsync(host);
            if (t.Wait(2000)) return t.Result;
            t.ContinueWith(x => GC.KeepAlive(x.Exception), TaskContinuationOptions.OnlyOnFaulted);
            return new IPAddress[0];
        }

        // ------------------------------------------------------------------
        // DNS leak probe, modeled on the Cleanip.io DNS section check.
        //
        // Cleanip opens a short-lived probe session (random names under
        // <uuid>.dp.cleanip.io), triggers DNS lookups from the browser, and
        // reads which recursive resolvers reached the authoritative servers.
        // AI Hub uses the same public probe endpoints: it fires equivalent
        // dns-prefetch lookups through the normal Windows resolver (the path
        // that can bypass TUN), starts an HTTPS "fetch" for each fetch name
        // through the tunnel (so Clash fake-IP mode resolves it upstream), then
        // reads the resolver list. Resolver IPs are classified with IPQuery
        // metadata plus the same public-DNS provider table Cleanip uses, and
        // compared with the exit network. The result is advisory (warn), never
        // a launch blocker: leakage can depend on which app performs the lookup.
        // ------------------------------------------------------------------

        sealed class DnsStart
        {
            public bool ok { get; set; }
            public string uuid { get; set; }
            public string probeHost { get; set; }
            public string[] prefixes { get; set; }
            public DnsMethods methods { get; set; }
        }
        sealed class DnsMethods
        {
            public string[] prefetch { get; set; }
            public string[] fetch { get; set; }
        }
        sealed class DnsResult
        {
            public bool ok { get; set; }
            public bool? cancelled { get; set; }
            public DnsHealth health { get; set; }
            public DnsCoverage coverage { get; set; }
            public string[] resolverIps { get; set; }
            public DnsEvent[] events { get; set; }
            public Dictionary<string, string> resolverPtr { get; set; }
            public Dictionary<string, string[]> resolverMethods { get; set; }
            public Dictionary<string, DnsPop> resolverPops { get; set; }
            public DnsDnssecProbe dnssecProbe { get; set; }
            public DnsEcs[] ecs { get; set; }
        }
        sealed class DnsHealth { public string status { get; set; } }
        sealed class DnsCoverage
        {
            public DnsCoveragePart prefetch { get; set; }
            public DnsCoveragePart fetch { get; set; }
        }
        sealed class DnsCoveragePart
        {
            public int observed { get; set; }
            public int planned { get; set; }
        }
        sealed class DnsEvent { public string resolver_ip { get; set; } }
        sealed class DnsPop
        {
            public string scope { get; set; }
            public string city { get; set; }
            public string country { get; set; }
        }
        sealed class DnsDnssecProbe { public string pathVerdict { get; set; } public bool? settled { get; set; } }
        sealed class DnsEcs
        {
            public string cidr { get; set; }
            public string anchor { get; set; }
            public string resolver_ip { get; set; }
        }

        sealed class IpQueryInfo
        {
            public string ip { get; set; }
            public IpQueryIsp isp { get; set; }
            public IpQueryLocation location { get; set; }
            public IpQueryRisk risk { get; set; }
        }
        sealed class IpQueryIsp
        {
            public string asn { get; set; }
            public string org { get; set; }
            public string isp { get; set; }
        }
        sealed class IpQueryLocation
        {
            public string country_code { get; set; }
        }
        sealed class IpQueryRisk
        {
            public bool is_mobile { get; set; }
            public bool is_datacenter { get; set; }
            public bool is_vpn { get; set; }
            public bool is_proxy { get; set; }
            public bool is_tor { get; set; }
        }
        sealed class IpInfoOrg
        {
            public string ip { get; set; }
            public string country { get; set; }
            public string org { get; set; }
        }

        sealed class ResolverMeta
        {
            public string Country = "", Org = "", Type = "";
            public int Asn;
            public bool Hosting, Mobile, Resolved;
        }
        sealed class ResolverRow
        {
            public string Ip = "", Ptr = "", Methods = "", Country = "", Org = "", Type = "";
            public string PublicName = "", PublicHome = "";
            public int Asn;
            public IPAddress Address;
        }
        sealed class DnsProvider
        {
            public readonly string Name, Home;
            public readonly int[] Asns;
            public readonly string[] Prefixes;
            public DnsProvider(string name, string home, int[] asns, string[] prefixes)
            { Name = name; Home = home ?? ""; Asns = asns ?? new int[0]; Prefixes = prefixes ?? new string[0]; }
        }
        sealed class DnsOutcome
        {
            public readonly string State, Text;
            public DnsOutcome(string state, string text) { State = state; Text = text; }
        }

        // Public DNS provider table from Cleanip's public-DNS list (data, not code).
        // Providers that Cleanip recognizes by ASN also list their well-known
        // anycast resolver ranges; Cleanip would classify any resolver in those
        // networks by ASN anyway, so matching them locally saves metadata lookups
        // (for example the many Cloudflare egress addresses a 1.1.1.1 DoH lookup
        // produces). Providers Cleanip only recognizes by prefix keep that list.
        static readonly DnsProvider[] Providers = {
            new DnsProvider("Google", "", new[]{15169},
                new[]{"8.8.8.0/24","8.8.4.0/24","2001:4860:4860::/32"}),
            new DnsProvider("Cloudflare", "", new[]{13335},
                new[]{"1.1.1.0/24","1.0.0.0/24","173.245.48.0/20","103.21.244.0/22","103.22.200.0/22",
                      "103.31.4.0/22","141.101.64.0/18","108.162.192.0/18","190.93.240.0/20","188.114.96.0/20",
                      "197.234.240.0/22","198.41.128.0/17","162.158.0.0/15","104.16.0.0/13","104.24.0.0/14",
                      "172.64.0.0/13","131.0.72.0/22","2400:cb00::/32","2606:4700::/32","2803:f800::/32",
                      "2405:b500::/32","2405:8100::/32","2a06:98c0::/29","2c0f:f248::/32"}),
            new DnsProvider("Quad9", "", new[]{19281,42,1288},
                new[]{"9.9.9.0/24","149.112.112.0/24","2620:fe::/48","162.244.53.0/24","213.179.203.0/24","103.194.167.0/24"}),
            new DnsProvider("OpenDNS", "", new[]{36692},
                new[]{"208.67.220.0/24","208.67.222.0/24","2620:119:35::/48","2620:119:53::/48"}),
            new DnsProvider("AdGuard", "", new[]{212772},
                new[]{"94.140.14.0/24","94.140.15.0/24","2a10:50c0::/32","154.47.26.0/24","84.17.44.0/24",
                      "84.17.46.0/24","95.173.197.0/24","156.146.34.0/24"}),
            new DnsProvider("NextDNS", "", new[]{34939},
                new[]{"45.90.28.0/24","45.90.30.0/24","2a07:a8c0::/32","2a07:a8c1::/32","149.28.70.208/32",
                      "103.137.14.21/32","45.11.104.186/32","103.170.232.254/32","194.45.101.249/32"}),
            new DnsProvider("Control D", "", null,
                new[]{"149.34.247.0/24","149.50.212.0/24","212.11.30.0/24","212.11.62.0/24","2a02:6ea0:180a::/48"}),
            new DnsProvider("Yandex", "RU", new[]{13238}, new[]{"77.88.8.0/24","37.140.128.0/18"}),
            new DnsProvider("CleanBrowsing", "", null,
                new[]{"144.202.121.253/32","139.180.146.56/32","45.77.178.114/32","95.179.241.47/32"}),
            new DnsProvider("Comodo Secure DNS", "", null,
                new[]{"149.28.72.72/32","45.77.243.200/32","167.179.103.180/32"}),
            new DnsProvider("DNS.SB", "", null,
                new[]{"185.222.218.0/24","142.147.91.0/24","45.125.2.0/24","45.94.40.0/24","147.78.178.0/24","2a09:0:13::/48"}),
            new DnsProvider("UltraDNS", "", new[]{16552,12008},
                new[]{"156.154.70.0/24","156.154.71.0/24","2610:a1:3054::/48"}),
            new DnsProvider("Level3", "", null,
                new[]{"192.221.148.0/24","192.221.177.0/24","8.0.18.0/24"}),
            new DnsProvider("Hurricane Electric", "", null,
                new[]{"184.105.250.0/24","66.220.18.0/24","216.218.221.0/24","216.66.80.0/24","2001:470:0:ba::/64"}),
            new DnsProvider("AliDNS", "CN", null,
                new[]{"112.25.12.136/32","112.25.12.139/32","47.106.96.189/32","47.87.11.251/32"}),
            new DnsProvider("DNSPod", "CN", null, new[]{"43.172.116.57/32","43.153.37.44/32"}),
            new DnsProvider("114DNS", "CN", null,
                new[]{"69.28.61.221/32","98.98.215.148/32","221.231.139.96/32","60.215.138.245/32",
                      "2607:a400:2:17:114:114:114::/112","2a0b:21c0:1002:19:114:114:114::/112","2409:8c20:a18:104:114:114:114::/112"}),
            new DnsProvider("Baidu DNS", "CN", null, new[]{"119.249.100.0/24","39.156.65.0/24"}),
            new DnsProvider("CNNIC sDNS", "CN", new[]{24151,24409}, null),
            new DnsProvider("OneDNS", "CN", null, new[]{"211.100.18.207/32","42.81.4.58/32"}),
            new DnsProvider("360 DNS", "CN", null, new[]{"101.91.109.38/32"})
        };

        static readonly ConcurrentDictionary<string, ResolverMeta> MetaCache =
            new ConcurrentDictionary<string, ResolverMeta>(StringComparer.OrdinalIgnoreCase);

        static T ParseJson<T>(string raw) where T : class
        {
            if (String.IsNullOrEmpty(raw) || raw.Length > 262144) return null;
            try { return new JavaScriptSerializer { MaxJsonLength = 262144 }.Deserialize<T>(raw); }
            catch (Exception) { return null; }
        }

        static bool Hex32(string s)
        {
            if (s == null || s.Length != 32) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        static bool ValidPrefix(string s)
        {
            if (String.IsNullOrEmpty(s) || s.Length > 16) return false;
            char c = s[0];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))) return false;
            for (int i = 1; i < s.Length; i++)
            {
                c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            }
            return true;
        }

        // Only hosts under this session's random UUID label at cleanip.io may be
        // contacted. This keeps a malformed or tampered probe plan from turning
        // AI Hub into a general HTTPS requester.
        static bool ValidProbeHost(string host, string uuid)
        {
            if (String.IsNullOrEmpty(host) || host.Length > 120) return false;
            if (!host.StartsWith(uuid + ".", StringComparison.Ordinal)) return false;
            if (!host.EndsWith(".dp.cleanip.io", StringComparison.Ordinal)) return false;
            foreach (char c in host)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '-')) return false;
            return true;
        }

        static bool BuildPlan(DnsStart start, List<string> prefetch, List<string> fetch)
        {
            prefetch.Clear(); fetch.Clear();
            var all = new List<string>();
            if (start.prefixes != null)
                foreach (string p in start.prefixes)
                    if (ValidPrefix(p) && !all.Contains(p.ToLowerInvariant()) && all.Count < 32)
                        all.Add(p.ToLowerInvariant());
            int half = (all.Count + 1) / 2;
            if (start.methods != null)
            {
                if (start.methods.prefetch != null)
                    foreach (string p in start.methods.prefetch)
                        if (ValidPrefix(p) && !prefetch.Contains(p.ToLowerInvariant()) && prefetch.Count < 16)
                            prefetch.Add(p.ToLowerInvariant());
                if (start.methods.fetch != null)
                    foreach (string p in start.methods.fetch)
                        if (ValidPrefix(p) && !fetch.Contains(p.ToLowerInvariant()) && fetch.Count < 16)
                            fetch.Add(p.ToLowerInvariant());
            }
            // Like Cleanip, fall back to splitting the advertised prefix list if
            // one of the method lists is missing.
            if (prefetch.Count == 0)
                for (int i = 0; i < half && prefetch.Count < 16; i++) prefetch.Add(all[i]);
            if (fetch.Count == 0)
                for (int i = half; i < all.Count && fetch.Count < 16; i++) fetch.Add(all[i]);
            return prefetch.Count > 0 && fetch.Count > 0;
        }

        static string CleanText(string value, int max)
        {
            if (String.IsNullOrEmpty(value)) return "";
            var b = new StringBuilder();
            foreach (char c in value.Trim())
            {
                if (Char.IsControl(c)) continue;
                b.Append(c);
                if (b.Length >= max) break;
            }
            return b.ToString().Trim();
        }

        static int ParseAsn(string value)
        {
            if (String.IsNullOrEmpty(value)) return 0;
            string s = value.Trim();
            if (s.StartsWith("AS", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int n = 0, digits = 0;
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9')
                {
                    if (digits >= 9) break;
                    n = n * 10 + (c - '0');
                    digits++;
                }
                else break;
            }
            return digits > 0 ? n : 0;
        }

        static string StripAsn(string org)
        {
            string s = CleanText(org, 80);
            if (!s.StartsWith("AS", StringComparison.OrdinalIgnoreCase)) return s;
            int i = 2;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            if (i == 2) return s;
            return s.Substring(i).Trim();
        }

        static bool ValidCountry(string value, out string country)
        {
            country = "";
            if (String.IsNullOrEmpty(value)) return false;
            value = value.Trim().ToUpperInvariant();
            if (value.Length != 2 || value[0] < 'A' || value[0] > 'Z' || value[1] < 'A' || value[1] > 'Z') return false;
            country = value;
            return true;
        }

        // IPQuery supplies ASN, organization, country and network type, the same
        // fields Cleanip enriches with. When IPQuery is unavailable the free
        // ipinfo endpoint still supplies country and the ASN-prefixed org name
        // (without the ISP/hosting type).
        static ResolverMeta MetaFromIpQuery(IpQueryInfo info, string key)
        {
            if (info == null) return null;
            IPAddress echoed;
            if (!IPAddress.TryParse(info.ip ?? "", out echoed) || echoed.ToString() != key) return null;
            var meta = new ResolverMeta();
            string cc;
            if (ValidCountry(info.location != null ? info.location.country_code : null, out cc)) meta.Country = cc;
            meta.Asn = ParseAsn(info.isp != null ? info.isp.asn : null);
            meta.Org = CleanText(info.isp != null ? (info.isp.org ?? info.isp.isp) : null, 80);
            meta.Mobile = info.risk != null && info.risk.is_mobile;
            bool dataCenter = info.risk != null && info.risk.is_datacenter;
            if (meta.Mobile) meta.Type = "mobile";
            else if (dataCenter) { meta.Type = "hosting"; meta.Hosting = true; }
            else meta.Type = "isp";
            meta.Resolved = meta.Country.Length == 2 || meta.Asn > 0 || meta.Org.Length > 0;
            return meta.Resolved ? meta : null;
        }

        // The reputation check already fetches IPQuery for the exit. Sharing that
        // answer avoids a duplicate request (and a lock wait behind it) when the
        // DNS probe needs the exit network type.
        internal static void RememberIpQuery(string ip, string raw)
        {
            try
            {
                IPAddress addr;
                if (String.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out addr)) return;
                string key = addr.ToString();
                ResolverMeta meta = MetaFromIpQuery(ParseJson<IpQueryInfo>(raw), key);
                if (meta != null) MetaCache[key] = meta;
            }
            catch (Exception) { }
        }

        static ResolverMeta LookupMeta(string ip, GateFetch fetch, CancellationToken ct)
        {
            IPAddress addr;
            if (!IPAddress.TryParse(ip ?? "", out addr)) return null;
            string key = addr.ToString();
            ResolverMeta cached;
            if (MetaCache.TryGetValue(key, out cached)) return cached;
            if (ct.IsCancellationRequested) return null;
            ResolverMeta meta = null;
            string raw = fetch("https://api.ipquery.io/" + key, null, ct, 1400, 8192);
            meta = MetaFromIpQuery(ParseJson<IpQueryInfo>(raw), key);
            if (meta != null)
            {
                MetaCache[key] = meta;
                return meta;
            }
            // The request may have waited behind the reputation lookup, which
            // could have stored this exit in the meantime.
            if (MetaCache.TryGetValue(key, out cached)) return cached;
            if (ct.IsCancellationRequested) return null;
            string rawInfo = fetch("https://ipinfo.io/" + key + "/json", null, ct, 1400, 4096);
            IpInfoOrg org = ParseJson<IpInfoOrg>(rawInfo);
            if (org != null)
            {
                IPAddress echoed;
                if (IPAddress.TryParse(org.ip ?? "", out echoed) && echoed.ToString() == key)
                {
                    var fallback = new ResolverMeta();
                    string cc;
                    if (ValidCountry(org.country, out cc)) fallback.Country = cc;
                    fallback.Asn = ParseAsn(org.org);
                    fallback.Org = StripAsn(org.org);
                    fallback.Resolved = fallback.Country.Length == 2 || fallback.Asn > 0 || fallback.Org.Length > 0;
                    if (fallback.Resolved) return fallback;
                }
            }
            return null;
        }

        static bool InCidr(IPAddress ip, string cidr)
        {
            if (ip == null || String.IsNullOrEmpty(cidr)) return false;
            int slash = cidr.IndexOf('/');
            string network = slash >= 0 ? cidr.Substring(0, slash) : cidr;
            IPAddress net;
            if (!IPAddress.TryParse(network, out net)) return false;
            byte[] a = ip.GetAddressBytes(), b = net.GetAddressBytes();
            if (a.Length != b.Length) return false;
            int bits = a.Length * 8;
            if (slash >= 0 && !Int32.TryParse(cidr.Substring(slash + 1), out bits)) return false;
            if (bits < 0 || bits > a.Length * 8) return false;
            int full = bits / 8, rem = bits % 8;
            for (int i = 0; i < full; i++) if (a[i] != b[i]) return false;
            if (rem > 0)
            {
                int mask = (0xFF << (8 - rem)) & 0xFF;
                if ((a[full] & mask) != (b[full] & mask)) return false;
            }
            return true;
        }

        static DnsProvider FindProvider(int asn, IPAddress address)
        {
            if (asn > 0)
                foreach (DnsProvider p in Providers)
                    if (p.Asns.Length > 0 && Array.IndexOf(p.Asns, asn) >= 0) return p;
            if (address != null)
                foreach (DnsProvider p in Providers)
                    if (p.Prefixes.Length > 0)
                        foreach (string cidr in p.Prefixes)
                            if (InCidr(address, cidr)) return p;
            return null;
        }

        static void ApplyMeta(ResolverRow row, ResolverMeta meta)
        {
            row.Country = meta.Country;
            row.Asn = meta.Asn;
            row.Org = meta.Org;
            row.Type = meta.Type;
        }

        static string ShortName(string value, int max)
        {
            string s = CleanText(value, max + 1);
            return s.Length > max ? s.Substring(0, max - 3).TrimEnd() + "..." : s;
        }

        static string NetName(int asn, string org)
        {
            string name = ShortName(org, 40);
            if (name.Length == 0) return asn > 0 ? "AS" + asn : "unknown network";
            return asn > 0 ? "AS" + asn + " " + name : name;
        }

        static string RowName(ResolverRow row)
        {
            if (row.Org.Length > 0) return row.Org;
            if (row.Ptr.Length > 0) return row.Ptr;
            return "Unidentified resolver";
        }

        static string IpList(List<ResolverRow> rows, int max)
        {
            var parts = new List<string>();
            foreach (ResolverRow row in rows)
            {
                if (parts.Count >= max) break;
                parts.Add(row.Ip);
            }
            int more = rows.Count - parts.Count;
            return String.Join(", ", parts.ToArray()) + (more > 0 ? " +" + more : "");
        }

        // Groups resolvers by organization + ASN + country so a group of related
        // ISP resolvers stays compact in the detail line and tooltip.
        static string DescribeRows(List<ResolverRow> rows, int maxGroups, int maxIps)
        {
            var order = new List<string>();
            var groups = new Dictionary<string, List<ResolverRow>>();
            foreach (ResolverRow row in rows)
            {
                string key = RowName(row) + "|" + row.Asn + "|" + row.Country;
                List<ResolverRow> group;
                if (!groups.TryGetValue(key, out group))
                {
                    group = new List<ResolverRow>();
                    groups[key] = group;
                    order.Add(key);
                }
                group.Add(row);
            }
            var parts = new List<string>();
            foreach (string key in order)
            {
                if (parts.Count >= maxGroups) break;
                List<ResolverRow> group = groups[key];
                ResolverRow first = group[0];
                string name = ShortName(RowName(first), 44);
                var tags = new List<string>();
                if (first.Asn > 0) tags.Add("AS" + first.Asn);
                if (first.Country.Length == 2) tags.Add(first.Country);
                string tagText = tags.Count > 0 ? String.Join(", ", tags.ToArray()) + "; " : "";
                parts.Add(name + " (" + tagText + IpList(group, maxIps) + ")");
            }
            int moreGroups = order.Count - parts.Count;
            return String.Join("; ", parts.ToArray()) + (moreGroups > 0 ? "; +" + moreGroups + " more" : "");
        }

        static string DescribePublic(List<ResolverRow> rows)
        {
            var order = new List<string>();
            var counts = new Dictionary<string, int>();
            foreach (ResolverRow row in rows)
            {
                if (!counts.ContainsKey(row.PublicName)) { counts[row.PublicName] = 0; order.Add(row.PublicName); }
                counts[row.PublicName]++;
            }
            var parts = new List<string>();
            foreach (string name in order)
            {
                if (parts.Count >= 3) break;
                parts.Add(name + " (" + counts[name] + ")");
            }
            if (order.Count > 3) parts.Add("+" + (order.Count - 3) + " more");
            return String.Join(", ", parts.ToArray());
        }

        static string SummarizeRows(List<ResolverRow> rows)
        {
            var parts = new List<string>();
            var publicNames = new List<string>();
            int publicCount = 0;
            var local = new List<ResolverRow>();
            foreach (ResolverRow row in rows)
            {
                if (row.PublicName.Length > 0)
                {
                    publicCount++;
                    if (!publicNames.Contains(row.PublicName)) publicNames.Add(row.PublicName);
                }
                else local.Add(row);
            }
            if (publicCount > 0)
                parts.Add(String.Join("/", publicNames.Take(2).ToArray()) + " x" + publicCount);
            if (local.Count > 0) parts.Add(DescribeRows(local, 2, 2));
            string text = String.Join("; ", parts.ToArray());
            return text.Length > 170 ? text.Substring(0, 167).TrimEnd() + "..." : text;
        }

        static string DnssecNote(DnsResult last)
        {
            if (last.dnssecProbe != null)
            {
                if (last.dnssecProbe.pathVerdict == "invalid_accepted")
                    return " DNSSEC: invalid signatures accepted.";
                if (last.dnssecProbe.pathVerdict == "consistent_with_validation")
                    return " DNSSEC path validated.";
            }
            return "";
        }

        static string PopNote(DnsResult last)
        {
            if (last.resolverPops == null) return "";
            foreach (var pair in last.resolverPops)
            {
                DnsPop pop = pair.Value;
                if (pop == null) continue;
                string city = CleanText(pop.city, 32);
                string country = CleanText(pop.country, 2).ToUpperInvariant();
                if (city.Length == 0) city = CleanText(pop.scope, 8).ToUpperInvariant();
                if (city.Length > 0) return " DNS POP: " + city + (country.Length == 2 ? " (" + country + ")" : "") + ".";
            }
            return "";
        }

        static string Signature(DnsResult d)
        {
            var ips = new List<string>();
            if (d.resolverIps != null) foreach (string ip in d.resolverIps) if (!String.IsNullOrEmpty(ip)) ips.Add(ip);
            ips.Sort(StringComparer.Ordinal);
            int events = d.events == null ? 0 : d.events.Length;
            int prefetch = d.coverage != null && d.coverage.prefetch != null ? d.coverage.prefetch.observed : 0;
            int fetch = d.coverage != null && d.coverage.fetch != null ? d.coverage.fetch.observed : 0;
            return String.Join(",", ips.ToArray()) + "|" + events + "|" + prefetch + "|" + fetch + "|" +
                (d.health != null ? d.health.status : "");
        }

        static DnsOutcome RunDnsProbe(GateResult r, GateFetch fetch, CancellationToken ct)
        {
            string startRaw = fetch("https://cleanip.io/api/dns-probe/start", "{}", ct, 4000, 16384);
            DnsStart start = ParseJson<DnsStart>(startRaw);
            if (start == null || !start.ok || !Hex32(start.uuid) || String.IsNullOrEmpty(start.probeHost))
                return new DnsOutcome("warn", "Cleanip DNS probe did not start. DNS path not verified.");
            string uuid = start.uuid.ToLowerInvariant();
            string host = start.probeHost.Trim().TrimEnd('.').ToLowerInvariant();
            if (!ValidProbeHost(host, uuid))
                return new DnsOutcome("warn", "Cleanip DNS probe returned an invalid plan. DNS path not verified.");
            var prefetch = new List<string>();
            var fetchNames = new List<string>();
            if (!BuildPlan(start, prefetch, fetchNames))
                return new DnsOutcome("warn", "Cleanip DNS probe returned an invalid plan. DNS path not verified.");

            using (var fire = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                // dns-prefetch equivalent: ask the normal Windows resolver for
                // each random probe name. This path is what can bypass the tunnel
                // when the physical adapter has its own DNS server.
                foreach (string prefix in prefetch)
                {
                    string name = prefix + "." + host;
                    try
                    {
                        Task<IPAddress[]> lookup = System.Net.Dns.GetHostAddressesAsync(name);
                        lookup.ContinueWith(t => GC.KeepAlive(t.Exception), TaskContinuationOptions.OnlyOnFaulted);
                    }
                    catch (Exception) { }
                }
                // fetch equivalent: a real HTTPS attempt for each fetch name. In
                // Clash fake-IP TUN mode this makes Clash resolve the name through
                // its upstream DNS server. A failed TLS handshake is expected.
                foreach (string prefix in fetchNames)
                {
                    string url = "https://" + prefix + "." + host + "/";
                    Thread worker = new Thread(delegate()
                    {
                        try { fetch(url, null, fire.Token, 3000, 8192); }
                        catch (Exception) { }
                    });
                    worker.IsBackground = true;
                    worker.Start();
                }
                try
                {
                    var clock = Stopwatch.StartNew();
                    DnsResult last = null;
                    string lastSignature = "";
                    int stable = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (ct.WaitHandle.WaitOne(i == 0 ? 2200 : 1300)) break;
                        string raw = fetch("https://cleanip.io/api/dns-probe/result/" + uuid, null, ct, 2500, 262144);
                        if (ct.IsCancellationRequested) break;
                        DnsResult parsed = ParseJson<DnsResult>(raw);
                        if (parsed == null || !parsed.ok || parsed.cancelled == true)
                        {
                            stable = 0;
                            lastSignature = "";
                            continue;
                        }
                        string signature = Signature(parsed);
                        bool full = parsed.health != null && parsed.health.status == "complete" &&
                            parsed.coverage != null && parsed.coverage.fetch != null &&
                            parsed.coverage.fetch.planned > 0 &&
                            parsed.coverage.fetch.observed >= parsed.coverage.fetch.planned;
                        if (full && signature == lastSignature) stable++; else stable = 0;
                        lastSignature = signature;
                        last = parsed;
                        // Require two matching polls before stopping early. Slower
                        // resolvers still get the full window of four polls.
                        if (stable >= 1 && clock.ElapsedMilliseconds >= 3200 &&
                            (parsed.dnssecProbe == null || parsed.dnssecProbe.settled != false)) break;
                    }
                    if (last == null)
                        return new DnsOutcome("warn", "Cleanip DNS probe returned no result. DNS path not verified.");
                    return EvaluateDnsResult(r, last, fetch, ct);
                }
                finally { fire.Cancel(); }
            }
        }

        static DnsOutcome EvaluateDnsResult(GateResult r, DnsResult last, GateFetch fetch, CancellationToken ct)
        {
            string healthStatus = last.health != null && last.health.status != null
                ? last.health.status.Trim().ToLowerInvariant() : "";
            if (!last.ok || healthStatus == "failed")
                return new DnsOutcome("warn", "Cleanip DNS probe did not complete. DNS path not verified.");

            // Collect the recursive resolver addresses the authoritative probe
            // observed. resolverIps is the server's deduplicated list; events are
            // a fallback if that list is missing.
            var rows = new List<ResolverRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string raw)
            {
                IPAddress addr;
                if (String.IsNullOrEmpty(raw) || !IPAddress.TryParse(raw.Trim(), out addr)) return;
                if (addr.AddressFamily != AddressFamily.InterNetwork && addr.AddressFamily != AddressFamily.InterNetworkV6) return;
                string key = addr.ToString();
                if (!seen.Add(key)) return;
                rows.Add(new ResolverRow { Ip = key, Address = addr });
            };
            if (last.resolverIps != null) foreach (string ip in last.resolverIps) add(ip);
            if (last.events != null) foreach (DnsEvent ev in last.events) if (ev != null) add(ev.resolver_ip);
            if (rows.Count == 0)
                return new DnsOutcome("warn", "Cleanip DNS probe saw no recursive resolver. DNS path not verified.");

            // A separate metadata budget: slow lookups must not turn a completed
            // DNS observation into a timeout for the whole connection check.
            using (var metaBudget = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                metaBudget.CancelAfter(3200);
                CancellationToken mc = metaBudget.Token;

                foreach (ResolverRow row in rows)
                {
                    if (last.resolverPtr != null)
                    {
                        string ptr;
                        if (last.resolverPtr.TryGetValue(row.Ip, out ptr)) row.Ptr = CleanText(ptr, 80);
                    }
                    if (last.resolverMethods != null)
                    {
                        string[] methods;
                        if (last.resolverMethods.TryGetValue(row.Ip, out methods) && methods != null)
                        {
                            var clean = new List<string>();
                            foreach (string m in methods)
                                if ((m == "prefetch" || m == "fetch") && !clean.Contains(m)) clean.Add(m);
                            row.Methods = String.Join("+", clean.ToArray());
                        }
                    }
                    // Known public-DNS ranges need no network lookup.
                    DnsProvider provider = FindProvider(0, row.Address);
                    if (provider != null)
                    {
                        row.PublicName = provider.Name;
                        row.PublicHome = provider.Home;
                    }
                }

                // Exit identity. The primary ipinfo lookup already supplied the
                // country and ASN-prefixed org; IPQuery adds the network type
                // (isp / mobile / hosting) and is cached per exit IP.
                ResolverMeta exitMeta = LookupMeta(r.Ip, fetch, mc);
                string exitCountry = "";
                ValidCountry(r.ExitCountry, out exitCountry);
                int exitAsn = ParseAsn(r.ExitOrg);
                string exitOrg = StripAsn(r.ExitOrg);
                string exitType = "";
                if (exitMeta != null)
                {
                    if (exitMeta.Country.Length == 2) exitCountry = exitMeta.Country;
                    if (exitMeta.Asn > 0) exitAsn = exitMeta.Asn;
                    if (exitMeta.Org.Length > 0) exitOrg = exitMeta.Org;
                    exitType = exitMeta.Type;
                }
                bool exitHosting = exitType == "hosting" || exitType == "cdn";
                var exitCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (exitCountry.Length == 2) exitCountries.Add(exitCountry);
                var exitAsns = new HashSet<int>();
                if (exitAsn > 0) exitAsns.Add(exitAsn);

                // Enrich resolvers not matched by the local provider table.
                // Resolvers seen for dns-prefetch names and resolvers with a PTR
                // record are checked first when the budget is tight.
                var pending = rows.Where(row => row.PublicName.Length == 0).OrderBy(row =>
                    row.Methods.IndexOf("prefetch", StringComparison.Ordinal) >= 0 ? 0 : (row.Ptr.Length > 0 ? 1 : 2)).ToList();
                int networkLookups = 0;
                foreach (ResolverRow row in pending)
                {
                    ResolverMeta meta;
                    if (MetaCache.TryGetValue(row.Ip, out meta))
                    {
                        ApplyMeta(row, meta);
                    }
                    else if (networkLookups < 8 && !mc.IsCancellationRequested)
                    {
                        networkLookups++;
                        meta = LookupMeta(row.Ip, fetch, mc);
                        if (meta != null) ApplyMeta(row, meta);
                    }
                    DnsProvider provider = FindProvider(row.Asn, row.Address);
                    if (provider != null)
                    {
                        row.PublicName = provider.Name;
                        row.PublicHome = provider.Home;
                    }
                }

                // Same warning order and conditions as Cleanip's DNS evaluation.
                string dnssec = DnssecNote(last);
                string pop = PopNote(last);
                int fetchPlanned = last.coverage != null && last.coverage.fetch != null ? last.coverage.fetch.planned : 0;
                int fetchObserved = last.coverage != null && last.coverage.fetch != null ? last.coverage.fetch.observed : 0;
                bool coverageKnown = last.coverage != null && last.coverage.fetch != null && fetchPlanned > 0;
                bool cancelled = last.cancelled == true;
                bool incomplete = cancelled || healthStatus == "partial" || healthStatus == "failed" ||
                    (coverageKnown && fetchObserved < fetchPlanned);
                bool healthUnknown = !incomplete && (healthStatus != "complete" || !coverageKnown ||
                    (last.dnssecProbe != null && last.dnssecProbe.settled == false));
                string incompleteNote = incomplete
                    ? (coverageKnown && fetchObserved < fetchPlanned
                        ? " Observation incomplete (" + fetchObserved + "/" + fetchPlanned + " fetch probes)."
                        : " Observation incomplete (probe health " + (healthStatus.Length > 0 ? CleanText(healthStatus, 16) : "unknown") + ").")
                    : "";
                string noteTail = dnssec + pop;

                var publics = new List<ResolverRow>();
                var local = new List<ResolverRow>();
                foreach (ResolverRow row in rows)
                {
                    if (row.PublicName.Length > 0) publics.Add(row); else local.Add(row);
                }

                // Client subnet carried in DNS queries (ECS). Provider-inserted
                // subnets for known public providers are ignored, matching Cleanip.
                var ecsLeaks = new List<string>();
                var ecsNetLeaks = new List<string>();
                if (last.ecs != null)
                {
                    int ecsLookups = 2;
                    var seenAnchors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (DnsEcs ecs in last.ecs)
                    {
                        if (ecs == null || String.IsNullOrEmpty(ecs.cidr) || String.IsNullOrEmpty(ecs.anchor)) continue;
                        IPAddress anchor;
                        if (!IPAddress.TryParse(ecs.anchor.Trim(), out anchor)) continue;
                        string key = anchor.ToString();
                        if (!seenAnchors.Add(key)) continue;
                        ResolverMeta meta;
                        if (!MetaCache.TryGetValue(key, out meta))
                        {
                            if (ecsLookups > 0 && !mc.IsCancellationRequested)
                            {
                                ecsLookups--;
                                meta = LookupMeta(key, fetch, mc);
                            }
                        }
                        if (meta == null) continue;
                        if (FindProvider(meta.Asn, anchor) != null) continue;
                        string cidr = CleanText(ecs.cidr, 48);
                        if (cidr.Length == 0) continue;
                        if (meta.Country.Length == 2 && exitCountries.Count > 0 && !exitCountries.Contains(meta.Country))
                        {
                            string label = cidr + " (" + meta.Country + ")";
                            if (!ecsLeaks.Contains(label) && ecsLeaks.Count < 2) ecsLeaks.Add(label);
                        }
                        else if ((meta.Type == "isp" || meta.Type == "mobile") && meta.Asn > 0 &&
                            exitAsns.Count > 0 && !exitAsns.Contains(meta.Asn))
                        {
                            string label = cidr + " (" + NetName(meta.Asn, meta.Org) + ")";
                            if (!ecsNetLeaks.Contains(label) && ecsNetLeaks.Count < 2) ecsNetLeaks.Add(label);
                        }
                    }
                }

                string exitLabel = exitAsn > 0
                    ? "exit AS" + exitAsn + (exitCountry.Length == 2 ? " (" + exitCountry + ")" : "")
                    : (exitCountry.Length == 2 ? exitCountry + " exit" : "the exit");
                string publicNote = publics.Count > 0 ? " Public DNS: " + DescribePublic(publics) + "." : "";

                if (ecsLeaks.Count > 0)
                    return new DnsOutcome("warn", "Client subnet in DNS requests is outside " + exitLabel + ": " +
                        String.Join(", ", ecsLeaks.ToArray()) + "." + publicNote + incompleteNote + noteTail);
                if (ecsNetLeaks.Count > 0)
                    return new DnsOutcome("warn", "Client subnet in DNS requests uses another network: " +
                        String.Join(", ", ecsNetLeaks.ToArray()) + "." + publicNote + incompleteNote + noteTail);

                // Non-public ISP/mobile resolvers that are outside the exit ASN.
                var ispOtherAsn = local.Where(row => (row.Type == "isp" || row.Type == "mobile") && row.Asn > 0 &&
                    exitAsns.Count > 0 && !exitAsns.Contains(row.Asn)).ToList();
                var ispLeaks = ispOtherAsn.Where(row => exitHosting ||
                    (row.Country.Length == 2 && exitCountries.Count > 0 && !exitCountries.Contains(row.Country))).ToList();
                var cross = exitCountries.Count > 0
                    ? local.Where(row => row.Country.Length == 2 && !exitCountries.Contains(row.Country)).ToList()
                    : new List<ResolverRow>();
                var regional = exitCountries.Count > 0
                    ? publics.Where(row => row.PublicHome.Length == 2 && !exitCountries.Contains(row.PublicHome)).ToList()
                    : new List<ResolverRow>();

                if (ispLeaks.Count > 0)
                    return new DnsOutcome("warn", "Possible DNS leak: " + DescribeRows(ispLeaks, 2, 3) + " differs from " +
                        exitLabel + "." + publicNote + incompleteNote + noteTail);
                if (cross.Count > 0)
                    return new DnsOutcome("warn", "DNS resolver in another country: " + DescribeRows(cross, 2, 3) +
                        " differs from " + exitLabel + "." + publicNote + incompleteNote + noteTail);
                if (regional.Count > 0)
                {
                    var names = new List<string>();
                    foreach (ResolverRow row in regional)
                    {
                        string label = row.PublicName + " (home " + row.PublicHome + ")";
                        if (!names.Contains(label)) names.Add(label);
                    }
                    return new DnsOutcome("warn", "Public DNS home region is outside " + exitLabel + ": " +
                        String.Join(", ", names.Take(3).ToArray()) + "." + incompleteNote + noteTail);
                }
                if (ispOtherAsn.Count > 0)
                    return new DnsOutcome("warn", "Different ISP DNS resolver than " + exitLabel + ": " +
                        DescribeRows(ispOtherAsn, 2, 3) + "." + publicNote + incompleteNote + noteTail);
                if (incomplete)
                    return new DnsOutcome("warn", "DNS leak probe was incomplete" +
                        (coverageKnown ? " (" + fetchObserved + "/" + fetchPlanned + " fetch probes)" : "") +
                        ". Observed: " + SummarizeRows(rows) + "." + noteTail);
                if (healthUnknown)
                    return new DnsOutcome("warn", "DNS probe health could not be confirmed. Observed: " +
                        SummarizeRows(rows) + "." + noteTail);

                if (local.Count == 0)
                {
                    // Only public DNS providers were observed.
                    return new DnsOutcome("pass", "Public DNS only: " + DescribePublic(publics) +
                        ". No local ISP resolver observed." + noteTail);
                }
                if (exitCountries.Count == 0)
                    return new DnsOutcome("warn", "Exit country could not be determined; resolver networks were not compared. Observed: " +
                        SummarizeRows(rows) + "." + noteTail);
                var unverified = local.Where(row => row.Country.Length != 2 || row.Asn == 0 ||
                    !exitAsns.Contains(row.Asn)).ToList();
                if (unverified.Count > 0)
                    return new DnsOutcome("warn", "DNS resolver network could not be verified: " +
                        DescribeRows(unverified, 2, 3) + "." + publicNote + noteTail);

                // Every non-public resolver is in the exit country and network.
                string pass = "DNS resolvers are in the exit network: " + DescribeRows(local, 2, 3) + ".";
                if (publics.Count > 0) pass += " Public DNS also seen: " + DescribePublic(publics) + ".";
                return new DnsOutcome("pass", pass + noteTail);
            }
        }

        internal static void Dns(GateResult r, IPAddress local, Func<IPAddress, bool> viaTun, GateFetch fetch, CancellationToken token)
        {
            const string key = "dns";
            try
            {
                if (!Ready(local, viaTun))
                { r.Details.Set(key, "skip", "No verified tunnel route."); return; }
                using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    // Stay inside the 20-second check deadline even when the location
                    // lookup or other diagnostics were slow. A late reply becomes an
                    // advisory warning instead of failing the whole check.
                    budget.CancelAfter(8500);
                    DnsOutcome outcome = RunDnsProbe(r, fetch, budget.Token);
                    token.ThrowIfCancellationRequested();
                    if (!Ready(local, viaTun))
                    { r.Details.Set(key, "skip", "Connection changed."); return; }
                    r.Details.Set(key, outcome.State, outcome.Text);
                }
            }
            catch (OperationCanceledException)
            {
                if (token.IsCancellationRequested) throw;
                r.Details.Set(key, "warn", "DNS leak probe timed out. DNS path not verified.");
            }
            catch (Exception) { r.Details.Set(key, "warn", "Could not verify DNS behavior."); }
        }

        static int Word(byte[] b, int p) { return b[p] * 256 + b[p + 1]; }

        // RFC 8489 Binding success. Only a well-formed reply to this transaction
        // can produce an address. Ignore unknown attributes and their padding.
        static IPAddress Mapped(byte[] response, int count, byte[] request)
        {
            if (count < 20 || count > response.Length || Word(response, 0) != 0x0101 ||
                (count & 3) != 0 || Word(response, 2) != count - 20) return null;
            for (int i = 4; i < 20; i++) if (response[i] != request[i]) return null;
            IPAddress result = null;
            for (int p = 20; p < count; )
            {
                if (count - p < 4) return null;
                int type = Word(response, p), n = Word(response, p + 2);
                p += 4;
                if (n > count - p) return null;
                if (type == 0x0020 || type == 0x0001)
                {
                    bool xor = type == 0x0020;
                    if (n != 8 || response[p + 1] != 1 ||
                        (Word(response, p + 2) ^ (xor ? 0x2112 : 0)) == 0) return null;
                    byte[] octets = new byte[4];
                    for (int j = 0; j < 4; j++)
                        octets[j] = (byte)(response[p + 4 + j] ^ (xor ? request[4 + j] : 0));
                    IPAddress found = new IPAddress(octets);
                    if (octets[0] == 0 || octets[0] >= 224 || IPAddress.IsLoopback(found) ||
                        (result != null && !result.Equals(found))) return null;
                    result = found;
                }
                p += (n + 3) & ~3;
            }
            return result;
        }

        internal static void Stun(GateResult r, IPAddress local, Func<IPAddress, bool> viaTun)
        {
            try
            {
                if (!Ready(local, viaTun))
                { r.Details.Set("stun", "skip", "No verified tunnel route."); return; }
                IPAddress server = null;
                foreach (IPAddress ip in Resolve("stun.l.google.com"))
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip) &&
                        !ip.Equals(IPAddress.Any) && viaTun(ip)) { server = ip; break; }
                }
                if (server == null)
                { r.Details.Set("stun", "unknown", "No verified IPv4 route to STUN."); return; }
                byte[] request = new byte[20];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(request);
                request[0] = 0; request[1] = 1; request[2] = request[3] = 0;
                request[4] = 0x21; request[5] = 0x12; request[6] = 0xA4; request[7] = 0x42;
                IPAddress observed;
                using (var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    udp.SendTimeout = 1000;
                    udp.ReceiveTimeout = 2500;
                    udp.Bind(new IPEndPoint(local, 0));
                    udp.Connect(new IPEndPoint(server, 19302));
                    if (!Ready(local, viaTun) || !viaTun(server))
                    { r.Details.Set("stun", "skip", "Connection changed."); return; }
                    udp.Send(request);
                    byte[] response = new byte[2048];
                    int count = udp.Receive(response);
                    observed = Mapped(response, count, request);
                }
                if (!Ready(local, viaTun) || !viaTun(server))
                { r.Details.Set("stun", "skip", "Connection changed."); return; }
                if (observed == null)
                    r.Details.Set("stun", "unknown", "No valid UDP address returned.");
                else if (observed.ToString() != r.Ip)
                    r.Details.Set("stun", "block", "UDP and HTTPS exit addresses differ.");
                else
                    r.Details.Set("stun", "pass", "UDP exit matches. Browser not tested.");
            }
            catch (Exception) { r.Details.Set("stun", "unknown", "UDP exit could not be verified."); }
        }
    }
}
