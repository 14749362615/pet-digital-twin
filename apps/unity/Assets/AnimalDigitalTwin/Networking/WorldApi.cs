using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace AnimalTwin
{
    [Serializable] public sealed class Credentials { public string email, password; }
    [Serializable] public sealed class Session { public string token; }
    [Serializable] public sealed class PetInfo
    {
        public string id, name, species, display_name_zh;
        public string DisplayName => string.IsNullOrEmpty(display_name_zh) ? name : display_name_zh;
    }
    [Serializable] public sealed class PetList { public PetInfo[] items; }
    [Serializable] public sealed class Placement { public string pet_id, direction; public float x, y; public RoutineState routine; }
    [Serializable] public sealed class WorldState { public string scene; public Placement[] pets; }
    [Serializable] public sealed class ClipLink
    {
        public string action, direction, asset_id, metadata_url, sheet_url, sheet_sha256;
        public int version;
    }
    [Serializable] public sealed class PetManifest
    {
        public string pet_id, name, species, display_name_zh;
        public ClipLink[] animations;
        public string DisplayName => string.IsNullOrEmpty(display_name_zh) ? name : display_name_zh;
    }
    public sealed class WorldConflictException : InvalidOperationException
    {
        public WorldConflictException() : base("其他设备已修改这个世界，自动保存已暂停。请选择合并本机更改或载入服务器版本。（HTTP 412）") {}
    }

    public sealed class WorldApi : IDisposable
    {
        readonly Uri origin;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        string token;
        string worldTag;

        public WorldApi(string address)
        {
            if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out origin) ||
                !(origin.Scheme == "https" || (origin.Scheme == "http" && origin.IsLoopback)) ||
                origin.AbsolutePath != "/" || origin.UserInfo.Length != 0 ||
                origin.Query.Length != 0 || origin.Fragment.Length != 0)
                throw ClientErrors.ForUser(new ArgumentException("请输入 HTTPS 服务器地址。本机运行时可填写 http://127.0.0.1:8000。"));
        }

        public void Dispose() { token = null; lifetime.Cancel(); lifetime.Dispose(); }

        public async Task SignIn(string email, string password)
        {
            var result = await Json<Session>("POST", "/api/auth/login", new Credentials { email = email, password = password });
            if (string.IsNullOrWhiteSpace(result.token))
                throw ClientErrors.ForUser(new FormatException("服务器未返回登录凭证，请确认服务器地址后重新登录。"));
            token = result.token;
        }
        public Task SignOut() => Bytes("POST", "/api/auth/logout");
        public async Task<PetInfo[]> Pets()
        {
            string raw = Encoding.UTF8.GetString(await Bytes("GET", "/api/pets"));
            return ReadJson<PetList>("{\"items\":" + raw + "}").items ?? Array.Empty<PetInfo>();
        }
        public Task<WorldState> World() => Json<WorldState>("GET", "/api/world");
        public Task Save(WorldState state) => Bytes("PUT", "/api/world", state);
        public Task<PetManifest> Manifest(string id) => Json<PetManifest>("GET", "/api/pets/" + Uri.EscapeDataString(id) + "/manifest");

        public async Task<T> Json<T>(string method, string path, object body = null) where T : class
        {
            string raw = Encoding.UTF8.GetString(await Bytes(method, path, body));
            return ReadJson<T>(raw);
        }

        static T ReadJson<T>(string raw) where T : class
        {
            const string message = "无法读取服务器返回的数据，请确认应用与服务器版本一致后重试。";
            try { return JsonUtility.FromJson<T>(raw) ?? throw ClientErrors.ForUser(new FormatException(message)); }
            catch (ArgumentException e) { throw ClientErrors.ForUser(new FormatException(message, e)); }
        }

        public async Task<byte[]> Bytes(string method, string path, object body = null, int limit = 4 * 1024 * 1024)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("/api/", StringComparison.Ordinal) ||
                !Uri.TryCreate(origin, path, out var target) || target.Authority != origin.Authority ||
                target.Scheme != origin.Scheme || !target.AbsolutePath.StartsWith("/api/", StringComparison.Ordinal))
                throw ClientErrors.ForUser(new FormatException("资源地址不属于当前服务器，请刷新宠物资源。"));
            var cancel = lifetime.Token;
            cancel.ThrowIfCancellationRequested();
            using (var req = new UnityWebRequest(target, method))
            {
                var download = new BoundedDownload(limit);
                req.downloadHandler = download;
                req.timeout = 45;
                req.redirectLimit = 0;
                if (token != null) req.SetRequestHeader("Authorization", "Bearer " + token);
                if (path == "/api/world" && method == "PUT")
                    req.SetRequestHeader("If-Match", worldTag ?? throw ClientErrors.ForUser(new InvalidOperationException("保存前请先载入服务器上的世界。")));
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                await Send(req, cancel);
                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (req.responseCode == 412 && path == "/api/world") throw new WorldConflictException();
                    string message = download.ExceededLimit
                        ? "服务器返回的数据超过客户端大小限制，请在工作室检查资源尺寸。"
                        : ClientErrors.RequestFailure(req.responseCode, path == "/api/auth/login");
                    throw ClientErrors.ForUser(new InvalidOperationException(message));
                }
                if (path == "/api/world")
                    worldTag = req.GetResponseHeader("ETag") ?? throw ClientErrors.ForUser(new FormatException("服务器未返回世界版本信息，请确认客户端和服务器版本一致后重新载入。"));
                return req.downloadHandler.data;
            }
        }

        public static async Task Send(UnityWebRequest req, CancellationToken cancel)
        {
            var op = req.SendWebRequest();
            while (!op.isDone)
            {
                if (cancel.IsCancellationRequested) { req.Abort(); cancel.ThrowIfCancellationRequested(); }
                await Task.Yield();
            }
            cancel.ThrowIfCancellationRequested();
        }

        sealed class BoundedDownload : DownloadHandlerScript
        {
            readonly System.IO.MemoryStream dataStream = new System.IO.MemoryStream();
            readonly int limit;
            public bool ExceededLimit { get; private set; }
            public BoundedDownload(int limit) : base(new byte[64 * 1024]) { this.limit = limit; }
            protected override bool ReceiveData(byte[] bytes, int size)
            {
                if (bytes == null || size < 0) return false;
                if (dataStream.Length + size > limit) { ExceededLimit = true; return false; }
                dataStream.Write(bytes, 0, size);
                return true;
            }
            protected override byte[] GetData() => dataStream.ToArray();
        }
    }
}
