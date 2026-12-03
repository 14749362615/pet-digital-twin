using System;
using UnityEngine;

namespace AnimalTwin
{
    // An opt-in launcher for the local, photographed samples. The usual entry point is the login screen.
    static class LocalSampleLaunch
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static async void Start()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-local-sample") < 0) return;
            string account = Environment.GetEnvironmentVariable("TWIN_SAMPLE_EMAIL");
            string password = Environment.GetEnvironmentVariable("TWIN_SAMPLE_PASSWORD");
            Environment.SetEnvironmentVariable("TWIN_SAMPLE_PASSWORD", null);
            Environment.SetEnvironmentVariable("TWIN_SAMPLE_EMAIL", null);
            string address = Environment.GetEnvironmentVariable("TWIN_SERVER_URL") ?? "http://127.0.0.1:8000";
            if (!Uri.TryCreate(address, UriKind.Absolute, out var server) || !server.IsLoopback ||
                string.IsNullOrEmpty(account) || string.IsNullOrEmpty(password)) return;
            var client = UnityEngine.Object.FindObjectOfType<WorldClient>();
            try
            {
#if HABITAT_REVIEW
                client.gameObject.AddComponent<NativeHomeReview>();
                await client.Connect(address, account, password, rememberAddress: false);
#else
                await client.Connect(address, account, password);
#endif
            }
            catch (Exception e) { Debug.LogWarning(ClientErrors.ForDisplay(e, "本机示例账户连接失败。")); }
        }
    }
}
