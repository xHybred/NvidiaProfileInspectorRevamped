using nvidiaProfileInspector.Common.Helper;
using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using nvw = nvidiaProfileInspector.Native.NVAPI2.NvapiDrsWrapper;

namespace nvidiaProfileInspector.Common
{
    public abstract class DrsSettingsServiceBase
    {
        public static readonly float DriverVersion;
        public static readonly string DriverBranch;

        protected DrsSettingsMetaService meta;
        protected DrsDecrypterService decrypter;

        static DrsSettingsServiceBase()
        {
            float version = 0f;
            string branch = "";
            uint sysDrvVersion = 0;
            var sysDrvBranch = new StringBuilder((int)NvapiDrsWrapper.NVAPI_SHORT_STRING_MAX);

            if (nvw.Instance.SYS_GetDriverAndBranchVersion(ref sysDrvVersion, sysDrvBranch) == NvAPI_Status.NVAPI_OK)
            {
                try { version = (float)(sysDrvVersion / 100f); }
                catch { }
                branch = sysDrvBranch.ToString();
            }

            DriverVersion = version;
            DriverBranch = branch;
        }

        public DrsSettingsServiceBase(DrsSettingsMetaService metaService, DrsDecrypterService decrpterService = null)
        {
            meta = metaService;
            decrypter = decrpterService;
        }

        protected void DrsSession(Action<IntPtr> action)
        {
            DrsSessionScope.DrsSession(hSession =>
            {
                action(hSession);
                return true;
            });
        }

        protected T DrsSession<T>(Func<IntPtr, T> action)
        {
            return DrsSessionScope.DrsSession(action);
        }

        protected IntPtr GetProfileHandle(IntPtr hSession, string profileName)
        {
            var hProfile = IntPtr.Zero;

            if (string.IsNullOrEmpty(profileName))
            {
                var nvRes = nvw.Instance.DRS_GetCurrentGlobalProfile(hSession, ref hProfile);

                if (hProfile == IntPtr.Zero)
                    throw new NvapiException("DRS_GetCurrentGlobalProfile", NvAPI_Status.NVAPI_PROFILE_NOT_FOUND);

                if (nvRes != NvAPI_Status.NVAPI_OK)
                    throw new NvapiException("DRS_GetCurrentGlobalProfile", nvRes);
            }
            else
            {
                var nvRes = nvw.Instance.DRS_FindProfileByName(hSession, new StringBuilder(profileName), ref hProfile);

                if (nvRes == NvAPI_Status.NVAPI_PROFILE_NOT_FOUND)
                    return IntPtr.Zero;

                if (nvRes != NvAPI_Status.NVAPI_OK)
                    throw new NvapiException("DRS_FindProfileByName", nvRes);
            }
            return hProfile;
        }

        protected IntPtr CreateProfile(IntPtr hSession, string profileName)
        {
            if (string.IsNullOrEmpty(profileName))
                throw new ArgumentNullException("profileName");

            var hProfile = IntPtr.Zero;

            var newProfile = new NVDRS_PROFILE()
            {
                version = nvw.NVDRS_PROFILE_VER,
                profileName = profileName,
            };

            lock (DrsSessionScope.ProfileHandlesLock)
            {
                var nvRes = nvw.Instance.DRS_CreateProfile(hSession, ref newProfile, ref hProfile);
                if (nvRes != NvAPI_Status.NVAPI_OK)
                    throw new NvapiException("DRS_CreateProfile", nvRes);

                DrsSessionScope.SetProfileHandles(hSession, null);
            }

            return hProfile;
        }

        protected NvAPI_Status DeleteProfile(IntPtr hSession, IntPtr hProfile)
        {
            lock (DrsSessionScope.ProfileHandlesLock)
            {
                DrsSessionScope.SetProfileHandles(hSession, null);
                return nvw.Instance.DRS_DeleteProfile(hSession, hProfile);
            }
        }

