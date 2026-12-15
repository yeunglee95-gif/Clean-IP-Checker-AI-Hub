using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AIHub
{
    internal static class LocalChecks
    {
        internal static void Run(GateResult r)
        {
            // These checks never contact a server or change any Windows setting.
            Read(r, "core", Core, "Windows could not list the running processes.");
            Read(r, "locale", Locale, "The Windows regional format could not be read.");
            Read(r, "timezone", Zone, "The Windows time zone could not be read.");
            Read(r, "fingerprint", Privacy, "Local font or privacy settings could not be read.");
            Read(r, "ipv6", IPv6, "IPv6 interface information is unavailable.");
        }

        static void Read(GateResult r, string key, Action<GateResult> check, string unavailable)
        {
            try { check(r); }
            catch (Exception) { r.Details.Set(key, "unknown", unavailable); }
        }

        static void Core(GateResult r)
        {
            Process[] processes = Process.GetProcesses();
            bool systemVisible = false;
            try
            {
                foreach (Process p in processes)
                {
                    // Restricted process lists can omit other user sessions and services.
                    if (p.Id == 4) systemVisible = true;
                    string name;
                    try { name = p.ProcessName; }
                    catch (InvalidOperationException) { continue; } // exited during this snapshot
                    if (name.Equals("verge-mihomo", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("verge-mihomo-alpha", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("mihomo", StringComparison.OrdinalIgnoreCase))
                    {
                        r.Details.Set("core", "pass", name + " is running.");
                        return;
                    }
                }
            }
            finally { foreach (Process p in processes) p.Dispose(); }
            if (systemVisible)
                r.Details.Set("core", "block", "No Mihomo core process found. Check that Clash Verge is running.");
            else
                r.Details.Set("core", "unknown", "Windows returned a limited process list. The core could not be verified.");
        }

        static void Locale(GateResult r)
        {
            string name = CultureInfo.CurrentCulture.Name;
            if (String.IsNullOrEmpty(name))
            {
                r.Details.Set("locale", "unknown", "No regional format was reported.");
                return;
            }
            bool ok = name.Equals("en-US", StringComparison.OrdinalIgnoreCase);
            r.Details.Set("locale", ok ? "pass" : "warn",
                "Windows regional format is " + ShortName(name) + (ok ? "." : ". The preference is en-US."));
        }

        static string ShortName(string value)
        {
            string line = value.Replace('\r', ' ').Replace('\n', ' ');
            return line.Length <= 45 ? line : line.Substring(0, 42) + "...";
        }

        static void Zone(GateResult r)
        {
            string id = TimeZoneInfo.Local.Id;
            bool ok = id.Equals("Pacific Standard Time", StringComparison.OrdinalIgnoreCase);
            r.Details.Set("timezone", ok ? "pass" : "warn",
                ok ? "Windows uses Pacific Time." : "Windows uses " + ShortName(id) + ". Preference is Pacific Time.");
        }

        static bool FontMatch()
        {
            const string families = "SimSun|SimHei|YaHei|JhengHei|KaiTi|FangSong|NSimSun|MingLiU|DengXian|STXihei|" +
                "STKaiti|STSong|STHeiti|Noto Sans CJK|Noto Serif CJK|Source Han|DFKai|LiSu|YouYuan";
            using (var installed = new InstalledFontCollection())
            {
                FontFamily[] fonts = installed.Families;
                try
                {
                    foreach (FontFamily f in fonts)
                        if (Regex.IsMatch(f.Name, families, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                            return true;
                    return false;
                }
                finally { foreach (FontFamily f in fonts) f.Dispose(); }
            }
        }

        static string Flag(RegistryKey key, string name)
        {
            object value = key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value == null) return "unset";
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (text == "1") return "on";
            if (text == "0") return "off";
            return "unknown";
        }

        static void Privacy(GateResult r)
        {
            string fonts = "unknown", dnt = "unknown", gpc = "unknown";
            try { fonts = FontMatch() ? "yes" : "no"; }
            catch (Exception) { }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
                {
                    dnt = Flag(key, "DoNotTrack");
                    gpc = Flag(key, "GlobalPrivacyControl");
                }
            }
            catch (Exception) { }
            // Neutral readings remain informational. Positive signals keep the
            // original amber advisory, without ever blocking a launch.
            bool complete = fonts != "unknown" && dnt != "unknown" && gpc != "unknown";
            bool signal = fonts == "yes" || dnt == "on" || gpc == "on";
            r.Details.Set("fingerprint", !complete ? "unknown" : signal ? "warn" : "pass",
                "CJK font match " + fonts + ". Windows DNT " + dnt + ", GPC " + gpc + ". Browsers were not tested.");
        }

        static void IPv6(GateResult r)
        {
            // Use the verdict from Gate.ReadRoute, avoiding a second route decision.
            if (r.Route == "IPv6 outside TUN")
            {
                r.Details.Set("ipv6", "block", "Windows selected a route outside the TUN adapter for the IPv6 sample.");
                return;
            }
            if (!r.AdapterOk)
            {
                r.Details.Set("ipv6", "skip", "IPv6 routing was not checked because the Clash Verge TUN adapter is unavailable.");
                return;
            }
            if (!r.RouteOk)
            {
                r.Details.Set("ipv6", "unknown", "The route check did not confirm IPv6 routing.");
                return;
            }
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        (u.Address.GetAddressBytes()[0] & 0xe0) == 0x20)
                    {
                        r.Details.Set("ipv6", "pass", "Global IPv6 present. No route outside the TUN adapter found in the sample.");
                        return;
                    }
                }
            }
            r.Details.Set("ipv6", "pass", "No global IPv6 address was found on active adapters.");
        }
    }
}
