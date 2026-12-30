using nvidiaProfileInspector.Common.Helper;
using nvidiaProfileInspector.Common.Meta;
using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using System.Linq;
using nvw = nvidiaProfileInspector.Native.NVAPI2.NvapiDrsWrapper;

namespace nvidiaProfileInspector.Common
{
    public class DrsSettingsService : DrsSettingsServiceBase
    {
        public const string GlobalProfileName = "GLOBAL DRIVER PROFILE";

        public DrsSettingsService(DrsSettingsMetaService metaService, DrsDecrypterService decrpterService)
            : base(metaService, decrpterService)
        {
            _baseProfileSettingIds = InitBaseProfileSettingIds();
        }

        private List<uint> InitBaseProfileSettingIds()
        {
            return DrsSession((hSession) =>
                GetProfileSettings(hSession, GetProfileHandle(hSession, "")).Select(x => x.settingId).ToList());
        }

        private readonly List<uint> _baseProfileSettingIds;

        public void DeleteProfile(string profileName)
        {
            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);

                var baseProfileHandle = GetProfileHandle(hSession, null);
                if (hProfile == baseProfileHandle)
                {
                    throw new InvalidOperationException("Base profile cannot be deleted.");
                }


                if (hProfile != IntPtr.Zero)
                {
                    // Try removing applications from profile before deleting, prevents possible orphans
                    var applications = GetProfileApplications(hSession, hProfile);
                    foreach (var app in applications)
                    {
                        DeleteApplication(hSession, hProfile, app);
                    }

                    var nvRes = DeleteProfile(hSession, hProfile);
                    if (nvRes != NvAPI_Status.NVAPI_OK)
                        throw new NvapiException("DRS_DeleteProfile", nvRes);

                    SaveSettings(hSession);
                }
            });

        }

        public string GetProfileNameByExeName(string appName)
        {
            string profileName = string.Empty;

            DrsSession((hSession) =>
            {
                var hProfile = FindApplicationByName(hSession, appName);
                if (hProfile != IntPtr.Zero)
                {
                    var profile = GetProfileInfo(hSession, hProfile);

                    if (profile.isPredefined == 0 || profile.numOfApps > 0)
                    {
                        profileName = profile.profileName;
                    }
                }
            });

            return profileName;
        }

        public int GetTotalProfileCount()
        {
            return DrsSession((hSession) => GetProfileCount(hSession));
        }

        public List<string> GetProfileNames(ref string baseProfileName)
        {
            var lstResult = new List<string>();
            var tmpBaseProfileName = baseProfileName;

            DrsSession((hSession) =>
            {
                var hBase = GetProfileHandle(hSession, null);
                var baseProfile = GetProfileInfo(hSession, hBase);
                tmpBaseProfileName = baseProfile.profileName;

                var profileHandles = EnumProfileHandles(hSession);
                foreach (IntPtr hProfile in profileHandles)
                {
                    var profile = GetProfileInfo(hSession, hProfile);

                    if (profile.isPredefined == 0 || profile.numOfApps > 0)
                    {
                        lstResult.Add(profile.profileName);
                    }
                }
            });

            lstResult = lstResult.OrderBy(_ => _).ToList();

            // Insert the global profile at the start
            lstResult.Insert(0, GlobalProfileName);

            baseProfileName = tmpBaseProfileName;
            return lstResult;
        }

        public void CreateProfile(string profileName, string applicationName = null)
        {
            DrsSession((hSession) =>
            {
                var hProfile = CreateProfile(hSession, profileName);

                if (applicationName != null)
                    AddApplication(hSession, hProfile, applicationName);

                SaveSettings(hSession);
            });
        }

        public void ResetProfile(string profileName, out bool removeFromModified)
        {
            bool tmpRemoveFromModified = false;
            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);
                var profile = GetProfileInfo(hSession, hProfile);

                if (profile.isPredefined == 1)
                {
                    var nvRes = nvw.Instance.DRS_RestoreProfileDefault(hSession, hProfile);
                    if (nvRes != NvAPI_Status.NVAPI_OK)
                        throw new NvapiException("DRS_RestoreProfileDefault", nvRes);

                    SaveSettings(hSession);
                    tmpRemoveFromModified = true;
                }
                else if (profile.numOfSettings > 0)
                {
                    int dropCount = 0;
                    var settings = GetProfileSettings(hSession, hProfile);

                    foreach (var setting in settings)
                    {
                        if (setting.settingLocation == NVDRS_SETTING_LOCATION.NVDRS_CURRENT_PROFILE_LOCATION)
                        {
                            if (nvw.Instance.DRS_DeleteProfileSetting(hSession, hProfile, setting.settingId) == NvAPI_Status.NVAPI_OK)
                            {
                                dropCount++;
                            }
                        }
                    }
                    if (dropCount > 0)
                    {
                        SaveSettings(hSession);
                    }
                }
            });

            removeFromModified = tmpRemoveFromModified;
        }

        public void ResetValue(string profileName, uint settingId, out bool removeFromModified)
        {
            var tmpRemoveFromModified = false;

            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);

                if (hProfile != IntPtr.Zero)
                {
                    var nvRes = nvw.Instance.DRS_RestoreProfileDefaultSetting(hSession, hProfile, settingId);
                    if (nvRes != NvAPI_Status.NVAPI_OK)
                        throw new NvapiException("DRS_RestoreProfileDefaultSetting", nvRes);

                    SaveSettings(hSession);

                    var modifyCount = 0;
                    var settings = GetProfileSettings(hSession, hProfile);

                    foreach (var setting in settings)
                    {
                        if (setting.isCurrentPredefined == 0 && setting.settingLocation == NVDRS_SETTING_LOCATION.NVDRS_CURRENT_PROFILE_LOCATION)
                        {
                            modifyCount++;
                        }
                    }
                    tmpRemoveFromModified = (modifyCount == 0);
                }
            });

            removeFromModified = tmpRemoveFromModified;
        }

        public void StoreSettingsToProfile(string profileName, List<KeyValuePair<uint, string>> settings)
        {
            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);

                foreach (var setting in settings)
                {
                    var settingMeta = meta.GetSettingMeta(setting.Key);
                    var settingType = settingMeta.SettingType ?? NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE;
                    var value = new NVDRS_SETTING_UNION();

                    switch (settingType)
                    {
                        case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                            value.dwordValue = DrsUtil.ParseDwordSettingValue(settingMeta, setting.Value);
                            break;
                        case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                            value.qwordValue = DrsUtil.ParseQwordSettingValue(settingMeta, setting.Value);
                            break;
                        case NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                            value.stringValue = DrsUtil.ParseStringSettingValue(settingMeta, setting.Value);
                            break;
                        case NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                            value.binaryValue = DrsUtil.ParseBinarySettingValue(settingMeta, setting.Value);
                            break;
                        default:
                            continue;
                    }

                    StoreValue(hSession, hProfile, setting.Key, settingType, value);
                }

                SaveSettings(hSession);
            });
        }

        private SettingItem CreateSettingItem(NVDRS_SETTING setting, bool useDefault = false)
        {
            // The meta is a cached instance shared with the view models: never change it here.
            var settingMeta = meta.GetSettingMeta(setting.settingId);
            var isPredefined = setting.isCurrentPredefined == 1 && setting.isPredefinedValid == 1;
            var isInProfile = setting.settingLocation == NVDRS_SETTING_LOCATION.NVDRS_CURRENT_PROFILE_LOCATION;
            var value = isPredefined ? setting.predefinedValue : setting.currentValue;
            var predefinedState = isInProfile ? SettingState.NvidiaSetting : SettingState.GlobalSetting;
            string valueRaw = "";
            string valueText = "";

            switch (settingMeta.SettingType)
            {
                case NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE:
                    var dword = useDefault ? settingMeta.DefaultDwordValue : value.dwordValue;
                    valueRaw = DrsUtil.GetDwordString(dword);
                    valueText = DrsUtil.GetDwordSettingValueName(settingMeta, dword);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_QWORD_TYPE:
                    var qword = useDefault ? settingMeta.DefaultQwordValue : value.qwordValue;
                    valueRaw = DrsUtil.GetQwordString(qword);
                    valueText = DrsUtil.GetQwordSettingValueName(settingMeta, qword);
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE:
                    valueRaw = useDefault ? settingMeta.DefaultStringValue : value.stringValue;
                    valueText = DrsUtil.GetStringSettingValueName(settingMeta, valueRaw);
                    predefinedState = SettingState.NvidiaSetting;
                    break;
                case NVDRS_SETTING_TYPE.NVDRS_BINARY_TYPE:
                    var binary = useDefault ? settingMeta.DefaultBinaryValue : value.binaryValue;
                    valueRaw = DrsUtil.GetBinaryString(binary);
                    valueText = DrsUtil.GetBinarySettingValueName(settingMeta, binary);
                    predefinedState = SettingState.NvidiaSetting;
                    break;
            }

            return new SettingItem()
            {
                SettingId = setting.settingId,
                SettingText = settingMeta.SettingName,
                GroupName = settingMeta.GroupName,
                AlternateNames = settingMeta.AlternateNames,
                ValueRaw = valueRaw,
                ValueText = valueText,
                State = useDefault ? SettingState.NotAssiged
                    : isPredefined ? predefinedState
                    : isInProfile ? SettingState.UserdefinedSetting
                    : SettingState.GlobalSetting,
                SettingType = settingMeta.SettingType ?? NVDRS_SETTING_TYPE.NVDRS_DWORD_TYPE,
                IsStringValue = settingMeta.SettingType == NVDRS_SETTING_TYPE.NVDRS_WSTRING_TYPE,
                IsApiExposed = settingMeta.IsApiExposed,
                IsSettingHidden = settingMeta.IsSettingHidden,
            };
        }

        /// <summary>Ignores errors: the first real use reports them.</summary>
        public void PreloadProfiles()
        {
            try
            {
                DrsSession((hSession) => EnumProfileHandles(hSession));
            }
            catch (NvapiException)
            {
            }
        }

        public SettingItem GetSettingItem(string profileName, uint settingId)
        {
            return DrsSession((hSession) => ReadSettingItem(hSession, GetProfileHandle(hSession, profileName), settingId));
        }

        private SettingItem ReadSettingItem(IntPtr hSession, IntPtr hProfile, uint settingId)
        {
            var setting = ReadSetting(hSession, hProfile, settingId);
            return setting != null
                ? CreateSettingItem(setting.Value)
                : CreateSettingItem(new NVDRS_SETTING() { settingId = settingId }, true);
        }

        public void GetReferenceValues(string profileName, uint settingId, out string globalValue, out string nvidiaValue)
        {
            string global = null;
            string nvidia = null;
            DrsSession((hSession) =>
            {
                var hGlobal = GetProfileHandle(hSession, null);
                global = ReadSettingItem(hSession, hGlobal, settingId).ValueText;
                nvidia = ReadPredefinedValue(hSession, GetProfileHandle(hSession, profileName), settingId)
                    ?? ReadPredefinedValue(hSession, hGlobal, settingId)
                    ?? CreateSettingItem(new NVDRS_SETTING() { settingId = settingId }, true).ValueText;
            });
            globalValue = global;
            nvidiaValue = nvidia;
        }

        private string ReadPredefinedValue(IntPtr hSession, IntPtr hProfile, uint settingId)
        {
            var setting = ReadSetting(hSession, hProfile, settingId);
            if (setting == null || setting.Value.isPredefinedValid != 1)
                return null;

            var predefined = setting.Value;
            predefined.isCurrentPredefined = 1;
            return CreateSettingItem(predefined).ValueText;
        }

        public List<SettingItem> GetSettingsForProfile(string profileName, bool showActiveFromDisabledSources, ref Dictionary<string, string> applications)
        {
            var result = new List<SettingItem>();
            var settingIds = meta.GetSettingIds();

            // By default the list is limited to the enabled setting sources. Only when the
            // user opts in do we also surface the settings that are active in the profile
            // (predefined / global / user) regardless of whether their source is enabled.
            if (showActiveFromDisabledSources)
                settingIds.AddRange(_baseProfileSettingIds);

            var listedIds = new HashSet<uint> { 0 };

            applications = DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);

                if (showActiveFromDisabledSources)
                {
                    foreach (var profileSetting in GetProfileSettings(hSession, hProfile))
                    {
                        result.Add(CreateSettingItem(profileSetting));
                        listedIds.Add(profileSetting.settingId);
                    }
                }

                foreach (var settingId in settingIds)
                {
                    if (listedIds.Add(settingId))
                        result.Add(ReadSettingItem(hSession, hProfile, settingId));
                }

                return GetProfileApplications(hSession, hProfile)
                    .ToDictionary(GetApplicationFingerprint, x => x.appName);

            });

            return result.OrderBy(x => x.SettingText).ThenBy(x => x.GroupName).ToList();
        }

        public void AddApplication(string profileName, string applicationName, string fileInFolder = null)
        {
            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);
                AddApplication(hSession, hProfile, applicationName, fileInFolder);
                SaveSettings(hSession);
            });
        }

        public void RemoveApplication(string profileName, string applicationFingerprint)
        {
            DrsSession((hSession) =>
            {
                var hProfile = GetProfileHandle(hSession, profileName);
                var applications = GetProfileApplications(hSession, hProfile);
                foreach (var app in applications)
                {
                    if (GetApplicationFingerprint(app) != applicationFingerprint) continue;
                    DeleteApplication(hSession, hProfile, app);
                    break;
                }
                SaveSettings(hSession);
            });
        }

        private string GetApplicationFingerprint(NVDRS_APPLICATION_V4 application)
        {
            return $"{application.appName}|{application.fileInFolder}|{application.userFriendlyName}|{application.launcher}";
        }

    }

}

