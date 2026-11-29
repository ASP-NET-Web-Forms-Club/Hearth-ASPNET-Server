using System;
using System.Collections.Generic;
using HearthPortableWebServer.Manager.Services;
using HearthPortableWebServer.Mcp.Core;

namespace HearthPortableWebServer.Mcp.Tools
{
    public sealed class ServiceManageTool : ITool
    {
        private static readonly string[] Actions =
            { "status", "install", "start", "stop", "uninstall" };

        public string Name { get { return "webserver_service_manage"; } }
        public string Description
        {
            get
            {
                return "Check, install, start, stop, or uninstall the background Windows Service (HearthManagerService) that auto-starts and supervises Hearth websites on Windows boot. " +
                    "IMPORTANT AI WORKFLOW FOR 'install', 'start', 'stop', OR 'uninstall': First call action='status' and check 'is_elevated'. " +
                    "If is_elevated=true (Antigravity is already running as Administrator), proceed directly without prompting the user. " +
                    "If is_elevated=false, Windows User Account Control (UAC) will pop up a permission dialog ('Do you want to allow this app to make changes to your device? [Yes] [No]') which beginners may not recognize or may click 'No' on. " +
                    "Therefore, when is_elevated=false, ALWAYS explain to the user in advance that a Windows permission popup will appear on screen (or blink on the taskbar) and instruct them to click 'Yes', BEFORE invoking install/start/stop/uninstall.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .StringEnum("action", "Service action to perform: 'status' (also reports is_elevated), 'install', 'start', 'stop', or 'uninstall'.", Actions, required: true, defaultValue: "status");
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            string action = (args.GetString("action", "status") ?? "status").Trim().ToLowerInvariant();
            bool isElevated = ServiceControllerHelper.IsProcessElevated();
            string error = null;

            switch (action)
            {
                case "status":
                    break;

                case "install":
                    if (!ServiceControllerHelper.InstallService(out error))
                    {
                        return ToolResult.Error("SERVICE_INSTALL_FAILED",
                            (error ?? "Failed to install Windows Service.") +
                            (isElevated ? "" : " Hint: The Windows UAC permission dialog may have been declined or missed on the taskbar - ask the user to click 'Yes' when the Windows permission prompt appears."));
                    }
                    ServiceControllerHelper.StartService();
                    break;

                case "start":
                    if (!ServiceControllerHelper.IsServiceInstalled())
                    {
                        return ToolResult.Error("SERVICE_NOT_INSTALLED", "Hearth Windows Service is not installed for this folder. Run action='install' first.");
                    }
                    if (!ServiceControllerHelper.StartService())
                    {
                        return ToolResult.Error("SERVICE_START_FAILED",
                            "Failed to start Hearth Windows Service." +
                            (isElevated ? "" : " Hint: Ask the user to click 'Yes' on the Windows UAC permission popup."));
                    }
                    break;

                case "stop":
                    if (!ServiceControllerHelper.IsServiceInstalled())
                    {
                        return ToolResult.Error("SERVICE_NOT_INSTALLED", "Hearth Windows Service is not installed for this folder.");
                    }
                    if (!ServiceControllerHelper.StopService())
                    {
                        return ToolResult.Error("SERVICE_STOP_FAILED",
                            "Failed to stop Hearth Windows Service." +
                            (isElevated ? "" : " Hint: Ask the user to click 'Yes' on the Windows UAC permission popup."));
                    }
                    break;

                case "uninstall":
                    if (!ServiceControllerHelper.UninstallService(out error))
                    {
                        return ToolResult.Error("SERVICE_UNINSTALL_FAILED",
                            (error ?? "Failed to uninstall Windows Service.") +
                            (isElevated ? "" : " Hint: Ask the user to click 'Yes' on the Windows UAC permission popup."));
                    }
                    break;

                default:
                    throw new ArgumentException("Unsupported action '" + action + "'. Valid values: status, install, start, stop, uninstall.");
            }

            ManagerIpc.IpcResponse ipcResp = ManagerIpcClient.TryGetStatus();
            bool ipcConnected = ipcResp != null && ipcResp.Ok;

            return ToolResult.SuccessJson(new Dictionary<string, object>
            {
                { "action", action },
                { "hearth_directory", ManagerConfig.GetAppDirectory() },
                { "is_elevated", isElevated },
                { "uac_prompt_required_for_changes", !isElevated },
                { "service_name", ServiceControllerHelper.ServiceName },
                { "installed", ServiceControllerHelper.IsServiceInstalled() },
                { "status", ipcConnected ? "Running (IPC Connected)" : ServiceControllerHelper.GetServiceStatusText() }
            });
        }
    }

