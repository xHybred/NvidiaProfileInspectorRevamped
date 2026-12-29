using nvidiaProfileInspector.Common.Helper;
using nvidiaProfileInspector.Common.Import;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace nvidiaProfileInspector.Common
{
    /// <summary>Named groups of settings, stored next to the settings file in the .nip format.</summary>
    public class PresetService
    {
        private static string FileName => Path.Combine(UserSettings.GetProductDataFolder(), "presets.xml");

        public List<string> GetNames()
        {
            return Load().Select(x => x.ProfileName).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public List<ProfileSetting> GetSettings(string name)
        {
            return Load().FirstOrDefault(x => x.ProfileName == name)?.Settings ?? new List<ProfileSetting>();
        }

        public void Add(string name, List<ProfileSetting> settings)
        {
            var presets = Load();
            presets.RemoveAll(x => x.ProfileName == name);
            presets.Add(new Profile { ProfileName = name, Settings = settings });
            Save(presets);
        }

        public void Delete(string name)
        {
            var presets = Load();
            presets.RemoveAll(x => x.ProfileName == name);
            Save(presets);
        }

        private static Profiles Load()
        {
            return File.Exists(FileName) ? XMLHelper<Profiles>.DeserializeFromXMLFile(FileName) : new Profiles();
        }

        private static void Save(Profiles presets)
        {
            var tempFile = FileName + ".tmp";
            XMLHelper<Profiles>.SerializeToXmlFile(presets, tempFile, Encoding.Unicode, true);
            if (File.Exists(FileName))
                File.Replace(tempFile, FileName, null);
            else
                File.Move(tempFile, FileName);
        }
    }
}
