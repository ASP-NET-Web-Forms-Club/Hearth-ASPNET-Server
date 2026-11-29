using System;
using System.Collections.Generic;
using System.Globalization;

namespace HearthPortableWebServer.Mcp.Core
{
    public interface ITool
    {
        string Name { get; }
        string Description { get; }
        ToolParamList Params { get; }
        ToolResult Execute(ToolArgs args);
    }

    public sealed class ToolArgs
    {
        private readonly Dictionary<string, object> _raw;

        public ToolArgs(Dictionary<string, object> raw)
        {
            _raw = raw != null
                ? new Dictionary<string, object>(raw, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        public bool Has(string key)
        {
            object val;
            return _raw.TryGetValue(key, out val) && val != null;
        }

        public string GetString(string key, string defaultValue = null)
        {
            object val;
            if (!_raw.TryGetValue(key, out val) || val == null) return defaultValue;
            return Convert.ToString(val, CultureInfo.InvariantCulture);
        }

        public int? GetInt(string key)
        {
            object val;
            if (!_raw.TryGetValue(key, out val) || val == null) return null;
            if (val is int) return (int)val;
            if (val is long) return (int)(long)val;
            int parsed;
            if (int.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            throw new ArgumentException("Invalid integer value for parameter '" + key + "'.");
        }

        public bool? GetBool(string key)
        {
            object val;
            if (!_raw.TryGetValue(key, out val) || val == null) return null;
            if (val is bool) return (bool)val;
            string s = Convert.ToString(val, CultureInfo.InvariantCulture).Trim().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes") return true;
            if (s == "false" || s == "0" || s == "no") return false;
            throw new ArgumentException("Invalid boolean value for parameter '" + key + "'.");
        }
    }

    public sealed class ToolParamList
    {
        private readonly List<ToolParam> _params = new List<ToolParam>();
        public List<ToolParam> Parameters { get { return _params; } }

        public ToolParamList String(string name, string description, bool required = false, string defaultValue = null)
        {
            _params.Add(new ToolParam
            {
                Name = name,
                Type = "string",
                Description = description,
                Required = required,
                DefaultValue = defaultValue
            });
            return this;
        }

        public ToolParamList StringEnum(string name, string description, string[] enumValues, bool required = false, string defaultValue = null)
        {
            _params.Add(new ToolParam
            {
                Name = name,
                Type = "string",
                Description = description,
                Required = required,
                DefaultValue = defaultValue,
                EnumValues = enumValues
            });
            return this;
        }

        public ToolParamList Bool(string name, string description, bool required = false, bool? defaultValue = null)
        {
            _params.Add(new ToolParam
            {
                Name = name,
                Type = "boolean",
                Description = description,
                Required = required,
                DefaultValue = defaultValue.HasValue ? (object)defaultValue.Value : null
            });
            return this;
        }

        public ToolParamList Int(string name, string description, bool required = false, int? defaultValue = null)
        {
            _params.Add(new ToolParam
            {
                Name = name,
                Type = "integer",
                Description = description,
                Required = required,
                DefaultValue = defaultValue.HasValue ? (object)defaultValue.Value : null
            });
            return this;
        }
    }

    public sealed class ToolParam
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        public bool Required { get; set; }
        public object DefaultValue { get; set; }
        public string[] EnumValues { get; set; }
    }
}
