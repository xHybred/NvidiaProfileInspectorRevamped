using System;
using System.Collections.Generic;
using System.IO;

namespace nvidiaProfileInspector.Common.Helper
{
    public static class DlssHelper
    {
        private static Dictionary<string, Version> _ngxVersions = FetchVersions();

        // Fetches latest versions installed in C:\ProgramData\NVIDIA\NGX\models\ folder
        private static Dictionary<string, Version> FetchVersions()
        {
            Dictionary<string, Version> versions = new Dictionary<string, Version>();

            try
            {
                string ngxDataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"NVIDIA\NGX\models\");
                string ngxConfigPath = Path.Combine(ngxDataPath, "nvngx_config.txt");
                if (!File.Exists(ngxConfigPath))
                    return versions;

                var ini = new IniParser();
                ini.Load(ngxConfigPath);

                foreach (string section in ini.GetSections())
                {
                    string versionStr = ini.GetValue(section, "app_E658700");
                    if (string.IsNullOrEmpty(versionStr))
                        continue;

                    Version ver = new Version(versionStr.Trim());

                    versions[section] = ver;
                }
            }
            catch
            {
                versions.Clear();
            }

            return versions;
        }

        public static string GetSnippetLatestVersion(string snippet)
        {
            if (!_ngxVersions.ContainsKey(snippet))
                return "unknown";
            return "v" + _ngxVersions[snippet].ToString();
        }

        public static string ReplaceDlssVersions(string str)
        {
            if (string.IsNullOrEmpty(str) || str.IndexOf("${", StringComparison.Ordinal) < 0)
                return str;

            return str
                .Replace("${DlssVersion}", GetSnippetLatestVersion("dlss"))
                .Replace("${DlssgVersion}", GetSnippetLatestVersion("dlssg"))
                .Replace("${DlssdVersion}", GetSnippetLatestVersion("dlssd"))
                .Replace("${DlssnrVersion}", GetSnippetLatestVersion("dlssnr"));
        }
    }
}