        protected NVDRS_PROFILE GetProfileInfo(IntPtr hSession, IntPtr hProfile)
        {
            var tmpProfile = new NVDRS_PROFILE();
            tmpProfile.version = nvw.NVDRS_PROFILE_VER;

            var gpRes = nvw.Instance.DRS_GetProfileInfo(hSession, hProfile, ref tmpProfile);
            if (gpRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_GetProfileInfo", gpRes);

            return tmpProfile;
        }

        protected void StoreSetting(IntPtr hSession, IntPtr hProfile, NVDRS_SETTING newSetting)
        {
            var ssRes = nvw.Instance.DRS_SetSetting(hSession, hProfile, ref newSetting);
            if (ssRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_SetSetting", ssRes);
        }

        protected void StoreValue(IntPtr hSession, IntPtr hProfile, uint settingId, NVDRS_SETTING_TYPE settingType, NVDRS_SETTING_UNION value)
        {
            StoreSetting(hSession, hProfile, new NVDRS_SETTING()
            {
                version = nvw.NVDRS_SETTING_VER,
                settingId = settingId,
                settingType = settingType,
                settingLocation = NVDRS_SETTING_LOCATION.NVDRS_CURRENT_PROFILE_LOCATION,
                currentValue = value,
            });
        }

        protected NVDRS_SETTING? ReadSetting(IntPtr hSession, IntPtr hProfile, uint settingId)
        {
            var newSetting = new NVDRS_SETTING()
            {
                version = nvw.NVDRS_SETTING_VER,
            };

            var ssRes = nvw.Instance.DRS_GetSetting(hSession, hProfile, settingId, ref newSetting);
            if (ssRes == NvAPI_Status.NVAPI_SETTING_NOT_FOUND)
                return null;

            if (ssRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_GetSetting", ssRes);

            if (decrypter != null && decrypter.HasInternalSettings)
                decrypter.DecryptSettingIfNeeded(GetProfileInfo(hSession, hProfile).profileName, ref newSetting);

            return newSetting;
        }

        protected void AddApplication(IntPtr hSession, IntPtr hProfile, string applicationName, string fileInFolder = null)
        {
            var newApp = new NVDRS_APPLICATION_V4()
            {
                version = nvw.NVDRS_APPLICATION_VER_V4,
                appName = applicationName,
                fileInFolder = fileInFolder
            };

            var caRes = nvw.Instance.DRS_CreateApplication(hSession, hProfile, ref newApp);

            if (caRes == NvAPI_Status.NVAPI_EXECUTABLE_ALREADY_IN_USE
                && MitigateNvapiAlreadyInUseBug(hSession, hProfile, newApp))
                return;

            if (caRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_CreateApplication", caRes);
        }

        protected bool MitigateNvapiAlreadyInUseBug(IntPtr hSession, IntPtr hProfile, NVDRS_APPLICATION_V4 pApplication)
        {
            var exeOnly = Path.GetFileName(pApplication.appName);
            if (exeOnly == pApplication.appName) return false;

            try
            {
                var fullMatchProfile = FindApplicationByName(hSession, pApplication.appName);
                if (fullMatchProfile == hProfile) return false;
            }
            catch (NvapiException) { }

            IntPtr otherProfile = IntPtr.Zero;
            try
            {
                otherProfile = FindApplicationByName(hSession, exeOnly);
            }
            catch (NvapiException)
            {
                return false;
            }

            if (otherProfile == hProfile) return false;

            var otherApps = GetProfileApplications(hSession, otherProfile);
            
            NVDRS_APPLICATION_V4 appToRestore = new NVDRS_APPLICATION_V4() { version = 1 };

            foreach (var app in otherApps)
            {
                if (app.appName.Equals(exeOnly, StringComparison.InvariantCultureIgnoreCase))
                {
                    DeleteApplication(hSession, otherProfile, app);
                    appToRestore = app;
                    break;
                }
            }

            if (appToRestore.version == 1) return false;

            var resCurrentProfile = nvw.Instance.DRS_CreateApplication(hSession, hProfile, ref pApplication);
            if (resCurrentProfile != NvAPI_Status.NVAPI_OK)
                throw new ApplicationException($"NVAPI Bug mitigation failed to add application '{pApplication.appName}' in current profile");

            var resOtherProfile = nvw.Instance.DRS_CreateApplication(hSession, otherProfile, ref appToRestore);
            if (resOtherProfile != NvAPI_Status.NVAPI_OK)
            {
                var profile = GetProfileInfo(hSession, otherProfile);
                throw new ApplicationException($"NVAPI Bug mitigation failed to restore application '{appToRestore.appName}' in profile '{profile.profileName}'");
            }

            return true;
        }


        protected void DeleteApplication(IntPtr hSession, IntPtr hProfile, NVDRS_APPLICATION_V4 application)
        {
            var caRes = nvw.Instance.DRS_DeleteApplicationEx(hSession, hProfile, ref application);
            if (caRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_DeleteApplication", caRes);
        }

        protected int GetProfileCount(IntPtr hSession)
        {
            uint count = 0;
            var nvRes = nvw.Instance.DRS_GetNumProfiles(hSession, ref count);
            if (nvRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_GetNumProfiles", nvRes);
            return (int)count;
        }

        protected IReadOnlyList<IntPtr> EnumProfileHandles(IntPtr hSession)
        {
            lock (DrsSessionScope.ProfileHandlesLock)
                return EnumProfileHandlesCore(hSession);
        }

        private IReadOnlyList<IntPtr> EnumProfileHandlesCore(IntPtr hSession)
        {
            var profileHandles = DrsSessionScope.GetProfileHandles(hSession);
            if (profileHandles != null && profileHandles.Count == GetProfileCount(hSession))
                return profileHandles;

            profileHandles = new List<IntPtr>();
            var hProfile = IntPtr.Zero;
            NvAPI_Status nvRes;
            while ((nvRes = nvw.Instance.DRS_EnumProfiles(hSession, (uint)profileHandles.Count, ref hProfile)) == NvAPI_Status.NVAPI_OK)
                profileHandles.Add(hProfile);

            if (nvRes != NvAPI_Status.NVAPI_END_ENUMERATION)
                throw new NvapiException("DRS_EnumProfiles", nvRes);

            DrsSessionScope.SetProfileHandles(hSession, profileHandles);
            return profileHandles;
        }

        protected NVDRS_SETTING[] GetProfileSettings(IntPtr hSession, IntPtr hProfile)
        {
            return GetProfileSettings(hSession, hProfile, GetProfileInfo(hSession, hProfile));
        }

        protected NVDRS_SETTING[] GetProfileSettings(IntPtr hSession, IntPtr hProfile, NVDRS_PROFILE profile)
        {
            if (profile.numOfSettings == 0)
                return new NVDRS_SETTING[0];

            var esRes = nvw.Instance.DRS_EnumSettings(hSession, hProfile, profile.numOfSettings, out var settings);
            if (esRes != NvAPI_Status.NVAPI_OK && esRes != NvAPI_Status.NVAPI_END_ENUMERATION)
                throw new NvapiException("DRS_EnumSettings", esRes);

            if (decrypter != null && decrypter.HasInternalSettings)
            {
                for (int i = 0; i < settings.Length; i++)
                    decrypter.DecryptSettingIfNeeded(profile.profileName, ref settings[i]);
            }

            return settings;
        }

        protected NVDRS_APPLICATION_V4[] GetProfileApplications(IntPtr hSession, IntPtr hProfile)
        {
            var count = GetProfileInfo(hSession, hProfile).numOfApps;
            if (count == 0)
                return new NVDRS_APPLICATION_V4[0];

            var esRes = nvw.Instance.DRS_EnumApplications(hSession, hProfile, count, out var apps);
            if (esRes != NvAPI_Status.NVAPI_OK && esRes != NvAPI_Status.NVAPI_END_ENUMERATION)
                throw new NvapiException("DRS_EnumApplications", esRes);

            return apps;
        }

        protected IntPtr FindApplicationByName(IntPtr hSession, string appName)
        {
            IntPtr hProfile = IntPtr.Zero;
            NVDRS_APPLICATION_V4 app = new NVDRS_APPLICATION_V4();
            app.version = NvapiDrsWrapper.NVDRS_APPLICATION_VER_V4;

            var res = NvapiDrsWrapper.Instance.DRS_FindApplicationByName(hSession, new StringBuilder(appName), ref hProfile, ref app);

            if (res != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_FindApplicationByName", res);

            return hProfile;
        }

        public static event Action SettingsSaved;

        protected void SaveSettings(IntPtr hSession)
        {
            var nvRes = nvw.Instance.DRS_SaveSettings(hSession);
            if (nvRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_SaveSettings", nvRes);

            SettingsSaved?.Invoke();
        }

        protected void LoadSettingsFileEx(IntPtr hSession, string filename)
        {
            lock (DrsSessionScope.ProfileHandlesLock)
            {
                DrsSessionScope.SetProfileHandles(hSession, null);
                var nvRes = nvw.Instance.DRS_LoadSettingsFromFileEx(hSession, new StringBuilder(filename));
                if (nvRes != NvAPI_Status.NVAPI_OK)
                    throw new NvapiException("DRS_LoadSettingsFromFileEx", nvRes);
            }
        }

        protected void SaveSettingsFileEx(IntPtr hSession, string filename)
        {
            var nvRes = nvw.Instance.DRS_SaveSettingsToFileEx(hSession, new StringBuilder(filename));
            if (nvRes != NvAPI_Status.NVAPI_OK)
                throw new NvapiException("DRS_SaveSettingsToFileEx", nvRes);
        }

        protected string ReadSettingsText(IntPtr hSession)
        {
            var filename = TempFile.GetTempFileName();
            try
            {
                SaveSettingsFileEx(hSession, filename);
                return File.ReadAllText(filename);
            }
            finally
            {
                File.Delete(filename);
            }
        }

        /// <summary>Null when no profile starts on this line.</summary>
        protected static string GetProfileNameFromSettingsText(string line)
        {
            return line.StartsWith("Profile \"", StringComparison.Ordinal) ? GetQuotedText(line) : null;
        }

        protected static string GetQuotedText(string line)
        {
            var start = line.IndexOf('"') + 1;
            var end = line.IndexOf('"', start);
            return end < 0 ? line.Substring(start).TrimEnd() : line.Substring(start, end - start);
        }
    }
}
