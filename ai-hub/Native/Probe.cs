using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace AIHub
{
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

        internal static void Dns(GateResult r, IPAddress local, Func<IPAddress, bool> viaTun)
        {
            try
            {
                if (!Ready(local, viaTun))
                { r.Details.Set("dns", "skip", "No verified tunnel route."); return; }
                IPAddress[] answers = Resolve("www.google.com");
                if (!Ready(local, viaTun))
                { r.Details.Set("dns", "skip", "Connection changed."); return; }
                bool fake = false, other = false;
                foreach (IPAddress ip in answers)
                {
                    if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] b = ip.GetAddressBytes();
                    if (b[0] == 198 && b[1] == 18 && viaTun(ip)) fake = true;
                    else other = true;
                }
                if (fake && !other)
                    r.Details.Set("dns", "pass", "Consistent with Clash fake-IP mode.");
                else
                    r.Details.Set("dns", "warn", other ? "DNS path unclear. No consistent fake-IP signal." : "No IPv4 DNS answer.");
            }
            catch (Exception) { r.Details.Set("dns", "warn", "Could not verify DNS behavior."); }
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
