using nvidiaProfileInspector.Common.CustomSettings;
using nvidiaProfileInspector.Common.Meta;
using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace nvidiaProfileInspector.Common
{
    public class DrsSettingsMetaService
    {
        private readonly DriverSettingMetaService _driverMeta = new DriverSettingMetaService();
        private readonly ConstantSettingMetaService _constantMeta = new ConstantSettingMetaService();
        private readonly HiddenSettingValues _hiddenValues;
        private readonly Dictionary<string, string> _customGroupNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // The same services in the order they are asked for names, types and dropdown values.
        private ISettingMetaService[] _servicesByName;
        private ISettingMetaService[] _servicesByType;
        private ISettingMetaService[] _servicesByValue;

        private readonly Dictionary<uint, SettingMeta> _settingMetaCache = new Dictionary<uint, SettingMeta>();

        public DrsSettingsMetaService(CustomSettingNames customSettings, CustomSettingNames referenceSettings = null)
        {
            CustomMeta = new CustomSettingMetaService(customSettings);
            if (referenceSettings != null)
                ReferenceMeta = new CustomSettingMetaService(referenceSettings, SettingMetaSource.ReferenceSettings);

            _hiddenValues = new HiddenSettingValues(CustomMeta.Settings);

            foreach (var setting in CustomMeta.Settings.Values)
            {
                var title = SettingGroupName.GetTitle(setting.GroupName);
                if (title.Length > 0 && !_customGroupNames.ContainsKey(title))
                    _customGroupNames.Add(title, setting.GroupName);
            }

            ResetMetaCache();
        }

        public CustomSettingMetaService CustomMeta { get; }

        /// <summary>Null when there is no Reference.xml.</summary>
        public CustomSettingMetaService ReferenceMeta { get; }

        /// <summary>Supplies the values found by the last profile scan. Read by <see cref="ResetMetaCache"/>.</summary>
        public Func<IEnumerable<CachedSettings>> ScannedSettingsSource { get; set; }

        // Source visibility filters driven by the UI. _enabledSettingSources decides which
        // sources contribute setting rows; _enabledValueSources decides which sources
        // contribute predefined values to each setting's dropdown. Defaults to everything
        // until the view model applies the persisted user selection via SetSourceFilters.
        private HashSet<SettingMetaSource> _enabledSettingSources = new HashSet<SettingMetaSource>
        {
            SettingMetaSource.CustomSettings,
            SettingMetaSource.DriverSettings,
            SettingMetaSource.ConstantSettings,
            SettingMetaSource.ReferenceSettings,
        };

        private HashSet<SettingMetaSource> _enabledValueSources = new HashSet<SettingMetaSource>
        {
            SettingMetaSource.CustomSettings,
            SettingMetaSource.DriverSettings,
            SettingMetaSource.ConstantSettings,
            SettingMetaSource.ReferenceSettings,
            SettingMetaSource.ScannedSettings,
        };

        // Whether same-value entries from different sources are merged into a single dropdown
        // entry (highest-priority name wins). When off, every source keeps its own entry.
        private bool _mergeDistinctValues = true;

        // Whether the predefined scan (app list) values take part in the merge. When on, they
        // merge away into the matching common value; when off, they stay as their own distinct
        // app-list rows. Only relevant while _mergeDistinctValues is on.
        private bool _addPredefinedAppListToCommon = true;

        private bool _appendAppListToCommonNames = false;

        private bool _addRawValueToCommon = false;

        // Whether a setting's name and description may still be pulled from sources that are
        // not currently enabled as setting sources.
        private bool _allowMetaFromInactiveSources = true;

        public void SetSourceFilters(
            IEnumerable<SettingMetaSource> settingSources,
            IEnumerable<SettingMetaSource> valueSources,
            bool mergeDistinctValues,
            bool addPredefinedAppListToCommon,
            bool appendAppListToCommonNames,
            bool addRawValueToCommon,
            bool allowMetaFromInactiveSources)
        {
            _enabledSettingSources = new HashSet<SettingMetaSource>(settingSources);
            _enabledValueSources = new HashSet<SettingMetaSource>(valueSources);
            _mergeDistinctValues = mergeDistinctValues;
            _addPredefinedAppListToCommon = addPredefinedAppListToCommon;
            _appendAppListToCommonNames = appendAppListToCommonNames;
            _addRawValueToCommon = addRawValueToCommon;
            _allowMetaFromInactiveSources = allowMetaFromInactiveSources;

            // Value lists are cached per setting, so they must be rebuilt under the new filter.
            _settingMetaCache.Clear();
        }

        public void ResetMetaCache()
        {
            _settingMetaCache.Clear();

            var scannedMeta = new ScannedSettingMetaService(ScannedSettingsSource?.Invoke() ?? Enumerable.Empty<CachedSettings>());

            _servicesByName = GetServices(CustomMeta, _driverMeta, _constantMeta, ReferenceMeta, scannedMeta);

            // Driver first, then scanned observations, then the XML fallback types: the type can change
            // between driver generations, so files must never override what the current driver reports.
            _servicesByType = GetServices(_driverMeta, scannedMeta, CustomMeta, ReferenceMeta, _constantMeta);

            _servicesByValue = GetServices(CustomMeta, ReferenceMeta, _constantMeta, scannedMeta, _driverMeta);
        }

        private static ISettingMetaService[] GetServices(params ISettingMetaService[] services)
        {
            return services.Where(x => x != null).ToArray();
        }

        public List<uint> GetSettingIds()
        {
            return _servicesByName
                .Where(x => _enabledSettingSources.Contains(x.Source))
                .SelectMany(x => x.GetSettingIds())
                .Distinct()
                .ToList();
        }

        /// <summary>The returned instance is cached and shared: never change it.</summary>
        public SettingMeta GetSettingMeta(uint settingId)
        {
            if (!_settingMetaCache.TryGetValue(settingId, out var settingMeta))
            {
                settingMeta = CreateSettingMeta(settingId);
                _settingMetaCache.Add(settingId, settingMeta);
            }
            return settingMeta;
        }

        private SettingMeta CreateSettingMeta(uint settingId)
        {
            var settingType = GetValue(_servicesByType, x => x.GetSettingValueType(settingId)) ?? NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE;
            var settingName = GetSettingName(settingId);

            var result = new SettingMeta()
            {
                SettingType = settingType,
                SettingName = string.IsNullOrEmpty(settingName) ? DrsUtil.GetDwordString(settingId) : settingName,
                GroupName = GetGroupName(settingId, settingName),
                AlternateNames = GetReference(x => x.GetAlternateNames(settingId)),
                IsApiExposed = _driverMeta.IsExposed(settingId),
                IsSettingHidden = CustomMeta.IsSettingHidden(settingId) || ReferenceMeta?.IsSettingHidden(settingId) == true,
                Description = GetDescription(settingId),
            };

            switch (settingType)
            {
                case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                    result.DefaultDwordValue = GetValue(_servicesByName, x => x.GetDwordDefaultValue(settingId)) ?? 0;
                    result.DwordValues = AggregateValues(
                        CollectValues(x => x.GetDwordValues(settingId)).Where(x => !IsBoundary(x.ValueName)), x => x.Value, DrsUtil.GetDwordString);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                    result.DefaultQwordValue = GetValue(_servicesByName, x => x.GetQwordDefaultValue(settingId)) ?? 0;
                    result.QwordValues = AggregateValues(
                        CollectValues(x => x.GetQwordValues(settingId)).Where(x => !IsBoundary(x.ValueName)), x => x.Value, DrsUtil.GetQwordString);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                    result.DefaultStringValue = GetReference(x => x.GetStringDefaultValue(settingId));
                    result.StringValues = AggregateValues(CollectValues(x => x.GetStringValues(settingId)), x => x.Value, x => x);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                    result.DefaultBinaryValue = GetReference(x => x.GetBinaryDefaultValue(settingId));
                    result.BinaryValues = AggregateValues(
                        CollectValues(x => x.GetBinaryValues(settingId)),
                        x => x.Value == null ? string.Empty : BitConverter.ToString(x.Value),
                        x => x == null ? null : "0x" + BitConverter.ToString(x).Replace("-", string.Empty));
                    break;
            }

            return result;
        }

        private static T? GetValue<T>(ISettingMetaService[] services, Func<ISettingMetaService, T?> getter) where T : struct
        {
            foreach (var service in services)
            {
                var value = getter(service);
                if (value != null)
                    return value;
            }
            return null;
        }

        private T GetReference<T>(Func<ISettingMetaService, T> getter) where T : class
        {
            foreach (var service in _servicesByName)
            {
                var value = getter(service);
                if (value != null)
                    return value;
            }
            return null;
        }

        private bool MayDescribe(SettingMetaSource source)
        {
            return _allowMetaFromInactiveSources || _enabledSettingSources.Contains(source);
        }

        private string GetSettingName(uint settingId)
        {
            string placeholder = null;

            // The files hold the readable names; the driver and its constants only fill the gaps.
            foreach (var service in _servicesByName.OrderBy(x => x == CustomMeta || x == ReferenceMeta ? 0 : 1))
            {
                if (!MayDescribe(service.Source))
                    continue;

                var settingName = service.GetSettingName(settingId);
                if (string.IsNullOrEmpty(settingName))
                    continue;

                if (!settingName.StartsWith("0x", StringComparison.Ordinal) && !settingName.StartsWith("Unknown - 0x", StringComparison.Ordinal))
                    return settingName;

                placeholder = placeholder ?? settingName;
            }

            return placeholder;
        }

        public string GetDescription(uint settingId)
        {
            var description = MayDescribe(SettingMetaSource.CustomSettings) ? CustomMeta.GetDescription(settingId) : null;
            if (string.IsNullOrEmpty(description) && MayDescribe(SettingMetaSource.ReferenceSettings))
                description = ReferenceMeta?.GetDescription(settingId);
            return description ?? "";
        }

        private string GetGroupName(uint settingId, string settingName)
        {
            var groupName = GetReference(x => x.GetGroupName(settingId)) ?? GetFallbackGroupName(settingId, settingName);

            // Other sources number their groups differently. Same title means same group.
            return _customGroupNames.TryGetValue(SettingGroupName.GetTitle(groupName), out var customGroupName) ? customGroupName : groupName;
        }

        private static string GetFallbackGroupName(uint settingId, string settingName)
        {
            const string stereo = "0.8.1 - Legacy | 3D Vision";
            const string openGl = "0.9.8 - Advanced | OpenGL";
            const string unknown = "1.0 - Unknown";

            if ((settingId & 0x70000000) == 0x70000000)
                return stereo;

            if ((settingId & 0x20000000) == 0x20000000)
                return openGl;

            if (settingName == null)
                return unknown;

            var normalizedName = settingName.ToUpperInvariant();

            if (normalizedName.Contains("STEREO"))
                return stereo;

            if (normalizedName.Contains("OGL") || normalizedName.Contains("OPENGL"))
                return openGl;

            return unknown;
        }

        // Enum members that describe the value range instead of a value.
        internal static bool IsBoundary(string name)
        {
            if (name == null || name.Equals("PREFERRED_PSTATE_PREFER_MIN") || name.Equals("PREFERRED_PSTATE_PREFER_MAX"))
                return false;

            return name.EndsWith("_NUM", StringComparison.Ordinal)
                || name.EndsWith("_MASK", StringComparison.Ordinal)
                || name.EndsWith("_MIN", StringComparison.Ordinal)
                || name.EndsWith("_MAX", StringComparison.Ordinal);
        }

        private IEnumerable<SettingValue<T>> CollectValues<T>(Func<ISettingMetaService, List<SettingValue<T>>> getter)
        {
            return _servicesByValue
                .Where(x => _enabledValueSources.Contains(x.Source))
                .SelectMany(x => getter(x) ?? Enumerable.Empty<SettingValue<T>>());
        }

        // The values arrive in the order of _servicesByValue, so the first entry of a group is the one
        // whose name wins. Source entries are shared, so a changed name always needs a new entry.
        private List<SettingValue<T>> AggregateValues<T, TKey>(IEnumerable<SettingValue<T>> values, Func<SettingValue<T>, TKey> valueKey, Func<T, string> formatRaw)
        {
            var collected = values.ToList();
            IEnumerable<SettingValue<T>> merged;

            if (_mergeDistinctValues && _addPredefinedAppListToCommon)
            {
                merged = collected.GroupBy(valueKey).Select(FoldAppList);
            }
            else if (_mergeDistinctValues)
            {
                merged = collected.Where(x => !IsScanned(x)).GroupBy(valueKey).Select(x => x.First())
                    .Concat(collected.Where(IsScanned).Select(AppendAppList));
            }
            else
            {
                merged = collected.GroupBy(x => new { Key = valueKey(x), x.ValueName })
                    .Select(group => group.OrderBy(x => x.ValueSource).First())
                    .Select(AppendAppList);
            }

            var result = merged
                .OrderBy(x => x.ValueSource)
                .ThenBy(x => x.ValuePos)
                .ThenBy(x => x.ValueName)
                .ToList();

            MakeNamesUnique(result, formatRaw);

            if (_addRawValueToCommon)
            {
                for (var i = 0; i < result.Count; i++)
                    result[i] = AddRawValue(result[i], formatRaw(result[i].Value));
            }

            return result;
        }

        private static bool IsScanned<T>(SettingValue<T> value)
        {
            return value.ValueSource == SettingMetaSource.ScannedSettings;
        }

        private SettingValue<T> FoldAppList<T>(IEnumerable<SettingValue<T>> sameValues)
        {
            var scanned = sameValues.FirstOrDefault(IsScanned);
            var winner = sameValues.FirstOrDefault(x => !IsScanned(x)) ?? scanned;
            return _appendAppListToCommonNames ? AppendAppList(winner, scanned?.AppList) : winner;
        }

        private static SettingValue<T> AppendAppList<T>(SettingValue<T> value)
        {
            return AppendAppList(value, value.AppList);
        }

        private static SettingValue<T> AppendAppList<T>(SettingValue<T> value, string appList)
        {
            return string.IsNullOrEmpty(appList) ? value : Rename(value, value.ValueName + " (" + appList + ")");
        }

        // A selected name is translated back to its value, so two values must never share a name.
        private static void MakeNamesUnique<T>(List<SettingValue<T>> values, Func<T, string> formatRaw)
        {
            var valuesByName = new Dictionary<string, T>(StringComparer.Ordinal);
            for (var i = 0; i < values.Count; i++)
            {
                var name = values[i].ValueName;
                if (name == null)
                    continue;

                if (!valuesByName.TryGetValue(name, out var other))
                {
                    valuesByName.Add(name, values[i].Value);
                    continue;
                }

                var raw = formatRaw(values[i].Value);
                if (raw != formatRaw(other))
                    values[i] = Rename(values[i], name + " (" + raw + ")");
            }
        }

        private static SettingValue<T> AddRawValue<T>(SettingValue<T> value, string raw)
        {
            if (string.IsNullOrEmpty(raw) || value.ValueName?.StartsWith(raw, StringComparison.OrdinalIgnoreCase) == true)
                return value;

            return Rename(value, raw + " " + value.ValueName);
        }

        private static SettingValue<T> Rename<T>(SettingValue<T> value, string valueName)
        {
            return new SettingValue<T>(value.ValueSource)
            {
                Value = value.Value,
                ValuePos = value.ValuePos,
                ValueName = valueName,
            };
        }

        /// <summary>
        /// True when CustomSettingNames.xml hides a value. The value the row currently uses is never reported hidden.
        /// </summary>
        public bool IsValueHidden(uint settingId, ulong? numericValue, string rawValue, string currentRawValue)
        {
            return _hiddenValues.IsHidden(settingId, numericValue, rawValue, currentRawValue);
        }
    }
}
