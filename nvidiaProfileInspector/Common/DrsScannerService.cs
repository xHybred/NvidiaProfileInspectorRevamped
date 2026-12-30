using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace nvidiaProfileInspector.Common
{
    public class DrsScannerService : DrsSettingsServiceBase
    {
        public DrsScannerService(DrsSettingsMetaService metaService, DrsDecrypterService decrpterService)
            : base(metaService, decrpterService)
        { }

        public List<CachedSettings> CachedSettings = new List<CachedSettings>();
        public List<string> ModifiedProfiles = new List<string>();
        public HashSet<string> UserProfiles = new HashSet<string>();

        public async Task ScanProfileSettingsAsync(IProgress<int> progress, CancellationToken token = default(CancellationToken))
        {
            var modifiedProfiles = new List<string>();
            var userProfiles = new List<string>();
            var cachedSettings = new Dictionary<uint, CachedSettings>();
            var modifiedBefore = ModifiedProfiles.ToList();
            var userBefore = UserProfiles.ToList();

            await Task.Run(() => DrsSession((hSession) =>
            {
                var profileHandles = EnumProfileHandles(hSession);
                var lastPercent = -1;

                for (int i = 0; i < profileHandles.Count && !token.IsCancellationRequested; i++)
                {
                    var percent = i * 100 / profileHandles.Count;
                    if (percent != lastPercent)
                        progress?.Report(lastPercent = percent);

                    var profile = GetProfileInfo(hSession, profileHandles[i]);
                    var settings = GetProfileSettings(hSession, profileHandles[i], profile);

                    if (profile.isPredefined == 0)
                        userProfiles.Add(profile.profileName);

                    if (profile.isPredefined == 0 || settings.Any(x => x.isCurrentPredefined != 1))
                        modifiedProfiles.Add(profile.profileName);

                    foreach (var setting in settings)
                    {
                        if (setting.isPredefinedValid != 1)
                            continue;

                        if (!cachedSettings.TryGetValue(setting.settingId, out var cachedSetting))
                            cachedSettings[setting.settingId] = cachedSetting = new CachedSettings(setting.settingId, setting.settingType);

                        cachedSetting.AddPredefinedValue(setting, profile.profileName);
                    }
                }
            }));

            CachedSettings = cachedSettings.Values.ToList();
            ModifiedProfiles = KeepChangesDuringScan(modifiedProfiles, modifiedBefore, ModifiedProfiles).OrderBy(x => x).ToList();
            UserProfiles = new HashSet<string>(KeepChangesDuringScan(userProfiles, userBefore, UserProfiles));
        }

        // Profiles can be edited while the scan runs, after it has already read them.
        private static IEnumerable<string> KeepChangesDuringScan(IEnumerable<string> scanned, List<string> before, IEnumerable<string> now)
        {
            var current = now.ToList();
            return scanned.Except(before.Except(current)).Union(current.Except(before));
        }

        public string FindProfilesUsingApplication(string applicationName)
        {
            return string.Join(";", ReadProfileApplications()
                .Where(x => string.Equals(x.Value, applicationName, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Key));
        }

        /// <summary>Keys are lower-cased file names. An exe without a profile gets an empty list.</summary>
        public Dictionary<string, List<string>> FindProfilesUsingApplications(IEnumerable<string> applicationNames)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in applicationNames.Where(x => !string.IsNullOrWhiteSpace(x)))
                result[name.ToLowerInvariant()] = new List<string>();

            if (result.Count == 0)
                return result;

            foreach (var application in ReadProfileApplications())
            {
                var fileName = application.Value.Substring(application.Value.LastIndexOfAny(new[] { '/', '\\' }) + 1);
                if ((result.TryGetValue(application.Value, out var profiles) || result.TryGetValue(fileName, out profiles))
                    && !profiles.Contains(application.Key))
                    profiles.Add(application.Key);
            }

            foreach (var profiles in result.Values)
                profiles.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        // Pairs of profile name and exe name.
        private List<KeyValuePair<string, string>> ReadProfileApplications()
        {
            var result = new List<KeyValuePair<string, string>>();
            var profileName = "";
            foreach (var line in DrsSession(ReadSettingsText).Split('\n'))
            {
                profileName = GetProfileNameFromSettingsText(line) ?? profileName;

                if (line.StartsWith("    Executable \"", StringComparison.Ordinal))
                    result.Add(new KeyValuePair<string, string>(profileName, GetQuotedText(line)));
            }
            return result;
        }
    }
}
