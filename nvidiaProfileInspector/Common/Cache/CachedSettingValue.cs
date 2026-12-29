using System;
using System.Text;

namespace nvidiaProfileInspector.Common
{
    public class CachedSettingValue
    {
        public string ValueStr = "";
        public uint Value;
        public ulong QwordValue;
        public byte[] ValueBin = Array.Empty<byte>();
        public StringBuilder ProfileNames { get; } = new StringBuilder();
        public uint ValueProfileCount { get; private set; }

        public void AddProfile(string profileName)
        {
            if (ValueProfileCount++ > 0)
                ProfileNames.Append(", ");
            ProfileNames.Append(profileName);
        }
    }
}
