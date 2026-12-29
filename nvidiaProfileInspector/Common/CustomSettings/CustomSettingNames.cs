using nvidiaProfileInspector.Common.Helper;
using System;
using System.Collections.Generic;

namespace nvidiaProfileInspector.Common.CustomSettings
{
    [Serializable]
    public class CustomSettingNames
    {
        public List<CustomSetting> Settings = new List<CustomSetting>();

        public static CustomSettingNames FactoryLoadFromFile(string filename)
        {
            return XMLHelper<CustomSettingNames>.DeserializeFromXMLFile(filename);
        }

        public static CustomSettingNames FactoryLoadFromString(string xml)
        {
            return XMLHelper<CustomSettingNames>.DeserializeFromXmlString(xml);
        }
    }
}
