using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace AIHub
{
    internal static class Targets
    {
        const string ChatGptId = "OpenAI.Codex_2p2nqsd0c76g0!App";
        const string TerminalId = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Read the shell's actual registered item. Do not search for a similarly named file.
        static dynamic StoreItem(string id)
        {
            if (String.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"\A[A-Za-z0-9.-]{3,50}_[A-Za-z0-9]{13}![A-Za-z0-9.\-]{1,64}\z"))
                return null;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
            dynamic item = shell.NameSpace("shell:AppsFolder").ParseName(id);
            if (item == null || !String.Equals((string)item.ExtendedProperty("System.AppUserModel.ID"), id, StringComparison.OrdinalIgnoreCase))
                return null;
            return item;
        }

        static bool LocalExe(string file)
        {
            if (String.IsNullOrEmpty(file) || !Regex.IsMatch(file, @"\A[A-Za-z]:\\") ||
                !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                file.Substring(2).IndexOfAny(new char[] {':', '/', '"', '<', '>', '|', '?', '*'}) >= 0 ||
                file != Path.GetFullPath(file) || new DriveInfo(file.Substring(0, 3)).DriveType != DriveType.Fixed)
                return false;
            // Reject junctions and symbolic links before following them, including parent folders.
            string current = file.Substring(0, 3);
            foreach (string part in file.Substring(3).Split('\\'))
            {
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ")) return false;
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return File.Exists(file);
        }

        static string Usable(string path)
        {
            try { return LocalExe(path) ? path : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static string PackagedExe(string id, string relative)
        {
            try
            {
                dynamic item = StoreItem(id);
                if (item == null) return null;
                string root = item.ExtendedProperty("System.AppUserModel.PackageInstallPath") as string;
                return String.IsNullOrEmpty(root) ? null : Usable(Path.Combine(root, relative));
            }
            catch (Exception) { return null; }
        }

        static string TerminalTool(string name)
        {
            // Known locations for the two built-in names. Other commands are
            // resolved by PowerShell (PATH, aliases, functions) or by an explicit
            // local executable path, restoring the original terminal behaviour.
            if (name == "codex")
                return PackagedExe(ChatGptId, @"app\resources\codex.exe")
                    ?? Usable(Path.Combine(Home, @"Apps\.local\bin\codex.exe"))
                    ?? Usable(Path.Combine(Home, @".local\bin\codex.exe"));
            if (name == "claude")
                return Usable(Path.Combine(Home, @"Apps\.local\bin\claude.exe"))
                    ?? Usable(Path.Combine(Home, @".local\bin\claude.exe"));
            return null;
        }

        static bool OnPath(string name)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] extensions = {".exe", ".cmd", ".bat", ".com"};
            foreach (string folder in path.Split(';'))
            {
                if (String.IsNullOrWhiteSpace(folder)) continue;
                try
                {
                    foreach (string extension in extensions)
                        if (File.Exists(Path.Combine(folder.Trim().Trim('"'), name + extension))) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        static string TerminalCommand(string target)
        {
            string text = target.Trim();
            if (text.Length > 2048) throw new InvalidOperationException("The terminal command is too long.");
            foreach (string builtIn in new[] {"codex", "claude"})
            {
                if (!text.Equals(builtIn, StringComparison.OrdinalIgnoreCase) &&
                    !(text.StartsWith(builtIn, StringComparison.OrdinalIgnoreCase) && Char.IsWhiteSpace(text[builtIn.Length])))
                    continue;
                string rest = text.Substring(builtIn.Length).TrimStart();
                string tool = TerminalTool(builtIn);
                if (tool == null && !OnPath(builtIn))
                    throw new InvalidOperationException(builtIn + " was not found. Choose its .exe, add it to PATH, or enter another command.");
                if (tool == null) return text;
                return "& '" + tool.Replace("'", "''") + "'" + (rest.Length > 0 ? " " + rest : "");
            }
            string direct = Usable(text);
            if (direct != null) return "& '" + direct.Replace("'", "''") + "'";
            // Arbitrary PowerShell command text, exactly as the original terminal
            // tiles allowed. It runs only after the connection gate passes.
            return text;
        }

        static string WorkingDir(string cwd)
        {
            if (String.IsNullOrWhiteSpace(cwd)) return Home;
            string dir = cwd.Trim();
            if (dir.Length > 3) dir = dir.TrimEnd('\\');
            if (!Regex.IsMatch(dir, @"\A[A-Za-z]:\\") || dir.Substring(2).IndexOf(':') >= 0 ||
                dir.IndexOfAny(new char[] {'"', '<', '>', '|', '?', '*'}) >= 0 ||
                dir != Path.GetFullPath(dir) ||
                new DriveInfo(dir.Substring(0, 3)).DriveType != DriveType.Fixed)
                throw new InvalidOperationException("Choose a folder on a local fixed drive.");
            string current = dir.Substring(0, 3);
            foreach (string part in dir.Substring(3).Split('\\'))
            {
                if (part.Length == 0) continue;
                if (part.EndsWith(".") || part.EndsWith(" ")) throw new InvalidOperationException("Choose a normal local folder.");
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Choose a local folder outside linked or redirected folders.");
            }
            if (!Directory.Exists(dir)) throw new InvalidOperationException("The working folder does not exist.");
            return dir;
        }

        static Action Resolve(string kind, string target, string cwd = null)
        {
            if (String.IsNullOrWhiteSpace(target) || target != target.Trim() || Regex.IsMatch(target, "[\\x00-\\x1f\\x7f]"))
                throw new InvalidOperationException("Missing or invalid target.");
            if (kind == "appid")
            {
                dynamic app = StoreItem(target);
                if (app == null) throw new InvalidOperationException("Store app not installed.");
                return delegate { app.InvokeVerb(); };
            }
            var start = new ProcessStartInfo { UseShellExecute = true };
            switch (kind)
            {
                case "url":
                    Uri uri;
                    if (!target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        target.IndexOfAny(new char[] {'\\', '"'}) >= 0 ||
                        !Uri.TryCreate(target, UriKind.Absolute, out uri) ||
                        uri.Scheme != Uri.UriSchemeHttps || String.IsNullOrEmpty(uri.Host) ||
                        uri.UserInfo.Length > 0 || uri.IsLoopback || !uri.IsWellFormedOriginalString())
                        throw new InvalidOperationException("Use an HTTPS web address.");
                    start.FileName = uri.AbsoluteUri;
                    break;
                case "exe":
                    if (Usable(target) == null)
                        throw new InvalidOperationException("Choose an installed local .exe file.");
                    start.FileName = target;
                    start.WorkingDirectory = Path.GetDirectoryName(target);
                    break;
                case "cli":
                    string command = TerminalCommand(target);
                    string directory = WorkingDir(cwd);
                    string wt = PackagedExe(TerminalId, "WindowsTerminal.exe");
                    string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                    start.WorkingDirectory = directory;
                    if (wt != null)
                    {
                        start.FileName = wt;
                        start.Arguments = "-d \"" + directory + "\" powershell.exe -NoExit -Command " + command;
                    }
                    else
                    {
                        start.FileName = File.Exists(ps) ? ps : "powershell.exe";
                        start.Arguments = "-NoExit -Command " + command;
                    }
                    break;
                default:
                    throw new InvalidOperationException("Unsupported target type.");
            }
            return delegate { using (Process process = Process.Start(start)) { } };
        }

        internal static string Unavailable(string kind, string target, string cwd = null)
        {
            try { Resolve(kind, target, cwd); return null; }
            catch (InvalidOperationException ex) { return ex.Message; }
            catch (Exception) { return "Windows could not verify this target."; }
        }

        internal static void Open(string kind, string target, string cwd = null)
        {
            Resolve(kind, target, cwd)();
        }
    }
}
