using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

namespace HearthPortableWebServer.Mcp.Core
{
    /// <summary>
    /// MCP server handling JSON-RPC 2.0 over stdin/stdout (one JSON message per line).
    /// </summary>
    public sealed class McpServer
    {
        public const string ServerName = "mcp-webserver";

        private static readonly string[] SupportedProtocolVersions =
            { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

        private readonly Dictionary<string, ITool> _tools;
        private readonly object _writeLock = new object();
        private bool _initialized;

        public McpServer()
        {
            _tools = ToolDiscovery.DiscoverTools();
        }

        public void Run()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

            while (true)
            {
                string line;
                try
                {
                    line = Console.In.ReadLine();
                }
                catch
                {
                    break;
                }

                if (line == null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    Dictionary<string, object> req = serializer.Deserialize<Dictionary<string, object>>(line);
                    HandleRequest(req);
                }
                catch (ArgumentException ex)
                {
                    SendError(null, JsonRpcErrorCodes.ParseError, "Parse error", ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    SendError(null, JsonRpcErrorCodes.ParseError, "Parse error", ex.Message);
                }
                catch (Exception ex)
                {
                    SendError(null, JsonRpcErrorCodes.InternalError, "Internal error", ex.Message);
                }
            }
        }

        private void HandleRequest(Dictionary<string, object> req)
        {
            if (req == null || !req.ContainsKey("method") || req["method"] == null)
            {
                object badId = (req != null && req.ContainsKey("id")) ? req["id"] : null;
                SendError(badId, JsonRpcErrorCodes.InvalidRequest, "Invalid request", null);
                return;
            }

            string method = Convert.ToString(req["method"]);
            bool hasId = req.ContainsKey("id") && req["id"] != null;
            object id = hasId ? req["id"] : null;
            Dictionary<string, object> @params = null;
            if (req.ContainsKey("params") && req["params"] is Dictionary<string, object>)
            {
                @params = (Dictionary<string, object>)req["params"];
            }

            try
            {
                switch (method)
                {
                    case "initialize":
                        HandleInitialize(id, @params);
                        break;
                    case "tools/list":
                        HandleToolsList(id);
                        break;
                    case "tools/call":
                        HandleToolCall(id, @params);
                        break;
                    case "ping":
                        if (hasId) SendResponse(id, new Dictionary<string, object>());
                        break;
                    default:
                        if (hasId)
                        {
                            SendError(id, JsonRpcErrorCodes.MethodNotFound, "Method not found: " + method, null);
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                if (hasId)
                {
                    SendError(id, JsonRpcErrorCodes.InternalError, "Internal error", ex.Message);
                }
            }
        }

        private void HandleInitialize(object id, Dictionary<string, object> @params)
        {
            _initialized = true;
            string requested = (@params != null && @params.ContainsKey("protocolVersion") && @params["protocolVersion"] != null)
                ? Convert.ToString(@params["protocolVersion"])
                : null;
            string protocolVersion = SupportedProtocolVersions.Contains(requested)
                ? requested
                : SupportedProtocolVersions[0];

            Version v = Assembly.GetExecutingAssembly().GetName().Version;

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "protocolVersion", protocolVersion },
                { "capabilities", new Dictionary<string, object> { { "tools", new Dictionary<string, object>() } } },
                { "serverInfo", new Dictionary<string, object>
                    {
                        { "name", ServerName },
                        { "version", v.Major + "." + v.Minor + "." + v.Build }
                    }
                },
                { "instructions",
                    "MCP WebServer for Hearth Portable Web Server. Manages multi-project local websites (PHP, ASP.NET Web Forms, Python, Node.js, .NET Core, Other), unique localhost ports, background Windows Service supervision (HearthManagerService), and bundled runtime PATH setup. " +
                    "Convention when orchestrating web projects: use one short project nickname (<name>) mapped to local folder C:\\www\\<name>, Hearth website name <name>, and matching mcp-ftp profile <name>, and test live http://localhost:<port>/ pages with mcp-browser."
                }
            };

            SendResponse(id, result);
        }

        private void HandleToolsList(object id)
        {
            if (!_initialized)
            {
                SendError(id, JsonRpcErrorCodes.InvalidRequest, "Server not initialized", null);
                return;
            }

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "tools", ToolDiscovery.GenerateToolDefinitions(_tools) }
            };
            SendResponse(id, result);
        }

        private void HandleToolCall(object id, Dictionary<string, object> @params)
        {
            if (!_initialized)
            {
                SendError(id, JsonRpcErrorCodes.InvalidRequest, "Server not initialized", null);
                return;
            }

            string toolName = (@params != null && @params.ContainsKey("name") && @params["name"] != null)
                ? Convert.ToString(@params["name"])
                : null;

            ITool tool;
            if (string.IsNullOrEmpty(toolName) || !_tools.TryGetValue(toolName, out tool))
            {
                SendError(id, JsonRpcErrorCodes.InvalidParams, "Unknown tool: " + toolName, null);
                return;
            }

            Dictionary<string, object> rawArgs = null;
            if (@params != null && @params.ContainsKey("arguments") && @params["arguments"] is Dictionary<string, object>)
            {
                rawArgs = (Dictionary<string, object>)@params["arguments"];
            }

            ToolResult toolResult;
            try
            {
                toolResult = tool.Execute(new ToolArgs(rawArgs));
            }
            catch (ArgumentException ex)
            {
                toolResult = ToolResult.Error("INVALID_PARAMS", ex.Message);
            }
            catch (Exception ex)
            {
                toolResult = ToolResult.Error("INTERNAL_ERROR", ex.Message);
            }

            Dictionary<string, object> callResult = new Dictionary<string, object>
            {
                { "content", toolResult.ContentList }
            };
            if (toolResult.IsError)
            {
                callResult["isError"] = true;
            }

            SendResponse(id, callResult);
        }

        private void SendResponse(object id, object result)
        {
            Dictionary<string, object> resp = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "result", result }
            };
            WriteLine(JsonHelper.SerializeCompact(resp));
        }

        private void SendError(object id, int code, string message, object data)
        {
            Dictionary<string, object> errObj = new Dictionary<string, object>
            {
                { "code", code },
                { "message", message }
            };
            if (data != null)
            {
                errObj["data"] = data;
            }

            Dictionary<string, object> resp = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", errObj }
            };
            WriteLine(JsonHelper.SerializeCompact(resp));
        }

        private void WriteLine(string json)
        {
            lock (_writeLock)
            {
                Console.Out.Write(json);
                Console.Out.Write('\n');
                Console.Out.Flush();
            }
        }
    }
}
