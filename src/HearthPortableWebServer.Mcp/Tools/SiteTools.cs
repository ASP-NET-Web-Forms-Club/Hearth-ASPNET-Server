using System;
using System.Collections.Generic;
using System.IO;
using HearthPortableWebServer.Manager.Models;
using HearthPortableWebServer.Manager.Services;
using HearthPortableWebServer.Mcp.Core;

namespace HearthPortableWebServer.Mcp.Tools
{
    internal static class SiteToolHelper
    {
        public static readonly string[] EngineChoices =
            { "PHP", "ASP.NET", "Python", "Node.js", ".NET Core", "Other" };

        public static string NormalizeEngine(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "PHP";
            string v = raw.Trim();
            if (string.Equals(v, "php", StringComparison.OrdinalIgnoreCase)) return "PHP";
            if (string.Equals(v, "aspnet", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "asp.net", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "webforms", StringComparison.OrdinalIgnoreCase))
            {
                return "ASP.NET";
            }
            if (string.Equals(v, "python", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v, "py", StringComparison.OrdinalIgnoreCase))
            {
                return "Python";
            }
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

        public static Dictionary<int, ManagerIpc.SiteStatusDto> QueryServiceMap(out bool serviceConnected)
        {
            ManagerIpc.IpcResponse resp = ManagerIpcClient.TryGetStatus();
            serviceConnected = resp != null && resp.Ok;
            if (!serviceConnected || resp.Sites == null) return null;

            Dictionary<int, ManagerIpc.SiteStatusDto> map = new Dictionary<int, ManagerIpc.SiteStatusDto>();
            foreach (ManagerIpc.SiteStatusDto dto in resp.Sites)
            {
                map[dto.Port] = dto;
            }
            return map;
        }

        public static string ResolveSiteStatus(SiteEntry site, Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap)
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

        public static Dictionary<string, object> BuildSiteDto(SiteEntry site, Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap)
        {
            string resolvedRoot = ManagerConfig.ResolveRootAbsolute(site.Root);
            return new Dictionary<string, object>
            {
                { "id", site.Id },
                { "name", site.Name },
                { "engine", string.IsNullOrEmpty(site.Engine) ? "ASP.NET" : site.Engine },
                { "port", site.Port },
                { "url", "http://localhost:" + site.Port + "/" },
                { "status", ResolveSiteStatus(site, ipcMap) },
                { "manually_stopped", ManagerConfig.IsManuallyStopped(site.Port) },
                { "auto_start", site.AutoStart },
                { "auto_restart", site.AutoRestart },
                { "root", site.Root },
                { "resolved_root", resolvedRoot },
                { "root_exists", Directory.Exists(resolvedRoot) },
                { "script", site.Script ?? string.Empty },
                { "executable", site.Executable ?? string.Empty }
            };
        }

        public static SiteEntry FindSite(ManagerConfig config, ToolArgs args)
        {
            string id = args.GetString("id");
            if (!string.IsNullOrWhiteSpace(id))
            {
                foreach (SiteEntry s in config.Sites)
                {
                    if (string.Equals(s.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                        return s;
                }
                throw new ArgumentException("No website found with id '" + id + "'.");
            }

            int? port = args.GetInt("port");
            if (port.HasValue)
            {
                foreach (SiteEntry s in config.Sites)
                {
                    if (s.Port == port.Value)
                        return s;
                }
                throw new ArgumentException("No website configured on port " + port.Value + ".");
            }

            string name = args.GetString("name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                SiteEntry found = null;
                foreach (SiteEntry s in config.Sites)
                {
                    if (string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        if (found != null)
                        {
                            throw new ArgumentException("Multiple websites share the name '" + name + "'. Specify 'port' or 'id' to disambiguate.");
                        }
                        found = s;
                    }
                }
                if (found != null) return found;
                throw new ArgumentException("No website found with name '" + name + "'.");
            }

            throw new ArgumentException("Provide 'name', 'port', or 'id' to identify the target website.");
        }

        public static int FindNextFreePort(ManagerConfig config, int startPort)
        {
            int candidate = startPort > 0 ? startPort : 8090;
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
            return startPort;
        }
    }

    public sealed class ListSitesTool : ITool
    {
        public string Name { get { return "webserver_list_sites"; } }
        public string Description
        {
            get
            {
                return "List all local websites configured in Hearth Portable Web Server (name, engine, port, localhost URL, live Running/Stopped status, root folder, auto_start, auto_restart) along with the HearthManagerService status.";
            }
        }
        public ToolParamList Params { get { return new ToolParamList(); } }

        public ToolResult Execute(ToolArgs args)
        {
            ManagerConfig config = ManagerConfig.Load();
            bool serviceConnected;
            Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap = SiteToolHelper.QueryServiceMap(out serviceConnected);

            List<Dictionary<string, object>> sites = new List<Dictionary<string, object>>();
            foreach (SiteEntry s in config.Sites)
            {
                sites.Add(SiteToolHelper.BuildSiteDto(s, ipcMap));
            }

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "hearth_directory", ManagerConfig.GetAppDirectory() },
                { "config_file", ManagerConfig.ConfigPath() },
                { "service_name", ServiceControllerHelper.ServiceName },
                { "service_installed", ServiceControllerHelper.IsServiceInstalled() },
                { "service_status", serviceConnected ? "Running (IPC Connected)" : ServiceControllerHelper.GetServiceStatusText() },
                { "total_sites", sites.Count },
                { "sites", sites }
            };

            return ToolResult.SuccessJson(result);
        }
    }

