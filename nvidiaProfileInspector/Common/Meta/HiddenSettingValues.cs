using nvidiaProfileInspector.Common.CustomSettings;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace nvidiaProfileInspector.Common.Meta
{
    public class HiddenSettingValues
    {
        private readonly Dictionary<uint, List<HiddenValue>> _values = new Dictionary<uint, List<HiddenValue>>();

        private sealed class HiddenValue
        {
            public ulong? Numeric;
            public string Raw;

            public bool Matches(ulong? numeric, string raw)
            {
                return (Numeric.HasValue && Numeric == numeric) || (Raw.Length > 0 && Raw == raw);
            }
        }

        public HiddenSettingValues(IEnumerable<KeyValuePair<uint, CustomSetting>> settings)
        {
            foreach (var setting in settings)
            {
                var hidden = setting.Value.SettingValues?.FindAll(x => x.ValueHidden);
                if (hidden?.Count > 0)
                    _values[setting.Key] = hidden.ConvertAll(x => new HiddenValue { Numeric = ParseNumeric(x.HexValue), Raw = NormalizeRaw(x.HexValue) });
            }
        }

        /// <summary>The value a profile currently uses is never reported as hidden.</summary>
        public bool IsHidden(uint settingId, ulong? numericValue, string rawValue, string currentRawValue)
        {
            if (!_values.TryGetValue(settingId, out var hiddenValues))
                return false;

            var raw = NormalizeRaw(rawValue);
            var currentNumeric = ParseNumeric(currentRawValue);
            var currentRaw = NormalizeRaw(currentRawValue);

            return hiddenValues.Exists(x => x.Matches(numericValue, raw) && !x.Matches(currentNumeric, currentRaw));
        }

        private static string NormalizeRaw(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            var normalized = text.Trim().ToUpperInvariant();
            if (normalized.StartsWith("0X", StringComparison.Ordinal))
                normalized = "0X" + normalized.Substring(2).TrimStart('0');
            return normalized == "0X" ? "0X0" : normalized;
        }

        private static ulong? ParseNumeric(string text)
        {
            var hex = text?.Trim() ?? "";
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex.Substring(2);

            return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed) ? parsed : (ulong?)null;
        }
    }
}
