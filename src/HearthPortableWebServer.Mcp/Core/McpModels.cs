using System.Collections.Generic;

namespace HearthPortableWebServer.Mcp.Core
{
    public static class McpSchemaBuilder
    {
        public static Dictionary<string, object> BuildToolDefinition(ITool tool)
        {
            Dictionary<string, object> properties = new Dictionary<string, object>();
            List<string> required = new List<string>();

            foreach (ToolParam p in tool.Params.Parameters)
            {
                Dictionary<string, object> prop = new Dictionary<string, object>
                {
                    { "type", p.Type },
                    { "description", p.Description }
                };

                if (p.EnumValues != null && p.EnumValues.Length > 0)
                {
                    prop["enum"] = p.EnumValues;
                }

                if (p.DefaultValue != null)
                {
                    prop["default"] = p.DefaultValue;
                }

                properties[p.Name] = prop;
                if (p.Required)
                {
                    required.Add(p.Name);
                }
            }

            Dictionary<string, object> inputSchema = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", properties }
            };

            if (required.Count > 0)
            {
                inputSchema["required"] = required;
            }

            return new Dictionary<string, object>
            {
                { "name", tool.Name },
                { "description", tool.Description },
                { "inputSchema", inputSchema }
            };
        }
    }
}