    public sealed class AddSiteTool : ITool
    {
        public string Name { get { return "webserver_add_site"; } }
        public string Description
        {
            get
            {
                return "Create and optionally start a new local website profile in Hearth Portable Web Server. If 'root' is omitted, defaults to 'C:\\www\\<name>' and creates the folder automatically. If 'port' is omitted, automatically assigns the next unused port (starting at 8090 for PHP/other or 8080 for ASP.NET). Rejects duplicate site names or ports unless overwrite=true.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .String("name", "Project/website profile name (e.g. 'sunrise-bakery'). Convention: match your mcp-ftp profile name.", required: true)
                    .StringEnum("engine", "Runtime engine for the website (default: 'PHP').", SiteToolHelper.EngineChoices, required: false, defaultValue: "PHP")
                    .String("root", "Local web root directory path. If omitted, defaults to 'C:\\www\\<name>' and creates it on disk.", required: false)
                    .Int("port", "TCP port number. Omit to auto-assign the next unused port.", required: false)
                    .Bool("auto_start", "Automatically start and keep running via HearthManagerService on boot (default: true).", required: false, defaultValue: true)
                    .Bool("auto_restart", "Automatically restart non-ASP.NET sites when source files change (default: true).", required: false, defaultValue: true)
                    .String("script", "Optional entry script/router (defaults: Python='app.py', Node.js='server.js', PHP/ASP.NET='').", required: false)
                    .String("executable", "Optional custom runtime executable path. Leave empty to use Hearth's bundled runtimes or system PATH.", required: false)
                    .Bool("start_now", "Immediately start the website after saving (default: true).", required: false, defaultValue: true);
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            string name = (args.GetString("name") ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("'name' is required.");
            }

            ManagerConfig config = ManagerConfig.Load();
            foreach (SiteEntry s in config.Sites)
            {
                if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return ToolResult.Error("NAME_CONFLICT",
                        "A website named '" + s.Name + "' already exists on port " + s.Port + " (" + ManagerConfig.ResolveRootAbsolute(s.Root) + "). Choose a different name or use webserver_edit_site.");
                }
            }

            string engine = SiteToolHelper.NormalizeEngine(args.GetString("engine", "PHP"));
            string rootInput = args.GetString("root");
            if (string.IsNullOrWhiteSpace(rootInput))
            {
                rootInput = Path.Combine(@"C:\www", name);
            }

            string formattedRoot = ManagerConfig.FormatRootPath(rootInput);
            string resolvedRoot = ManagerConfig.ResolveRootAbsolute(formattedRoot);
            Directory.CreateDirectory(resolvedRoot);

            int? requestedPort = args.GetInt("port");
            int port;
            if (requestedPort.HasValue)
            {
                port = requestedPort.Value;
                if (port < 1 || port > 65535)
                {
                    throw new ArgumentException("'port' must be between 1 and 65535.");
                }
                foreach (SiteEntry existing in config.Sites)
                {
                    if (existing.Port == port)
                    {
                        return ToolResult.Error("PORT_CONFLICT",
                            "Port " + port + " is already assigned to website '" + existing.Name + "'.");
                    }
                }
            }
            else
            {
                int startPort = string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase) ? 8080 : 8090;
                port = SiteToolHelper.FindNextFreePort(config, startPort);
            }

