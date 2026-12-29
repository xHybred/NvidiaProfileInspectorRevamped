using nvidiaProfileInspector.Native.NVAPI2;
using System.Collections.Generic;
using System.Linq;

namespace nvidiaProfileInspector.Common.Meta
{
    public class ScannedSettingMetaService : ISettingMetaService
    {
        private readonly Dictionary<uint, CachedSettings> _settings;

        public ScannedSettingMetaService(IEnumerable<CachedSettings> cachedSettings)
        {
            _settings = cachedSettings.ToDictionary(x => x.SettingId);
        }

        private CachedSettings FindSetting(uint settingId)
        {
            return _settings.TryGetValue(settingId, out var setting) ? setting : null;
        }

        public SettingMetaSource Source
        {
            get { return SettingMetaSource.ScannedSettings; }
        }

        public NVDRS_SETTING_TYPE? GetSettingValueType(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return cached.SettingType;

            return null;
        }

        public string GetSettingName(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return string.Format("0x{0:X8} ({1} Profiles)", settingId, cached.ProfileCount);

            return null;
        }

        public string GetGroupName(uint settingId)
        {
            return null;
        }

        public string GetAlternateNames(uint settingId)
        {
            return null;
        }

        public uint? GetDwordDefaultValue(uint settingId)
        {
            return null;
        }

        public ulong? GetQwordDefaultValue(uint settingId)
        {
            return null;
        }

        public string GetStringDefaultValue(uint settingId)
        {
            return null;
        }

        public List<SettingValue<string>> GetStringValues(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return cached.SettingValues.Select(s => new SettingValue<string>(Source)
                {
                    Value = s.ValueStr,
                    ValueName = s.ValueStr.Trim(),
                    AppList = s.ProfileNames.ToString(),

                }).ToList();

            return null;
        }

        public List<SettingValue<uint>> GetDwordValues(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return cached.SettingValues.Select(s => new SettingValue<uint>(Source)
                {
                    Value = s.Value,
                    ValueName = DrsUtil.GetDwordString(s.Value),
                    AppList = s.ProfileNames.ToString(),

                }).ToList();

            return null;
        }

        public List<SettingValue<ulong>> GetQwordValues(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return cached.SettingValues.Select(s => new SettingValue<ulong>(Source)
                {
                    Value = s.QwordValue,
                    ValueName = DrsUtil.GetQwordString(s.QwordValue),
                    AppList = s.ProfileNames.ToString(),

                }).ToList();

            return null;
        }

        public IReadOnlyCollection<uint> GetSettingIds()
        {
            return _settings.Keys;
        }

        public byte[] GetBinaryDefaultValue(uint settingId)
        {
            return null;
        }

        public List<SettingValue<byte[]>> GetBinaryValues(uint settingId)
        {
            var cached = FindSetting(settingId);
            if (cached != null)
                return cached.SettingValues.Select(s => new SettingValue<byte[]>(Source)
                {
                    Value = s.ValueBin,
                    ValueName = DrsUtil.GetBinaryString(s.ValueBin),
                    AppList = s.ProfileNames.ToString(),

                }).ToList();

            return null;
        }
    }
}