    public sealed class RuntimePathTool : ITool
    {
        private static readonly string[] Actions =
            { "status", "ensure_user_path", "clean_orphans" };

        public string Name { get { return "webserver_runtime_path"; } }
        public string Description
        {
            get
            {
                return "Inspect or configure Hearth's bundled runtimes (Python, pip, Node.js/npm) in the Windows User PATH. 'ensure_user_path' adds only runtimes that do not already have a working installation on PATH.";
            }
        }

        public ToolParamList Params
        {
            get
            {
                return new ToolParamList()
                    .StringEnum("action", "Action: 'status' (inspect bundled & system runtimes), 'ensure_user_path' (add missing runtimes to User PATH without admin rights), or 'clean_orphans' (remove stale moved Hearth paths).", Actions, required: false, defaultValue: "status");
            }
        }

        public ToolResult Execute(ToolArgs args)
        {
            string action = (args.GetString("action", "status") ?? "status").Trim().ToLowerInvariant();
            List<RuntimeItem> items = PathEnvironmentHelper.DetectBundledRuntimes();
            List<string> added = new List<string>();

            if (action == "ensure_user_path")
            {
                List<string> toAdd = new List<string>();
                foreach (RuntimeItem item in items)
                {
                    if (!item.ExistsInHearthBundle) continue;
                    if (item.IsHearthInstalledInAnyPath) continue;

                    // Skip WindowsApps stub false-positives, only respect real external installations
                    bool realExternal = item.HasExternalInstallation &&
                        !string.IsNullOrEmpty(item.ExternalDetectedPath) &&
                        item.ExternalDetectedPath.IndexOf(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0;

                    if (!realExternal)
                    {
                        toAdd.Add(item.BundledDirectoryPath);
                    }
                }

                if (toAdd.Count > 0)
                {
                    string err;
                    if (!PathEnvironmentHelper.AddPaths(toAdd, EnvironmentVariableTarget.User, out err))
                    {
                        return ToolResult.Error("PATH_UPDATE_FAILED", err ?? "Failed to update User PATH.");
                    }
                    added.AddRange(toAdd);
                    items = PathEnvironmentHelper.DetectBundledRuntimes();
                }
            }
            else if (action == "clean_orphans")
            {
                List<OrphanPathEntry> orphans = PathEnvironmentHelper.DetectOrphanHearthPaths();
                string err;
                if (orphans.Count > 0 && !PathEnvironmentHelper.CleanOrphanPaths(orphans, out err))
                {
                    return ToolResult.Error("CLEAN_ORPHANS_FAILED", err ?? "Failed to clean orphan PATH entries.");
                }
                items = PathEnvironmentHelper.DetectBundledRuntimes();
            }
            else if (action != "status")
            {
                throw new ArgumentException("Unsupported action '" + action + "'.");
            }

            List<Dictionary<string, object>> runtimeDtos = new List<Dictionary<string, object>>();
            foreach (RuntimeItem r in items)
            {
                runtimeDtos.Add(new Dictionary<string, object>
                {
                    { "key", r.Key },
                    { "name", r.Name },
                    { "bundled_exists", r.ExistsInHearthBundle },
                    { "bundled_directory", r.BundledDirectoryPath },
                    { "in_user_path", r.IsHearthInUserPath },
                    { "in_system_path", r.IsHearthInSystemPath },
                    { "external_installation", r.ExternalDetectedPath ?? string.Empty }
                });
            }

            return ToolResult.SuccessJson(new Dictionary<string, object>
            {
                { "action", action },
                { "added_to_user_path", added },
                { "runtimes", runtimeDtos }
            });
        }
    }
}
