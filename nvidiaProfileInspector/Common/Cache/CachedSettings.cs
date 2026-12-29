using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace nvidiaProfileInspector.Common
{
    public class CachedSettings
    {
        public CachedSettings(uint settingId, NVDRS_SETTING_TYPE settingType)
        {
            SettingId = settingId;
            SettingType = settingType;
        }

        public uint SettingId { get; }

        public NVDRS_SETTING_TYPE SettingType { get; }

        public List<CachedSettingValue> SettingValues { get; } = new List<CachedSettingValue>();

        public uint ProfileCount { get; private set; }

        // The values of 3D Vision settings are never shown, so only their profiles are counted.
        private bool IsStereoSetting => (SettingId & 0x70000000) == 0x70000000;

        public void AddPredefinedValue(NVDRS_SETTING setting, string profileName)
        {
            if (IsStereoSetting)
            {
                ProfileCount++;
                return;
            }

            var value = setting.predefinedValue;
            switch (setting.settingType)
            {
                case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                    var dword = value.dwordValue;
                    AddProfile(x => x.Value == dword, () => new CachedSettingValue { Value = dword }, profileName);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                    var qword = value.qwordValue;
                    AddProfile(x => x.QwordValue == qword, () => new CachedSettingValue { QwordValue = qword }, profileName);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                    var text = value.stringValue;
                    AddProfile(x => x.ValueStr == text, () => new CachedSettingValue { ValueStr = text }, profileName);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                    var binary = value.binaryValue;
                    AddProfile(x => x.ValueBin.SequenceEqual(binary), () => new CachedSettingValue { ValueBin = binary }, profileName);
                    break;
            }
        }

        private void AddProfile(Predicate<CachedSettingValue> isSameValue, Func<CachedSettingValue> create, string profileName)
        {
            var value = SettingValues.Find(isSameValue);
            if (value == null)
                SettingValues.Add(value = create());
            value.AddProfile(profileName);
            ProfileCount++;
        }
    }
}
