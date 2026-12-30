using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace nvidiaProfileInspector.Common.Helper
{
    public class IniParser
    {
        public Dictionary<string, Dictionary<string, string>> Data { get; } = new();

        public void Load(string filePath)
        {
            using var reader = new StreamReader(filePath);
            string line;
            string currentSection = null;

            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim();

                if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#"))
                    continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    currentSection = line.Substring(1, line.Length - 2).Trim();
                    if (!Data.ContainsKey(currentSection))
                        Data[currentSection] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                else if (currentSection != null && line.Contains('='))
                {
                    int idx = line.IndexOf('=');
                    var key = line.Substring(0, idx).Trim();
                    var value = line.Substring(idx + 1).Trim();
                    Data[currentSection][key] = value;
                }
            }
        }

        public string GetValue(string section, string key)
        {
            if (Data.TryGetValue(section, out var sectionDict) &&
                sectionDict.TryGetValue(key, out var value))
            {
                return value;
            }

            return null;
        }

        public List<string> GetSections()
        {
            return Data.Keys.ToList();
        }
    }
}
