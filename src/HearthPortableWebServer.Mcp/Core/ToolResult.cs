using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace HearthPortableWebServer.Mcp.Core
{
    public sealed class ToolResult
    {
        public bool IsError { get; private set; }
        public List<Dictionary<string, object>> ContentList { get; private set; }

        private ToolResult() { }

        public static ToolResult Success(string text)
        {
            return new ToolResult
            {
                IsError = false,
                ContentList = new List<Dictionary<string, object>>
                {
                    new Dictionary<string, object>
                    {
                        { "type", "text" },
                        { "text", text ?? string.Empty }
                    }
                }
            };
        }

        public static ToolResult SuccessJson(object payload)
        {
            return Success(JsonHelper.SerializeIndented(payload));
        }

        public static ToolResult Error(string code, string message)
        {
            string formatted = "Error [" + code + "]: " + message;
            return new ToolResult
            {
                IsError = true,
                ContentList = new List<Dictionary<string, object>>
                {
                    new Dictionary<string, object>
                    {
                        { "type", "text" },
                        { "text", formatted }
                    }
                }
            };
        }
    }

    public static class JsonHelper
    {
        public static string SerializeCompact(object obj)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return serializer.Serialize(obj);
        }

        public static string SerializeIndented(object obj)
        {
            string raw = SerializeCompact(obj);
            if (string.IsNullOrEmpty(raw)) return "{}";

            StringBuilder sb = new StringBuilder(raw.Length + 128);
            int indent = 0;
            bool quoted = false;

            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == '"')
                {
                    int backslashes = 0;
                    int j = i - 1;
                    while (j >= 0 && raw[j] == '\\')
                    {
                        backslashes++;
                        j--;
                    }
                    if (backslashes % 2 == 0)
                    {
                        quoted = !quoted;
                    }
                    sb.Append(ch);
                }
                else if (!quoted)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        if (i + 1 < raw.Length && (raw[i + 1] == '}' || raw[i + 1] == ']'))
                        {
                            continue;
                        }
                        sb.Append('\n');
                        indent++;
                        sb.Append(' ', indent * 2);
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        if (i > 0 && (raw[i - 1] == '{' || raw[i - 1] == '['))
                        {
                            sb.Append(ch);
                            continue;
                        }
                        sb.Append('\n');
                        indent--;
                        sb.Append(' ', indent < 0 ? 0 : indent * 2);
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.Append('\n');
                        sb.Append(' ', indent * 2);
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
