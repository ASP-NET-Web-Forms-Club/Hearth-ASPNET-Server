using System;
using System.IO;
using System.Text;
using HearthPortableWebServer.Manager.Services;
using HearthPortableWebServer.Mcp.Core;

namespace HearthPortableWebServer.Mcp
{
    /// <summary>
    /// mcp-webserver: Console MCP server (JSON-RPC 2.0 over stdin/stdout) bundled side-by-side
    /// with Hearth Portable Web Server to manage local websites, ports, Windows Service, and runtimes.
    /// Also supports direct synchronous CLI invocation when arguments are passed (e.g., --help, --list).
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            UTF8Encoding utf8NoBom = new UTF8Encoding(false);
            try
            {
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8NoBom) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8NoBom) { AutoFlush = true });
                Console.SetIn(new StreamReader(Console.OpenStandardInput(), utf8NoBom));
            }
            catch
            {
                // Ignore when handles are non-redirectable
            }

            // Optional direct CLI mode (synchronous console execution for --help, --list, --add, etc.)
            if (args != null && args.Length > 0)
            {
                return ManagerCli.Execute(args);
            }

            // Default: MCP JSON-RPC 2.0 stdio server
            McpServer server = new McpServer();
            server.Run();
            return 0;
        }
    }
}
