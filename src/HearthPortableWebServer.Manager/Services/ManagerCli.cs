using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using HearthPortableWebServer.Manager.Models;

namespace HearthPortableWebServer.Manager.Services
{
    public static class ManagerCli
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr hFile);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool WriteConsoleInput(
            IntPtr hConsoleInput,
            INPUT_RECORD[] lpBuffer,
            uint nLength,
            out uint lpNumberOfEventsWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUT_RECORD
        {
            [FieldOffset(0)]
            public ushort EventType;
            [FieldOffset(4)]
            public KEY_EVENT_RECORD KeyEvent;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct KEY_EVENT_RECORD
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool bKeyDown;
            public ushort wRepeatCount;
            public ushort wVirtualKeyCode;
            public ushort wVirtualScanCode;
            public char UnicodeChar;
            public uint dwControlKeyState;
        }

        private const int ATTACH_PARENT_PROCESS = -1;
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;
        private const uint FILE_TYPE_UNKNOWN = 0x0000;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const ushort KEY_EVENT = 0x0001;
        private const ushort VK_RETURN = 0x0D;

        private static bool _attachedInteractiveConsole;

        public static void EnsureConsoleAttached()
        {
            _attachedInteractiveConsole = false;
            try
            {
                IntPtr hOut = GetStdHandle(STD_OUTPUT_HANDLE);
                IntPtr hErr = GetStdHandle(STD_ERROR_HANDLE);
                bool hasRedirectedHandle =
                    (hOut != IntPtr.Zero && hOut != new IntPtr(-1) && GetFileType(hOut) != FILE_TYPE_UNKNOWN) ||
                    (hErr != IntPtr.Zero && hErr != new IntPtr(-1) && GetFileType(hErr) != FILE_TYPE_UNKNOWN);

                if (!hasRedirectedHandle)
                {
                    if (AttachConsole(ATTACH_PARENT_PROCESS))
                    {
                        _attachedInteractiveConsole = true;
                        Stream stdout = Console.OpenStandardOutput();
                        StreamWriter outWriter = new StreamWriter(stdout, new UTF8Encoding(false)) { AutoFlush = true };
                        Console.SetOut(outWriter);

                        Stream stderr = Console.OpenStandardError();
                        StreamWriter errWriter = new StreamWriter(stderr, new UTF8Encoding(false)) { AutoFlush = true };
                        Console.SetError(errWriter);

                        Console.WriteLine();
                    }
                }
                else
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                }
            }
            catch
            {
                // Ignore if running headless without parent console
            }
        }

        private static void ReleaseConsoleCleanly()
        {
            if (!_attachedInteractiveConsole) return;
            try
            {
                Console.Out.Flush();
                Console.Error.Flush();

                // WinExe apps run asynchronously when invoked interactively in cmd.exe/powershell.exe:
                // the shell already printed its prompt before AttachConsole wrote our output.
                // Sending a clean Enter key event on CONIN$ redraws the shell prompt at the bottom.
                IntPtr hConIn = CreateFile(
                    "CONIN$",
                    GENERIC_READ | GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (hConIn != IntPtr.Zero && hConIn != new IntPtr(-1))
                {
                    try
                    {
                        INPUT_RECORD[] records = new INPUT_RECORD[2];
                        records[0].EventType = KEY_EVENT;
                        records[0].KeyEvent = new KEY_EVENT_RECORD
                        {
                            bKeyDown = true,
                            wRepeatCount = 1,
                            wVirtualKeyCode = VK_RETURN,
                            UnicodeChar = '\r'
                        };
                        records[1].EventType = KEY_EVENT;
                        records[1].KeyEvent = new KEY_EVENT_RECORD
                        {
                            bKeyDown = false,
                            wRepeatCount = 1,
                            wVirtualKeyCode = VK_RETURN,
                            UnicodeChar = '\r'
                        };
                        uint written;
                        WriteConsoleInput(hConIn, records, 2, out written);
                    }
                    finally
                    {
                        CloseHandle(hConIn);
                    }
                }

                FreeConsole();
            }
            catch { }
            finally
            {
                _attachedInteractiveConsole = false;
            }
        }

        public static bool IsCliInvocation(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string first = (args[0] ?? string.Empty).Trim().ToLowerInvariant();
            return first.StartsWith("-") || first == "/?" || first == "/help" || first == "help";
        }

        public static int Execute(string[] args)
        {
            EnsureConsoleAttached();
            try
            {
                return ExecuteCore(args);
            }
            finally
            {
                ReleaseConsoleCleanly();
            }
        }

        private static int ExecuteCore(string[] args)
        {
            string action = (args[0] ?? string.Empty).Trim().ToLowerInvariant();
            switch (action)
            {
                case "--help":
                case "-help":
                case "-h":
                case "/?":
                case "/help":
                case "help":
                case "--guide":
                case "-guide":
                case "--ai-guide":
                    PrintHelpGuide();
                    return 0;

                case "--list":
                case "-list":
                case "--status":
                case "-status":
                    return RunList(args);

                case "--add":
                case "-add":
                case "--add-site":
                    return RunAdd(args);

                case "--edit":
                case "-edit":
                case "--update":
                case "--edit-site":
                    return RunEdit(args);

                case "--delete":
                case "-delete":
                case "--remove":
                case "--delete-site":
                    return RunDelete(args);

                case "--start":
                case "-start":
                case "--start-site":
                    return RunStart(args);

                case "--stop":
                case "-stop":
                case "--stop-site":
                    return RunStop(args);

                case "--start-all":
                case "-start-all":
                    return RunStartAll();

                case "--stop-all":
                case "-stop-all":
                    return RunStopAll();

                case "--install-service":
                case "-install-service":
                    return RunInstallService();

                case "--uninstall-service":
                case "-uninstall-service":
                    return RunUninstallService();

                default:
                    Console.Error.WriteLine("Unknown option: " + args[0]);
                    Console.Error.WriteLine("Run with --help to view full CLI and AI integration instructions.");
                    return 1;
            }
        }

        private static Dictionary<string, string> ParseFlags(string[] args, int startIndex)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = startIndex; i < args.Length; i++)
            {
                string raw = args[i] ?? string.Empty;
                if (!raw.StartsWith("-")) continue;

                string key = raw.TrimStart('-');
                int eq = key.IndexOf('=');
                if (eq > 0)
                {
                    string val = key.Substring(eq + 1);
                    key = key.Substring(0, eq);
                    map[key] = val;
                }
                else if (i + 1 < args.Length && !(args[i + 1] ?? string.Empty).StartsWith("-"))
                {
                    map[key] = args[++i];
                }
                else
                {
                    map[key] = "true";
                }
            }
            return map;
        }

        private static bool TryParseBool(string val, bool defaultValue)
        {
            if (string.IsNullOrWhiteSpace(val)) return defaultValue;
            string v = val.Trim().ToLowerInvariant();
            if (v == "true" || v == "1" || v == "yes" || v == "on") return true;
            if (v == "false" || v == "0" || v == "no" || v == "off") return false;
            return defaultValue;
        }

        private static string NormalizeEngine(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "ASP.NET";
            string v = raw.Trim();
            if (string.Equals(v, "aspnet", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "asp.net", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "webforms", StringComparison.OrdinalIgnoreCase))
            {
                return "ASP.NET";
            }
            if (string.Equals(v, "php", StringComparison.OrdinalIgnoreCase)) return "PHP";
            if (string.Equals(v, "python", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "py", StringComparison.OrdinalIgnoreCase)) return "Python";
            if (string.Equals(v, "node", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "nodejs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "node.js", StringComparison.OrdinalIgnoreCase))
            {
                return "Node.js";
            }
            if (string.Equals(v, "dotnet", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, ".net core", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "dotnetcore", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "aspnetcore", StringComparison.OrdinalIgnoreCase))
            {
                return ".NET Core";
            }
            if (string.Equals(v, "other", StringComparison.OrdinalIgnoreCase)) return "Other";
            return v;
        }

        private static SiteEntry FindTargetSite(ManagerConfig config, Dictionary<string, string> flags, out string error)
        {
            error = null;
            string idVal;
            if (flags.TryGetValue("id", out idVal) && !string.IsNullOrWhiteSpace(idVal))
            {
                foreach (SiteEntry s in config.Sites)
                {
                    if (string.Equals(s.Id, idVal.Trim(), StringComparison.OrdinalIgnoreCase))
                        return s;
                }
                error = "No site found with Id '" + idVal + "'.";
                return null;
            }

            string portVal;
            if (flags.TryGetValue("port", out portVal) || flags.TryGetValue("p", out portVal))
            {
                int port;
                if (!int.TryParse(portVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
                {
                    error = "Invalid port number: " + portVal;
                    return null;
                }
                foreach (SiteEntry s in config.Sites)
                {
                    if (s.Port == port) return s;
                }
                error = "No site configured on port " + port + ".";
                return null;
            }

            string nameVal;
            if (flags.TryGetValue("name", out nameVal) || flags.TryGetValue("n", out nameVal))
            {
                SiteEntry match = null;
                foreach (SiteEntry s in config.Sites)
                {
                    if (string.Equals(s.Name, nameVal.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        if (match != null)
                        {
                            error = "Multiple sites share the name '" + nameVal + "'. Specify --port <port> instead.";
                            return null;
                        }
                        match = s;
                    }
                }
                if (match != null) return match;
                error = "No site found with name '" + nameVal + "'.";
                return null;
            }

            error = "Specify target site with --port <port> or --name \"<site_name>\" (or --id <id>).";
            return null;
        }

        private static string ResolveLiveState(SiteEntry site, Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap)
        {
            if (ipcMap != null)
            {
                ManagerIpc.SiteStatusDto dto;
                if (ipcMap.TryGetValue(site.Port, out dto))
                {
                    return dto.State ?? "Stopped";
                }
            }
            if (ProcessSupervisor.IsRunning(site.Port)) return "Running";
            if (ProcessSupervisor.IsPortListening(site.Port)) return "PortInUse";
            return "Stopped";
        }

        private static int FindNextFreePort(ManagerConfig config, int startPort)
        {
            int candidate = startPort > 0 ? startPort : 8080;
            while (candidate <= 65535)
            {
                bool taken = false;
                foreach (SiteEntry s in config.Sites)
                {
                    if (s.Port == candidate)
                    {
                        taken = true;
                        break;
                    }
                }
                if (!taken && !ProcessSupervisor.IsPortListening(candidate))
                {
                    return candidate;
                }
                candidate++;
            }
            return 8080;
        }

        private static int RunList(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            bool asJson = flags.ContainsKey("json");

            ManagerConfig config = ManagerConfig.Load();
            ManagerIpc.IpcResponse ipcResp = ManagerIpcClient.TryGetStatus();
            bool serviceConnected = ipcResp != null && ipcResp.Ok;
            Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap = null;

            if (serviceConnected && ipcResp.Sites != null)
            {
                ipcMap = new Dictionary<int, ManagerIpc.SiteStatusDto>();
                foreach (ManagerIpc.SiteStatusDto dto in ipcResp.Sites)
                {
                    ipcMap[dto.Port] = dto;
                }
            }

            string svcName = ServiceControllerHelper.ServiceName;
            string svcStatus = serviceConnected ? "Running (IPC Connected)" : ServiceControllerHelper.GetServiceStatusText();

            if (asJson)
            {
                List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
                foreach (SiteEntry s in config.Sites)
                {
                    Dictionary<string, object> row = new Dictionary<string, object>();
                    row["Id"] = s.Id;
                    row["Name"] = s.Name;
                    row["Engine"] = string.IsNullOrEmpty(s.Engine) ? "ASP.NET" : s.Engine;
                    row["Port"] = s.Port;
                    row["Url"] = "http://localhost:" + s.Port + "/";
                    row["Status"] = ResolveLiveState(s, ipcMap);
                    row["AutoStart"] = s.AutoStart;
                    row["AutoRestart"] = s.AutoRestart;
                    row["Root"] = s.Root;
                    row["ResolvedRoot"] = ManagerConfig.ResolveRootAbsolute(s.Root);
                    row["Script"] = s.Script ?? string.Empty;
                    row["Executable"] = s.Executable ?? string.Empty;
                    items.Add(row);
                }

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["HearthDirectory"] = ManagerConfig.GetAppDirectory();
                payload["ConfigFile"] = ManagerConfig.ConfigPath();
                payload["ServiceName"] = svcName;
                payload["ServiceStatus"] = svcStatus;
                payload["TotalSites"] = items.Count;
                payload["Sites"] = items;

                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Console.WriteLine(serializer.Serialize(payload));
                return 0;
            }

            Console.WriteLine("Hearth Directory : " + ManagerConfig.GetAppDirectory());
            Console.WriteLine("Config File      : " + ManagerConfig.ConfigPath());
            Console.WriteLine("Windows Service  : " + svcName + " [" + svcStatus + "]");
            Console.WriteLine("Total Sites      : " + config.Sites.Count);
            Console.WriteLine();

            if (config.Sites.Count == 0)
            {
                Console.WriteLine("(No websites configured in manager_sites.json)");
                return 0;
            }

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0,-11} | {1,-6} | {2,-10} | {3,-9} | {4,-11} | {5,-24} | {6}",
                "STATUS", "PORT", "ENGINE", "AUTOSTART", "AUTORESTART", "NAME", "ROOT"));
            Console.WriteLine(new string('-', 105));

            foreach (SiteEntry s in config.Sites)
            {
                string state = ResolveLiveState(s, ipcMap);
                string engine = string.IsNullOrEmpty(s.Engine) ? "ASP.NET" : s.Engine;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-11} | {1,-6} | {2,-10} | {3,-9} | {4,-11} | {5,-24} | {6}",
                    state,
                    s.Port,
                    engine,
                    s.AutoStart ? "true" : "false",
                    s.AutoRestart ? "true" : "false",
                    s.Name,
                    ManagerConfig.ResolveRootAbsolute(s.Root)));
            }

            return 0;
        }

        private static int RunAdd(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            ManagerConfig config = ManagerConfig.Load();

            string engineVal;
            string engine = flags.TryGetValue("engine", out engineVal) ? NormalizeEngine(engineVal) : "PHP";

            int port;
            string portVal;
            if (flags.TryGetValue("port", out portVal) || flags.TryGetValue("p", out portVal))
            {
                if (string.Equals(portVal, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    port = FindNextFreePort(config, 8090);
                }
                else if (!int.TryParse(portVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                {
                    Console.Error.WriteLine("Error: Invalid --port value '" + portVal + "'. Provide 1-65535 or omit for auto-assignment.");
                    return 1;
                }
            }
            else
            {
                int defaultStart = string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase) ? 8080 : 8090;
                port = FindNextFreePort(config, defaultStart);
            }

            foreach (SiteEntry existing in config.Sites)
            {
                if (existing.Port == port)
                {
                    Console.Error.WriteLine("Error: Port " + port + " is already assigned to site '" + existing.Name + "'.");
                    return 1;
                }
            }

            string name;
            if (!flags.TryGetValue("name", out name) && !flags.TryGetValue("n", out name))
            {
                name = "Website " + port;
            }
            name = (name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(name))
            {
                Console.Error.WriteLine("Error: --name cannot be empty.");
                return 1;
            }

            string rootRaw;
            if (!flags.TryGetValue("root", out rootRaw) && !flags.TryGetValue("r", out rootRaw))
            {
                Console.Error.WriteLine("Error: --root \"<folder_path>\" is required when adding a site.");
                return 1;
            }

            string formattedRoot = ManagerConfig.FormatRootPath(rootRaw);
            string resolvedRoot = ManagerConfig.ResolveRootAbsolute(formattedRoot);
            try
            {
                Directory.CreateDirectory(resolvedRoot);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error creating root directory '" + resolvedRoot + "': " + ex.Message);
                return 1;
            }

            string script = string.Empty;
            flags.TryGetValue("script", out script);
            if (string.IsNullOrWhiteSpace(script))
            {
                if (string.Equals(engine, "Python", StringComparison.OrdinalIgnoreCase)) script = "app.py";
                else if (string.Equals(engine, "Node.js", StringComparison.OrdinalIgnoreCase)) script = "server.js";
                else script = string.Empty;
            }
            if (string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                script = string.Empty;
            }

            string exe = string.Empty;
            if (!flags.TryGetValue("exe", out exe))
            {
                flags.TryGetValue("executable", out exe);
            }
            if (string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                exe = string.Empty;
            }

            string autoStartStr;
            bool autoStart = flags.TryGetValue("autostart", out autoStartStr)
                ? TryParseBool(autoStartStr, true)
                : true;

            string autoRestartStr;
            bool defaultAutoRestart = !string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase);
            bool autoRestart = flags.TryGetValue("autorestart", out autoRestartStr)
                ? TryParseBool(autoRestartStr, defaultAutoRestart)
                : defaultAutoRestart;
            if (string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                autoRestart = false;
            }

            SiteEntry site = new SiteEntry(name, port, formattedRoot, autoStart, engine, script ?? string.Empty, exe ?? string.Empty, autoRestart);
            config.Sites.Add(site);
            config.Save();
            ManagerConfig.SetManuallyStopped(port, false);

            bool shouldStartNow = autoStart;
            string startNowStr;
            if (flags.TryGetValue("start", out startNowStr))
            {
                shouldStartNow = TryParseBool(startNowStr, autoStart);
            }

            ManagerIpcClient.TryReload();

            string startNote = "Saved (Stopped)";
            if (shouldStartNow)
            {
                bool started;
                string startErr;
                if (ManagerIpcClient.TryStartSite(port, out started, out startErr))
                {
                    startNote = started ? "Running (started via HearthManagerService)" : ("Saved, but failed to start: " + startErr);
                }
                else
                {
                    started = ProcessSupervisor.StartSite(site, out startErr);
                    startNote = started ? "Running (started directly)" : ("Saved, but failed to start: " + startErr);
                }
            }

            Console.WriteLine("Added website '" + site.Name + "':");
            Console.WriteLine("  Id          : " + site.Id);
            Console.WriteLine("  Engine      : " + site.Engine);
            Console.WriteLine("  Port        : " + site.Port + " (http://localhost:" + site.Port + "/)");
            Console.WriteLine("  Root        : " + resolvedRoot);
            Console.WriteLine("  AutoStart   : " + (site.AutoStart ? "true" : "false"));
            Console.WriteLine("  AutoRestart : " + (site.AutoRestart ? "true" : "false"));
            Console.WriteLine("  State       : " + startNote);
            return 0;
        }

        private static int RunEdit(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            ManagerConfig config = ManagerConfig.Load();

            string err;
            SiteEntry site = FindTargetSite(config, flags, out err);
            if (site == null)
            {
                Console.Error.WriteLine("Error: " + err);
                return 1;
            }

            string newName = site.Name;
            string v;
            if (flags.TryGetValue("new-name", out v))
            {
                newName = v.Trim();
            }
            else if ((flags.ContainsKey("port") || flags.ContainsKey("p") || flags.ContainsKey("id")) &&
                     (flags.TryGetValue("name", out v) || flags.TryGetValue("n", out v)))
            {
                newName = v.Trim();
            }

            if (string.IsNullOrEmpty(newName))
            {
                Console.Error.WriteLine("Error: Site name cannot be empty.");
                return 1;
            }

            string newEngine = string.IsNullOrEmpty(site.Engine) ? "ASP.NET" : site.Engine;
            if (flags.TryGetValue("engine", out v))
            {
                newEngine = NormalizeEngine(v);
            }

            int newPort = site.Port;
            if (flags.TryGetValue("new-port", out v))
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out newPort) || newPort < 1 || newPort > 65535)
                {
                    Console.Error.WriteLine("Error: Invalid --new-port value '" + v + "'.");
                    return 1;
                }
            }
            else if (!flags.ContainsKey("port") && !flags.ContainsKey("p") &&
                     (flags.TryGetValue("set-port", out v)))
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out newPort) || newPort < 1 || newPort > 65535)
                {
                    Console.Error.WriteLine("Error: Invalid --set-port value '" + v + "'.");
                    return 1;
                }
            }

            foreach (SiteEntry other in config.Sites)
            {
                if (other != site && other.Port == newPort)
                {
                    Console.Error.WriteLine("Error: Port " + newPort + " is already assigned to site '" + other.Name + "'.");
                    return 1;
                }
            }

            string newRoot = site.Root;
            if (flags.TryGetValue("root", out v) || flags.TryGetValue("r", out v))
            {
                newRoot = ManagerConfig.FormatRootPath(v);
                string absRoot = ManagerConfig.ResolveRootAbsolute(newRoot);
                try { Directory.CreateDirectory(absRoot); } catch { }
            }

            string newScript = site.Script ?? string.Empty;
            if (flags.TryGetValue("script", out v))
            {
                newScript = v ?? string.Empty;
            }

            string newExe = site.Executable ?? string.Empty;
            if (flags.TryGetValue("exe", out v) || flags.TryGetValue("executable", out v))
            {
                newExe = v ?? string.Empty;
            }

            bool newAutoStart = site.AutoStart;
            if (flags.TryGetValue("autostart", out v))
            {
                newAutoStart = TryParseBool(v, site.AutoStart);
            }

            bool newAutoRestart = site.AutoRestart;
            if (flags.TryGetValue("autorestart", out v))
            {
                newAutoRestart = TryParseBool(v, site.AutoRestart);
            }

            if (string.Equals(newEngine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                newScript = string.Empty;
                newExe = string.Empty;
                newAutoRestart = false;
            }

            int oldPort = site.Port;
            bool wasRunning = IsPortCurrentlyRunning(oldPort);
            bool processSettingsChanged =
                oldPort != newPort ||
                !string.Equals(site.Engine ?? "", newEngine, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(site.Root ?? "", newRoot, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(site.Script ?? "", newScript, StringComparison.Ordinal) ||
                !string.Equals(site.Executable ?? "", newExe, StringComparison.OrdinalIgnoreCase);

            if (processSettingsChanged)
            {
                if (!ManagerIpcClient.TryStopSiteForReconfig(oldPort))
                {
                    ProcessSupervisor.StopSite(oldPort);
                }
                if (oldPort != newPort)
                {
                    ManagerConfig.SetManuallyStopped(oldPort, false);
                }
            }

            site.Name = newName;
            site.Engine = newEngine;
            site.Port = newPort;
            site.Root = newRoot;
            site.Script = newScript;
            site.Executable = newExe;
            site.AutoStart = newAutoStart;
            site.AutoRestart = newAutoRestart;
            config.Save();

            ManagerIpcClient.TryReload();

            if (processSettingsChanged && (wasRunning || newAutoStart))
            {
                bool started;
                string startErr;
                if (!ManagerIpcClient.TryStartSite(newPort, out started, out startErr))
                {
                    ManagerConfig.SetManuallyStopped(newPort, false);
                    ProcessSupervisor.StartSite(site, out startErr);
                }
            }

            Console.WriteLine("Updated website '" + site.Name + "' (Port " + site.Port + ", Engine " + site.Engine + ", Root " + ManagerConfig.ResolveRootAbsolute(site.Root) + ").");
            return 0;
        }

        private static int RunDelete(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            ManagerConfig config = ManagerConfig.Load();

            string err;
            SiteEntry site = FindTargetSite(config, flags, out err);
            if (site == null)
            {
                Console.Error.WriteLine("Error: " + err);
                return 1;
            }

            int deletedPort = site.Port;
            string deletedName = site.Name;
            config.Sites.Remove(site);
            config.Save();

            if (!ManagerIpcClient.TryStopSiteForReconfig(deletedPort))
            {
                ProcessSupervisor.StopSite(deletedPort);
            }
            ManagerConfig.SetManuallyStopped(deletedPort, false);
            ManagerIpcClient.TryReload();

            Console.WriteLine("Deleted website entry '" + deletedName + "' (Port " + deletedPort + "). Files on disk were NOT deleted.");
            return 0;
        }

        private static int RunStart(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            ManagerConfig config = ManagerConfig.Load();

            string err;
            SiteEntry site = FindTargetSite(config, flags, out err);
            if (site == null)
            {
                Console.Error.WriteLine("Error: " + err);
                return 1;
            }

            ManagerConfig.SetManuallyStopped(site.Port, false);
            bool ok;
            string startErr;
            if (!ManagerIpcClient.TryStartSite(site.Port, out ok, out startErr))
            {
                ok = ProcessSupervisor.StartSite(site, out startErr);
            }

            if (!ok)
            {
                Console.Error.WriteLine("Failed to start '" + site.Name + "' on port " + site.Port + ": " + (startErr ?? "Unknown error"));
                return 1;
            }

            Console.WriteLine("Started '" + site.Name + "' at http://localhost:" + site.Port + "/");
            return 0;
        }

        private static int RunStop(string[] args)
        {
            Dictionary<string, string> flags = ParseFlags(args, 1);
            ManagerConfig config = ManagerConfig.Load();

            string err;
            SiteEntry site = FindTargetSite(config, flags, out err);
            if (site == null)
            {
                Console.Error.WriteLine("Error: " + err);
                return 1;
            }

            ManagerConfig.SetManuallyStopped(site.Port, true);
            bool ok;
            string stopErr;
            if (!ManagerIpcClient.TryStopSite(site.Port, out ok, out stopErr))
            {
                ok = ProcessSupervisor.StopSite(site.Port);
            }

            Console.WriteLine("Stopped '" + site.Name + "' on port " + site.Port + (ok ? "." : " (already stopped)."));
            return 0;
        }

        private static int RunStartAll()
        {
            List<string> ipcErrors;
            if (!ManagerIpcClient.TryStartAll(out ipcErrors))
            {
                ManagerConfig.ClearManualStops();
                ManagerConfig config = ManagerConfig.Load();
                ipcErrors = new List<string>();
                ProcessSupervisor.StartAll(config.Sites, false, ipcErrors);
            }

            if (ipcErrors != null && ipcErrors.Count > 0)
            {
                foreach (string e in ipcErrors)
                {
                    Console.Error.WriteLine("Warning: " + e);
                }
                Console.WriteLine("Start-all completed with " + ipcErrors.Count + " warning(s).");
                return 1;
            }

            Console.WriteLine("All configured websites started.");
            return 0;
        }

        private static int RunStopAll()
        {
            if (!ManagerIpcClient.TryStopAll())
            {
                ManagerConfig config = ManagerConfig.Load();
                foreach (SiteEntry s in config.Sites)
                {
                    ManagerConfig.SetManuallyStopped(s.Port, true);
                }
                ProcessSupervisor.StopAll(config.Sites);
            }

            Console.WriteLine("All configured websites stopped.");
            return 0;
        }

        private static int RunInstallService()
        {
            string err;
            if (!ServiceControllerHelper.InstallService(out err))
            {
                Console.Error.WriteLine("Error: " + (err ?? "Failed to install Windows Service."));
                return 1;
            }
            ServiceControllerHelper.StartService();
            Console.WriteLine("Service '" + ServiceControllerHelper.ServiceName + "' installed and started. Status: " + ServiceControllerHelper.GetServiceStatusText());
            return 0;
        }

        private static int RunUninstallService()
        {
            string err;
            if (!ServiceControllerHelper.UninstallService(out err))
            {
                Console.Error.WriteLine("Error: " + (err ?? "Failed to uninstall Windows Service."));
                return 1;
            }
            Console.WriteLine("Windows Service uninstalled.");
            return 0;
        }

        private static bool IsPortCurrentlyRunning(int port)
        {
            ManagerIpc.IpcResponse resp = ManagerIpcClient.TryGetStatus();
            if (resp != null && resp.Ok && resp.Sites != null)
            {
                foreach (ManagerIpc.SiteStatusDto dto in resp.Sites)
                {
                    if (dto.Port == port)
                    {
                        return string.Equals(dto.State, "Running", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            return ProcessSupervisor.IsRunning(port);
        }

        private static void PrintHelpGuide()
        {
            string exePath = Path.Combine(ManagerConfig.GetAppDirectory(), "HearthPortableWebServer.Manager.exe");
            string configPath = ManagerConfig.ConfigPath();

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Hearth Portable Web Server - CLI & AI Agent Guide");
            sb.AppendLine();
            sb.AppendLine("Executable : " + exePath);
            sb.AppendLine("Config JSON: " + configPath + " (UTF-8 without BOM)");
            sb.AppendLine("Service    : " + ServiceControllerHelper.ServiceName + " [" + ServiceControllerHelper.GetServiceStatusText() + "]");
            sb.AppendLine();
            sb.AppendLine("## 1. Multi-Site Manager CLI Commands (Recommended)");
            sb.AppendLine();
            sb.AppendLine("Launch GUI (no arguments):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe");
            sb.AppendLine();
            sb.AppendLine("Show this CLI & AI guide:");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --help    (aliases: -help, -h, /?, --guide)");
            sb.AppendLine();
            sb.AppendLine("List all websites & live running status (human table or JSON):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --list");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --list --json");
            sb.AppendLine();
            sb.AppendLine("Add a new website (auto-picks next free port if --port is omitted; starts immediately if --autostart true):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --add --name \"my-site\" --engine PHP --root \"C:\\www\\my-site\" [--port 8090] [--autostart true] [--autorestart true] [--script \"\"] [--exe \"\"]");
            sb.AppendLine("  Supported --engine values: \"PHP\", \"ASP.NET\", \"Python\", \"Node.js\", \".NET Core\", \"Other\"");
            sb.AppendLine();
            sb.AppendLine("Edit an existing website (match target by --port <port>, --name \"<name>\", or --id <id>):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --edit --name \"my-site\" [--new-name \"new-site\"] [--new-port 8091] [--engine PHP] [--root \"C:\\www\\new-site\"] [--autostart true] [--autorestart true] [--script \"\"] [--exe \"\"]");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --edit --port 8090 --root \"C:\\www\\updated-folder\"");
            sb.AppendLine();
            sb.AppendLine("Start / Stop a single website (communicates with HearthManagerService over Named Pipe IPC when running):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --start --name \"my-site\"   (or --start --port 8090)");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --stop --name \"my-site\"    (or --stop --port 8090)");
            sb.AppendLine();
            sb.AppendLine("Start / Stop all configured websites:");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --start-all");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --stop-all");
            sb.AppendLine();
            sb.AppendLine("Delete a website entry (stops running server first; does NOT delete files on disk):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --delete --name \"my-site\"  (or --delete --port 8090)");
            sb.AppendLine();
            sb.AppendLine("Install / Uninstall background Windows Service (Admin required):");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --install-service");
            sb.AppendLine("  HearthPortableWebServer.Manager.exe --uninstall-service");
            sb.AppendLine("  (Service entrypoint used by Windows SCM: HearthPortableWebServer.Manager.exe --service)");
            sb.AppendLine();
            sb.AppendLine("## 2. Direct Configuration via manager_sites.json (Alternative)");
            sb.AppendLine();
            sb.AppendLine("Sites are stored in manager_sites.json (UTF-8 without BOM):");
            sb.AppendLine("  [");
            sb.AppendLine("    {");
            sb.AppendLine("      \"Id\": \"32-char-hex-guid\",");
            sb.AppendLine("      \"Name\": \"my-site\",");
            sb.AppendLine("      \"Engine\": \"PHP\",");
            sb.AppendLine("      \"Port\": 8090,");
            sb.AppendLine("      \"Root\": \"C:\\\\www\\\\my-site\",");
            sb.AppendLine("      \"Script\": \"\",");
            sb.AppendLine("      \"Executable\": \"\",");
            sb.AppendLine("      \"AutoStart\": true,");
            sb.AppendLine("      \"AutoRestart\": true");
            sb.AppendLine("    }");
            sb.AppendLine("  ]");
            sb.AppendLine();
            sb.AppendLine("Field notes:");
            sb.AppendLine("  - Root: Do not end with a trailing backslash. Leave Executable empty \"\" to auto-use bundled runtimes (<HEARTH_DIR>\\runtimes\\php|python|node), project .venv, or system PATH.");
            sb.AppendLine("  - Script defaults: ASP.NET=\"\", PHP=\"\" (optional router), Python=\"app.py\", Node.js=\"server.js\", .NET Core=\"run\" or \"App.exe\".");
            sb.AppendLine("  - When HearthManagerService is Running, its 1-second watchdog auto-starts sites with AutoStart=true (unless the port is listed in manual_stopped.txt) and stops orphaned ports removed from manager_sites.json.");
            sb.AppendLine();
            sb.AppendLine("## 3. Standalone Classic ASP.NET Host CLI (Host.exe)");
            sb.AppendLine();
            sb.AppendLine("For ad-hoc single-site ASP.NET Web Forms hosting without modifying manager_sites.json:");
            sb.AppendLine("  HearthPortableWebServer.Host.exe --port 8080 --root \"D:\\path\\to\\wwwroot\"");
            sb.AppendLine("  HearthPortableWebServer.Host.exe --stop --port 8080");

            Console.Write(sb.ToString());
        }
    }
}
