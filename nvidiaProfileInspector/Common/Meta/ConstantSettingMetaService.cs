using nvidiaProfileInspector.Native.NvApi.DriverSettings;
using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace nvidiaProfileInspector.Common.Meta
{
    public class ConstantSettingMetaService : ISettingMetaService
    {
        private const string ValuesTypePrefix = "EValues_";
        private const string SettingNameSuffix = "_ID";

        private static readonly string[] ignoreSettingNames = { "TOTAL_DWORD_SETTING_NUM", "TOTAL_WSTRING_SETTING_NUM",
                                                                "TOTAL_SETTING_NUM", "INVALID_SETTING_ID" };

        private static readonly HashSet<string> shortWords = new HashSet<string> { "OFF", "ON", "ALL", "LOW", "MIN", "MAX", "USE", "NO", "NOT",
                                                                                   "BY", "FOR", "TO", "OR", "AND", "IF", "IN", "OF", "ONE", "TWO" };

        private readonly HashSet<uint> settingIds = new HashSet<uint>();
        private readonly Dictionary<uint, Type> valueTypes = new Dictionary<uint, Type>();

        public ConstantSettingMetaService()
        {
            var settingType = typeof(ESetting);
            foreach (var settingName in Enum.GetNames(settingType))
            {
                if (ignoreSettingNames.Contains(settingName))
                    continue;

                var settingId = (uint)(ESetting)Enum.Parse(settingType, settingName);
                settingIds.Add(settingId);

                var valueTypeName = ValuesTypePrefix + settingName.Substring(0, settingName.Length - SettingNameSuffix.Length);
                var valueType = settingType.Assembly.GetType(settingType.Namespace + "." + valueTypeName);
                if (valueType != null)
                    valueTypes[settingId] = valueType;
            }
        }

        public NVDRS_SETTING_TYPE? GetSettingValueType(uint settingId)
        {
            return null;
        }

        public string GetSettingName(uint settingId)
        {
            if (settingIds.Contains(settingId))
                return ((ESetting)settingId).ToString();

            return null;
        }

        public uint? GetDwordDefaultValue(uint settingId)
        {
            if (!valueTypes.TryGetValue(settingId, out var valueType))
                return null;

            var defaultName = Enum.GetNames(valueType).FirstOrDefault(x => x.EndsWith("_DEFAULT", StringComparison.Ordinal));
            return defaultName == null ? (uint?)null : ParseEnumValue(valueType, defaultName);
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
            return null;
        }

        // Length of the part up to and including the last underscore that all names start with.
        private static int GetCommonPrefixLength(string[] names)
        {
            if (names.Length < 2)
                return 0;

            var length = names.Min(x => x.Length);
            for (var i = 0; i < length; i++)
            {
                if (names.Any(x => x[i] != names[0][i]))
                    length = i;
            }

            return length == 0 ? 0 : names[0].LastIndexOf('_', length - 1) + 1;
        }

        // "FORCE_ON_FPS" -> "Force On FPS". Words with digits and short unknown words are kept as abbreviations.
        private static string ToReadableName(string name)
        {
            var words = name.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", words.Select(word =>
                word.Any(char.IsDigit) || word.Length <= 3 && !shortWords.Contains(word)
                    ? word
                    : word.Substring(0, 1).ToUpperInvariant() + word.Substring(1).ToLowerInvariant()));
        }

        private static uint ParseEnumValue(Type enumType, string enumText)
        {
            return unchecked((uint)Convert.ToInt64(Enum.Parse(enumType, enumText)));
        }

        public List<SettingValue<uint>> GetDwordValues(uint settingId)
        {
            if (!valueTypes.TryGetValue(settingId, out var valueType))
                return null;

            var names = Enum.GetNames(valueType);
            var prefixLength = GetCommonPrefixLength(names);
            var values = new List<SettingValue<uint>>();
            foreach (var name in names)
            {
                if (name.EndsWith("_DEFAULT", StringComparison.Ordinal) || name.EndsWith("_NUM_VALUES", StringComparison.Ordinal) || DrsSettingsMetaService.IsBoundary(name))
                    continue;

                var value = ParseEnumValue(valueType, name);
                values.Add(new SettingValue<uint>(Source)
                {
                    Value = value,
                    ValueName = ToReadableName(name.Substring(prefixLength))
                });
            }
            return values;
        }

        public List<SettingValue<ulong>> GetQwordValues(uint settingId)
        {
            return null;
        }

        public IReadOnlyCollection<uint> GetSettingIds()
        {
            return settingIds;
        }

        public string GetGroupName(uint settingId)
        {
            return null;
        }

        public string GetAlternateNames(uint settingId)
        {
            return null;
        }

        public byte[] GetBinaryDefaultValue(uint settingId)
        {
            return null;
        }

        public List<SettingValue<byte[]>> GetBinaryValues(uint settingId)
        {
            return null;
        }

        public SettingMetaSource Source
        {
            get { return SettingMetaSource.ConstantSettings; }
        }
    }
}
