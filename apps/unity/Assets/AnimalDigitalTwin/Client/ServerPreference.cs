using System;
using UnityEngine;

namespace AnimalTwin
{
    internal static class ServerPreference
    {
        internal const string Key = "field-server";
        const string LocalServer = "http://127.0.0.1:8000";

        internal static string Load()
        {
            var configured = Environment.GetEnvironmentVariable("TWIN_SERVER_URL");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            if (PlayerPrefs.HasKey(Key)) return PlayerPrefs.GetString(Key);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Unity namespaces PlayerPrefs by product name. Carry over only the
            // previous Windows player's server address after localizing its title.
            var value = new byte[1204]; // At most 300 UTF-8 characters plus the terminator.
            uint length = (uint)value.Length;
            var currentUser = new IntPtr(unchecked((int)0x80000001));
            const uint stringOrBinary = 0x00000002 | 0x00000008;
            if (RegGetValueW(currentUser, @"Software\Animal Digital Twin\Pet Habitat", "field-server_h809096111",
                stringOrBinary, out uint type, value, ref length) == 0)
            {
                var encoding = type == 1 ? System.Text.Encoding.Unicode : System.Text.Encoding.UTF8;
                var address = encoding.GetString(value, 0, (int)length).TrimEnd('\0');
                if (!string.IsNullOrWhiteSpace(address)) return address;
            }
#endif
            return LocalServer;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            ExactSpelling = true)]
        static extern int RegGetValueW(IntPtr key, string subKey, string name, uint flags, out uint type,
            [System.Runtime.InteropServices.Out] byte[] data, ref uint size);
#endif
    }
}
