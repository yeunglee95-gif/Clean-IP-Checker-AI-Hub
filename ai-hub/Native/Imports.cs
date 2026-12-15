using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace AIHub
{
    // Resolve a preview only. Input is never run and no icon or page is fetched here.
    internal static class Imports
    {
        const string AppsFolder = @"shell:AppsFolder\";
        const string DropHelp = "Drop one installed app, shortcut, command script (.ps1/.cmd/.bat) or HTTPS link.";

        static Item Make(string kind, string target, string name)
        {
            string reason = Targets.Unavailable(kind, target);
            if (reason != null) throw new InvalidOperationException(reason);
            return new Item {
                name = name, kind = kind, target = target, enabled = true,
                group = kind == "url" ? "Web consoles" : "Desktop apps",
                note = kind == "url" ? "Web console" : "Desktop app"
            };
        }

        internal static Item FromUrl(string url)
        {
            url = (url ?? "").Trim();
            if (url.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("HTTP links are not supported. Use the site's HTTPS address.");
            // Permit a pasted bare hostname. Never change an explicit protocol.
            if (Regex.IsMatch(url, @"\A[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)+(?::\d{1,5})?(?:[/?#]|\z)"))
                url = "https://" + url;
            Uri parsed;
            if (url.Length > 8192 || !Uri.TryCreate(url, UriKind.Absolute, out parsed) ||
                parsed.Scheme != Uri.UriSchemeHttps || String.IsNullOrEmpty(parsed.Host))
                throw new InvalidOperationException("Enter a complete HTTPS web address.");
            return Make("url", url, parsed.IdnHost);
        }

        internal static Item FromAppId(string id)
        {
            id = (id ?? "").Trim();
            if (id.Length == 0) throw new InvalidOperationException("Enter a Store AppID.");
            string name = id.Contains("_") ? id.Substring(0, id.IndexOf('_')) : id;
            return Make("appid", id, name);
        }

        internal static Item FromTerminal(string target, string cwd)
        {
            target = (target ?? "").Trim().Trim('"');
            cwd = (cwd ?? "").Trim();
            if (target.Length == 0) throw new InvalidOperationException("Enter codex, claude, or choose a local .exe file.");
            string problem = Targets.Unavailable("cli", target, cwd);
            if (problem != null) throw new InvalidOperationException(problem);
            string label = target;
            if (label.StartsWith("& ")) label = label.Substring(2).Trim();
            if (label.StartsWith("'"))
            {
                int end = label.IndexOf('\'', 1);
                if (end > 1) label = label.Substring(1, end - 1);
            }
            else
            {
                int space = label.IndexOfAny(new[] {' ', '\t'});
                if (space > 0) label = label.Substring(0, space);
            }
            label = label.Trim('\'', '"');
            if (label.IndexOf('\\') >= 0) label = Path.GetFileNameWithoutExtension(label);
            if (label.Length == 0) label = "Terminal";
            return new Item {
                name = label, kind = "cli", target = target, cwd = cwd.Length == 0 ? null : cwd,
                enabled = true, group = "Terminals", note = "Terminal"
            };
        }

        static Item Program(string path, string name)
        {
            if (String.IsNullOrWhiteSpace(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(Path.GetFileName(path), @"\A(?:cmd|powershell(?:_ise)?|pwsh|cscript|wscript|mshta|rundll32|regsvr32|explorer)\.exe\z", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("Choose an app executable instead of a script or command launcher.");
            return Make("exe", path, name);
        }

        static Item Store(string shellPath, string name)
        {
            string id = shellPath.Substring(AppsFolder.Length);
            return Make("appid", id, name ?? id.Split('_')[0]);
        }

        static Item Shortcut(string path, string name)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic link = shell.CreateShortcut(path);
            string target = (string)link.TargetPath ?? "";
            if (target.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase))
                return Store(target, name);
            if (String.Equals(Path.GetFileName(target), "explorer.exe", StringComparison.OrdinalIgnoreCase))
            {
                string argument = ((string)link.Arguments ?? "").Trim().Trim('"');
                if (argument.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase))
                    return Store(argument, name);
            }
            if (target.Length == 0)
            {
                // Some packaged apps are represented only by a Windows app ID.
                dynamic apps = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                dynamic file = apps.NameSpace(Path.GetDirectoryName(path)).ParseName(Path.GetFileName(path));
                if (file != null)
                {
                    string id = file.ExtendedProperty("System.AppUserModel.ID") as string;
                    if (!String.IsNullOrEmpty(id)) return Make("appid", id, name);
                }
            }
            // Keep only the verified executable. Do not copy arguments, working directory or icon.
            return Program(target, name);
        }

        // Query the Windows reparse tag without following a link. WIN32_FIND_DATAW
        // contains the tag at dwReserved0 and the file attributes in its first word.
        [StructLayout(LayoutKind.Explicit, Size = 592)]
        struct FindData
        {
            [FieldOffset(0)] public uint Attributes;
            [FieldOffset(36)] public uint Tag;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindFirstFile(string file, out FindData data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr search);

        static bool LocalPart(string path)
        {
            FindData entry;
            IntPtr h = FindFirstFile(path, out entry);
            if (h == new IntPtr(-1)) return false;
            FindClose(h);
            // Offline, recall-on-open and recall-on-access require fetching content.
            if ((entry.Attributes & 0x00441000u) != 0) return false;
            if ((entry.Attributes & (uint)FileAttributes.ReparsePoint) == 0) return true;
            // Only hydrated Cloud Files tags are allowed, never symlinks or junctions.
            return (entry.Tag & 0xFFFF0FFFu) == 0x9000001Au;
        }

        static void RequireLocal(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"\A[A-Za-z]:\\") ||
                path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new[] { '*', '?' }) >= 0 || Path.GetFullPath(path) != path ||
                new DriveInfo(path.Substring(0, 3)).DriveType != DriveType.Fixed)
                throw new InvalidOperationException("Choose a file on a local drive.");
            string current = path.Substring(0, 3);
            foreach (string part in path.Substring(3).Split('\\'))
            {
                current = Path.Combine(current, part);
                if (!LocalPart(current))
                    throw new InvalidOperationException("Choose a local file outside linked or cloud-only folders.");
            }
            if (!File.Exists(path)) throw new InvalidOperationException("File not found.");
        }

        internal static Item FromFile(string path)
        {
            RequireLocal(path);
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".exe") return Program(path, name);
            if (ext == ".lnk") return Shortcut(path, name);
            if (ext == ".ps1" || ext == ".cmd" || ext == ".bat")
            {
                // Command files are imported as terminal commands, as in the
                // original hub. Nothing runs during import or tile creation.
                var script = FromTerminal("& '" + path.Replace("'", "''") + "'", null);
                script.name = name;
                return script;
            }
            if (ext == ".url")
            {
                if (new FileInfo(path).Length > 65536) throw new InvalidOperationException("Internet shortcut is too large.");
                foreach (string line in File.ReadLines(path))
                {
                    var m = Regex.Match(line, @"^\s*URL\s*=\s*(.+)$", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        var item = FromUrl(m.Groups[1].Value);
                        item.name = name;
                        return item;
                    }
                }
                throw new InvalidOperationException("No link found in this internet shortcut.");
            }
            throw new InvalidOperationException(DropHelp);
        }

        static string ReadText(object value, string format)
        {
            var stream = value as MemoryStream;
            if (stream != null && stream.Length > 32768) return null;
            byte[] bytes = stream != null ? stream.ToArray() : value as byte[];
            if (bytes == null) return value as string;
            if (bytes.Length > 32768) return null;
            bool wide = format == "UniformResourceLocatorW" || (bytes.Length > 1 && bytes[1] == 0);
            return (wide ? Encoding.Unicode : Encoding.UTF8).GetString(bytes);
        }

        internal static Item Parse(IDataObject data)
        {
            if (data == null) throw new InvalidOperationException(DropHelp);
            if (data.GetDataPresent(DataFormats.FileDrop, false))
            {
                string[] files = data.GetData(DataFormats.FileDrop, false) as string[];
                if (files != null && files.Length == 1) return FromFile(files[0]);
                throw new InvalidOperationException(DropHelp);
            }
            foreach (string format in new[] { "UniformResourceLocatorW", "UniformResourceLocator",
                                                "text/uri-list", DataFormats.UnicodeText, DataFormats.Text })
            {
                if (!data.GetDataPresent(format, false)) continue;
                string raw = ReadText(data.GetData(format, false), format);
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string text = raw.Trim('\0', '\uFEFF').Trim();
                if (format == "text/uri-list")
                    text = Regex.Replace(text, @"(?m)^#[^\n]*\n?", "").Trim();
                if (text.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase)) return Store(text, null);
                return FromUrl(text);
            }
            throw new InvalidOperationException(DropHelp);
        }
    }
}
