using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using HearthPortableWebServer.Manager.Models;

namespace HearthPortableWebServer.Manager.Services
{
    public sealed class ManagerConfig
    {
        private const string ConfigFileName = "manager_sites.json";
        private const string ExampleConfigFileName = "manager_sites.example.json";
        public List<SiteEntry> Sites { get; set; }

        public ManagerConfig()
        {
            Sites = new List<SiteEntry>();
        }

        public static string GetAppDirectory()
        {
            try
            {
                string asmLocation = typeof(ManagerConfig).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLocation))
                {
                    string dir = Path.GetDirectoryName(asmLocation);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        return dir;
                    }
                }
            }
            catch { }

            string startup = AppDomain.CurrentDomain.BaseDirectory;
            return !string.IsNullOrEmpty(startup) ? startup : ".";
        }

        private static string _instanceId;

        /// <summary>
        /// Deterministic 16-hex-char identifier derived from this executable's normalized folder path.
        /// Used to scope Named Pipe IPC, cross-process mutexes, and secondary service names so multiple
        /// portable copies in different folders never collide.
        /// </summary>
        public static string GetInstanceId()
        {
            if (!string.IsNullOrEmpty(_instanceId)) return _instanceId;
            try
            {
                string dir = Path.GetFullPath(GetAppDirectory())
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .ToLowerInvariant();
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(dir));
                    StringBuilder sb = new StringBuilder(16);
                    for (int i = 0; i < 8; i++)
                    {
                        sb.Append(hash[i].ToString("x2"));
                    }
                    _instanceId = sb.ToString();
                    return _instanceId;
                }
            }
            catch
            {
                _instanceId = "default";
                return _instanceId;
            }
        }

        public static string ConfigPath()
        {
            return Path.Combine(GetAppDirectory(), ConfigFileName);
        }

        public static string ResolveRootAbsolute(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return Path.Combine(GetAppDirectory(), "wwwroot");
            }
            string trimmed = root.Trim();
            string fullPath = Path.IsPathRooted(trimmed)
                ? Path.GetFullPath(trimmed)
                : Path.GetFullPath(Path.Combine(GetAppDirectory(), trimmed));

            // A trailing separator escapes the closing quote in the host's --root argument.
            // Preserve drive roots (for example, D:\) while removing separators elsewhere.
            string pathRoot = Path.GetPathRoot(fullPath);
            return fullPath.Length > pathRoot.Length
                ? fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : fullPath;
        }

        public static string FormatRootPath(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return "wwwroot";
            }

            try
            {
                string fullPath = ResolveRootAbsolute(root.Trim());
                string appDir = Path.GetFullPath(GetAppDirectory()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string cleanTarget = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                // If pointing to the exact main EXE root directory
                if (string.Equals(cleanTarget, appDir, StringComparison.OrdinalIgnoreCase))
                {
                    return ".";
                }

                // If pointing to a subfolder inside the main EXE folder (e.g. wwwroot, site2)
                string prefix = appDir + Path.DirectorySeparatorChar;
                if (cleanTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return cleanTarget.Substring(prefix.Length);
                }

                // Other than current folder root path of main EXE -> use absolute path
                return fullPath;
            }
            catch
            {
                return root;
            }
        }

        public static string RelativizePath(string absolutePath)
        {
            return FormatRootPath(absolutePath);
        }

        public static ManagerConfig Load()
        {
            string path = ConfigPath();
            ManagerConfig config = new ManagerConfig();

            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    List<SiteEntry> loaded = serializer.Deserialize<List<SiteEntry>>(json);
                    // An existing file with an empty list ("[]") means the user deleted every site.
                    // Respect that; only seed a default site when no config file exists yet.
                    if (loaded != null)
                    {
                        bool needsResave = false;
                        foreach (SiteEntry s in loaded)
                        {
                            string formatted = FormatRootPath(s.Root);
                            if (!string.Equals(s.Root, formatted, StringComparison.Ordinal))
                            {
                                s.Root = formatted;
                                needsResave = true;
                            }
                        }
                        config.Sites = loaded;
                        if (needsResave)
                        {
                            config.Save();
                        }
                        return config;
                    }
                }
                catch
                {
                    // Fall back if corrupted
                }
            }

            // First-run seeding: if manager_sites.json does not exist yet, seed from
            // manager_sites.example.json (if shipped) so upgrades never overwrite user sites.
            string examplePath = Path.Combine(GetAppDirectory(), ExampleConfigFileName);
            if (!File.Exists(path) && File.Exists(examplePath))
            {
                try
                {
                    string exampleJson = File.ReadAllText(examplePath, Encoding.UTF8);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    List<SiteEntry> seeded = serializer.Deserialize<List<SiteEntry>>(exampleJson);
                    if (seeded != null)
                    {
                        foreach (SiteEntry s in seeded)
                        {
                            s.Root = FormatRootPath(s.Root);
                        }
                        config.Sites = seeded;
                        config.Save();
                        return config;
                    }
                }
                catch { }
            }

            // Auto-migration: Check if existing Settings.txt or server.config exists
            config.Sites = TryMigrateLegacySettings();
            config.Save();
            return config;
        }

        private static List<SiteEntry> TryMigrateLegacySettings()
        {
            List<SiteEntry> list = new List<SiteEntry>();

            string settingsTxt = Path.Combine(GetAppDirectory(), "Settings.txt");
            string serverConfig = Path.Combine(GetAppDirectory(), "server.config");

            int port = 8080;
            string root = "wwwroot";

            if (File.Exists(settingsTxt))
            {
                try
                {
                    string[] lines = File.ReadAllLines(settingsTxt);
                    foreach (string line in lines)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";")) continue;
                        int eq = trimmed.IndexOf('=');
                        if (eq > 0)
                        {
                            string k = trimmed.Substring(0, eq).Trim();
                            string v = trimmed.Substring(eq + 1).Trim();
                            if (string.Equals(k, "port", StringComparison.OrdinalIgnoreCase))
                            {
                                int p;
                                if (int.TryParse(v, out p)) port = p;
                            }
                            else if (string.Equals(k, "root", StringComparison.OrdinalIgnoreCase))
                            {
                                root = v;
                            }
                        }
                    }
                }
                catch { }
            }
            else if (File.Exists(serverConfig))
            {
                try
                {
                    string[] lines = File.ReadAllLines(serverConfig);
                    foreach (string line in lines)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";")) continue;
                        int eq = trimmed.IndexOf('=');
                        if (eq > 0)
                        {
                            string k = trimmed.Substring(0, eq).Trim();
                            string v = trimmed.Substring(eq + 1).Trim();
                            if (string.Equals(k, "Port", StringComparison.OrdinalIgnoreCase))
                            {
                                int p;
                                if (int.TryParse(v, out p)) port = p;
                            }
                            else if (string.Equals(k, "Root", StringComparison.OrdinalIgnoreCase))
                            {
                                root = v;
                            }
                        }
                    }
                }
                catch { }
            }

            list.Add(new SiteEntry("Default Website", port, FormatRootPath(root), false));
            return list;
        }

        // ---- Temporary manual-stop overrides ----
        // Ports the user explicitly stopped from the UI. The service watchdog skips these
        // so it does not auto-restart them, while the persisted AutoStart setting is left
        // untouched and still applies on the next machine boot / service launch.
        private const string ManualStopFileName = "manual_stopped.txt";
        private static readonly object _manualStopLock = new object();

        private static string ManualStopPath()
        {
            return Path.Combine(GetAppDirectory(), ManualStopFileName);
        }

        public static HashSet<int> LoadManualStops()
        {
            HashSet<int> ports = new HashSet<int>();
            lock (_manualStopLock)
            {
                try
                {
                    string path = ManualStopPath();
                    if (!File.Exists(path)) return ports;
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int p;
                        if (int.TryParse(line.Trim(), out p)) ports.Add(p);
                    }
                }
                catch { }
            }
            return ports;
        }

        private static void SaveManualStops(HashSet<int> ports)
        {
            lock (_manualStopLock)
            {
                try
                {
                    string path = ManualStopPath();
                    if (ports.Count == 0)
                    {
                        if (File.Exists(path)) File.Delete(path);
                        return;
                    }
                    List<string> lines = new List<string>();
                    foreach (int p in ports) lines.Add(p.ToString());
                    File.WriteAllLines(path, lines.ToArray());
                }
                catch { }
            }
        }

        public static bool IsManuallyStopped(int port)
        {
            return LoadManualStops().Contains(port);
        }

        public static void SetManuallyStopped(int port, bool stopped)
        {
            HashSet<int> ports = LoadManualStops();
            bool changed = stopped ? ports.Add(port) : ports.Remove(port);
            if (changed) SaveManualStops(ports);
        }

        public static void ClearManualStops()
        {
            SaveManualStops(new HashSet<int>());
        }

        public void Save()
        {
            try
            {
                string path = ConfigPath();
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string rawJson = serializer.Serialize(Sites);
                string formattedJson = PrettyPrintJson(rawJson);
                File.WriteAllText(path, formattedJson, Encoding.UTF8);
            }
            catch { }
        }

        private static string PrettyPrintJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return "[]";
            StringBuilder sb = new StringBuilder();
            int indent = 0;
            bool quoted = false;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"')
                {
                    bool isEscaped = (i > 0 && json[i - 1] == '\\');
                    if (!isEscaped) quoted = !quoted;
                    sb.Append(ch);
                }
                else if (!quoted)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.AppendLine();
                        indent--;
                        sb.Append(new string(' ', Math.Max(0, indent * 2)));
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