            string script = args.GetString("script", string.Empty) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(script))
            {
                if (string.Equals(engine, "Python", StringComparison.OrdinalIgnoreCase)) script = "app.py";
                else if (string.Equals(engine, "Node.js", StringComparison.OrdinalIgnoreCase)) script = "server.js";
                else script = string.Empty;
            }

            string exe = args.GetString("executable", string.Empty) ?? string.Empty;
            bool autoStart = args.GetBool("auto_start") ?? true;
            bool defaultAutoRestart = !string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase);
            bool autoRestart = args.GetBool("auto_restart") ?? defaultAutoRestart;
            if (string.Equals(engine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                script = string.Empty;
                exe = string.Empty;
                autoRestart = false;
            }

            SiteEntry newSite = new SiteEntry(name, port, formattedRoot, autoStart, engine, script, exe, autoRestart);
            config.Sites.Add(newSite);
            config.Save();
            ManagerConfig.SetManuallyStopped(port, false);
            ManagerIpcClient.TryReload();

            bool startNow = args.GetBool("start_now") ?? true;
            bool started = false;
            string startError = null;
            if (startNow)
            {
                if (!ManagerIpcClient.TryStartSite(port, out started, out startError))
                {
                    started = ProcessSupervisor.StartSite(newSite, out startError);
                }
            }

            bool serviceConnected;
            Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap = SiteToolHelper.QueryServiceMap(out serviceConnected);
            Dictionary<string, object> result = SiteToolHelper.BuildSiteDto(newSite, ipcMap);
            result["action"] = "added";
            result["started"] = started;
            if (!string.IsNullOrEmpty(startError))
            {
                result["start_warning"] = startError;
            }
            result["suggested_ftp_profile"] = name;

            return ToolResult.SuccessJson(result);
        }
    }

    public sealed class EditSiteTool : ITool
    {
        public string Name { get { return "webserver_edit_site"; } }
        public string Description
        {
            get
            {
                return "Update an existing website's settings (name, port, engine, root folder, script, executable, auto_start, auto_restart) in Hearth Portable Web Server. Safely stops the old process and restarts on the updated configuration if running.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .String("name", "Current website name to edit (provide 'name', 'port', or 'id').", required: false)
                    .Int("port", "Current website port to edit (provide 'name', 'port', or 'id').", required: false)
                    .String("id", "Website GUID to edit (provide 'name', 'port', or 'id').", required: false)
                    .String("new_name", "New website display/profile name (omit to keep current).", required: false)
                    .Int("new_port", "New TCP port number (omit to keep current).", required: false)
                    .StringEnum("engine", "New runtime engine (omit to keep current).", SiteToolHelper.EngineChoices, required: false)
                    .String("root", "New local web root folder path (omit to keep current).", required: false)
                    .Bool("auto_start", "New auto_start setting (omit to keep current).", required: false)
                    .Bool("auto_restart", "New auto_restart live-reload setting (omit to keep current).", required: false)
                    .String("script", "New entry script/router (omit to keep current).", required: false)
                    .String("executable", "New custom runtime executable path (omit to keep current).", required: false);
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            ManagerConfig config = ManagerConfig.Load();
            SiteEntry site = SiteToolHelper.FindSite(config, args);

            string newName = args.Has("new_name") ? (args.GetString("new_name") ?? string.Empty).Trim() : site.Name;
            if (string.IsNullOrEmpty(newName))
            {
                throw new ArgumentException("'new_name' cannot be empty.");
            }

            int newPort = args.GetInt("new_port") ?? site.Port;
            if (newPort < 1 || newPort > 65535)
            {
                throw new ArgumentException("'new_port' must be between 1 and 65535.");
            }

            foreach (SiteEntry other in config.Sites)
            {
                if (other != site && other.Port == newPort)
                {
                    return ToolResult.Error("PORT_CONFLICT", "Port " + newPort + " is already assigned to website '" + other.Name + "'.");
                }
                if (other != site && string.Equals(other.Name, newName, StringComparison.OrdinalIgnoreCase))
                {
                    return ToolResult.Error("NAME_CONFLICT", "Another website is already named '" + other.Name + "'.");
                }
            }

            string newEngine = args.Has("engine")
                ? SiteToolHelper.NormalizeEngine(args.GetString("engine"))
                : (string.IsNullOrEmpty(site.Engine) ? "ASP.NET" : site.Engine);

            string newRoot = site.Root;
            if (args.Has("root"))
            {
                newRoot = ManagerConfig.FormatRootPath(args.GetString("root"));
                Directory.CreateDirectory(ManagerConfig.ResolveRootAbsolute(newRoot));
            }

            string newScript = args.Has("script") ? (args.GetString("script") ?? string.Empty) : (site.Script ?? string.Empty);
            string newExe = args.Has("executable") ? (args.GetString("executable") ?? string.Empty) : (site.Executable ?? string.Empty);
            bool newAutoStart = args.GetBool("auto_start") ?? site.AutoStart;
            bool newAutoRestart = args.GetBool("auto_restart") ?? site.AutoRestart;

            if (string.Equals(newEngine, "ASP.NET", StringComparison.OrdinalIgnoreCase))
            {
                newScript = string.Empty;
                newExe = string.Empty;
                newAutoRestart = false;
            }

            bool serviceConnected;
            Dictionary<int, ManagerIpc.SiteStatusDto> beforeMap = SiteToolHelper.QueryServiceMap(out serviceConnected);
            bool wasRunning = string.Equals(SiteToolHelper.ResolveSiteStatus(site, beforeMap), "Running", StringComparison.OrdinalIgnoreCase);

            int oldPort = site.Port;
            bool processChanged =
                oldPort != newPort ||
                !string.Equals(site.Engine ?? "", newEngine, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(site.Root ?? "", newRoot, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(site.Script ?? "", newScript, StringComparison.Ordinal) ||
                !string.Equals(site.Executable ?? "", newExe, StringComparison.OrdinalIgnoreCase);

            if (processChanged)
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

            if (processChanged && (wasRunning || newAutoStart))
            {
                ManagerConfig.SetManuallyStopped(newPort, false);
                bool started;
                string startErr;
                if (!ManagerIpcClient.TryStartSite(newPort, out started, out startErr))
                {
                    ProcessSupervisor.StartSite(site, out startErr);
                }
            }

            Dictionary<int, ManagerIpc.SiteStatusDto> afterMap = SiteToolHelper.QueryServiceMap(out serviceConnected);
            Dictionary<string, object> result = SiteToolHelper.BuildSiteDto(site, afterMap);
            result["action"] = "updated";
            return ToolResult.SuccessJson(result);
        }
    }

    public sealed class DeleteSiteTool : ITool
    {
        public string Name { get { return "webserver_delete_site"; } }
        public string Description
        {
            get
            {
                return "Stop and remove a website profile from Hearth Portable Web Server (manager_sites.json). Files on disk in the website's root folder are NEVER deleted.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .String("name", "Website name to remove (provide 'name', 'port', or 'id').", required: false)
                    .Int("port", "Website port to remove (provide 'name', 'port', or 'id').", required: false)
                    .String("id", "Website GUID to remove (provide 'name', 'port', or 'id').", required: false);
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            ManagerConfig config = ManagerConfig.Load();
            SiteEntry site = SiteToolHelper.FindSite(config, args);

            int deletedPort = site.Port;
            string deletedName = site.Name;
            string preservedRoot = ManagerConfig.ResolveRootAbsolute(site.Root);

            config.Sites.Remove(site);
            config.Save();

            if (!ManagerIpcClient.TryStopSiteForReconfig(deletedPort))
            {
                ProcessSupervisor.StopSite(deletedPort);
            }
            ManagerConfig.SetManuallyStopped(deletedPort, false);
            ManagerIpcClient.TryReload();

            return ToolResult.SuccessJson(new Dictionary<string, object>
            {
                { "action", "deleted" },
                { "name", deletedName },
                { "port", deletedPort },
                { "preserved_root_folder", preservedRoot },
                { "files_deleted", false }
            });
        }
    }

    public sealed class StartSiteTool : ITool
    {
        public string Name { get { return "webserver_start_site"; } }
        public string Description
        {
            get
            {
                return "Start a single website in Hearth Portable Web Server by 'name', 'port', or 'id' (or set all=true to start all configured websites). Clears any temporary manual-stop override.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .String("name", "Website name to start.", required: false)
                    .Int("port", "Website port to start.", required: false)
                    .String("id", "Website GUID to start.", required: false)
                    .Bool("all", "If true, start all configured websites.", required: false, defaultValue: false);
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            if (args.GetBool("all") == true)
            {
                List<string> errors;
                if (!ManagerIpcClient.TryStartAll(out errors))
                {
                    ManagerConfig.ClearManualStops();
                    ManagerConfig cfgAll = ManagerConfig.Load();
                    errors = new List<string>();
                    ProcessSupervisor.StartAll(cfgAll.Sites, false, errors);
                }

                return ToolResult.SuccessJson(new Dictionary<string, object>
                {
                    { "action", "started_all" },
                    { "errors", errors ?? new List<string>() }
                });
            }

            ManagerConfig config = ManagerConfig.Load();
            SiteEntry site = SiteToolHelper.FindSite(config, args);

            ManagerConfig.SetManuallyStopped(site.Port, false);
            bool ok;
            string startErr;
            if (!ManagerIpcClient.TryStartSite(site.Port, out ok, out startErr))
            {
                ok = ProcessSupervisor.StartSite(site, out startErr);
            }

            if (!ok)
            {
                return ToolResult.Error("START_FAILED",
                    "Failed to start '" + site.Name + "' on port " + site.Port + ": " + (startErr ?? "Unknown error"));
            }

            bool serviceConnected;
            Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap = SiteToolHelper.QueryServiceMap(out serviceConnected);
            Dictionary<string, object> dto = SiteToolHelper.BuildSiteDto(site, ipcMap);
            dto["action"] = "started";
            return ToolResult.SuccessJson(dto);
        }
    }

    public sealed class StopSiteTool : ITool
    {
        public string Name { get { return "webserver_stop_site"; } }
        public string Description
        {
            get
            {
                return "Stop a running website in Hearth Portable Web Server by 'name', 'port', or 'id' (or set all=true to stop all websites). Records the port in manual_stopped.txt so HearthManagerService honors the stop until manually started again or next machine boot.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .String("name", "Website name to stop.", required: false)
                    .Int("port", "Website port to stop.", required: false)
                    .String("id", "Website GUID to stop.", required: false)
                    .Bool("all", "If true, stop all configured websites.", required: false, defaultValue: false);
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            if (args.GetBool("all") == true)
            {
                ManagerConfig cfgAll = ManagerConfig.Load();
                foreach (SiteEntry s in cfgAll.Sites)
                {
                    ManagerConfig.SetManuallyStopped(s.Port, true);
                }
                if (!ManagerIpcClient.TryStopAll())
                {
                    ProcessSupervisor.StopAll(cfgAll.Sites);
                }

                return ToolResult.SuccessJson(new Dictionary<string, object>
                {
                    { "action", "stopped_all" }
                });
            }

            ManagerConfig config = ManagerConfig.Load();
            SiteEntry site = SiteToolHelper.FindSite(config, args);

            ManagerConfig.SetManuallyStopped(site.Port, true);
            bool ok;
            string stopErr;
            if (!ManagerIpcClient.TryStopSite(site.Port, out ok, out stopErr))
            {
                ok = ProcessSupervisor.StopSite(site.Port);
            }

            bool serviceConnected;
            Dictionary<int, ManagerIpc.SiteStatusDto> ipcMap = SiteToolHelper.QueryServiceMap(out serviceConnected);
            Dictionary<string, object> dto = SiteToolHelper.BuildSiteDto(site, ipcMap);
            dto["action"] = "stopped";
            return ToolResult.SuccessJson(dto);
        }
    }
}
