using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace HearthPortableWebServer.Mcp.Core
{
    public static class ToolDiscovery
    {
        public static Dictionary<string, ITool> DiscoverTools()
        {
            Dictionary<string, ITool> tools = new Dictionary<string, ITool>(StringComparer.Ordinal);
            Assembly assembly = Assembly.GetExecutingAssembly();

            IEnumerable<Type> toolTypes = assembly.GetTypes()
                .Where(t => typeof(ITool).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

            foreach (Type type in toolTypes)
            {
                try
                {
                    ITool tool = (ITool)Activator.CreateInstance(type);
                    if (tool != null && !string.IsNullOrEmpty(tool.Name))
                    {
                        tools[tool.Name] = tool;
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Failed to instantiate tool " + type.Name + ": " + ex.Message);
                }
            }

            return tools;
        }

        public static List<Dictionary<string, object>> GenerateToolDefinitions(Dictionary<string, ITool> tools)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            foreach (ITool tool in tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                list.Add(McpSchemaBuilder.BuildToolDefinition(tool));
            }
            return list;
        }
    }
}
