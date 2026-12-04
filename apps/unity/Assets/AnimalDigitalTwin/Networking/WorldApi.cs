using System;
using System.IO;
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
        public string id, name, species, display_name_zh, habitat_status;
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
        internal Uri Origin => origin;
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
        public Task<PetInfo> GetPet(string id) => Json<PetInfo>("GET", "/api/pets/" + Uri.EscapeDataString(id));
        public async Task<PetInfo> CreatePetFromPhoto(string name, string species, string filePath, string requestId)
        {
            if (string.IsNullOrWhiteSpace(name) || (species != "cat" && species != "dog"))
                throw ClientErrors.ForUser(new ArgumentException("请填写宠物名字，并选择猫或狗。"));
            if (!Guid.TryParseExact(requestId, "N", out _))
                throw ClientErrors.ForUser(new ArgumentException("请重新打开添加宠物窗口后再提交。"));
            var form = new WWWForm();
            form.AddField("name", name.Trim(), Encoding.UTF8);
            form.AddField("species", species);
            form.AddField("request_id", requestId);
            var bytes = await PostPhoto("/api/pets/with-photo", filePath, form);
            var pet = ReadJson<PetInfo>(Encoding.UTF8.GetString(bytes));
            if (string.IsNullOrEmpty(pet.id) || pet.species != species)
                throw ClientErrors.ForUser(new FormatException("服务器未返回完整的宠物档案，请刷新宠物列表。"));
            return pet;
        }

        public Task UploadPetPhoto(string petId, string filePath) =>
            PostPhoto("/api/pets/" + Uri.EscapeDataString(petId) + "/photos", filePath, new WWWForm());

        async Task<byte[]> PostPhoto(string path, string filePath, WWWForm form)
        {
            if (token == null) throw ClientErrors.ForUser(new InvalidOperationException("请先登录，再上传宠物照片。"));
            var cancel = lifetime.Token;
            string extension = Path.GetExtension(filePath ?? "").ToLowerInvariant();
            string mime = extension == ".png" ? "image/png" : extension == ".webp" ? "image/webp" :
                extension == ".jpg" || extension == ".jpeg" ? "image/jpeg" : null;
            if (mime == null) throw ClientErrors.ForUser(new ArgumentException("请选择 JPG、PNG 或 WebP 格式的照片。"));
            byte[] photo = await Task.Run(() => ReadPhoto(filePath, cancel), cancel);
            cancel.ThrowIfCancellationRequested();
            form.AddBinaryData("file", photo, "photo" + extension, mime);
            return await Request("POST", path, form.data, form.headers["Content-Type"], 64 * 1024, true);
        }

        static byte[] ReadPhoto(string path, CancellationToken cancel)
        {
            const int maximum = 12 * 1024 * 1024;
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long length = file.Length;
                    if (length == 0 || length > maximum)
                        throw ClientErrors.ForUser(new ArgumentException("照片不能为空，单张最多 12 MiB。"));
                    var bytes = new byte[(int)length];
                    int count = 0;
                    while (count < bytes.Length)
                    {
                        cancel.ThrowIfCancellationRequested();
                        int read = file.Read(bytes, count, Math.Min(128 * 1024, bytes.Length - count));
                        if (read == 0) throw new EndOfStreamException();
                        count += read;
                    }
                    return bytes;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is System.Security.SecurityException || error is NotSupportedException)
            {
                throw ClientErrors.ForUser(new IOException("无法读取所选照片，请确认文件仍在本机且允许读取，然后重新选择。", error));
            }
        }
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

        public Task<byte[]> Bytes(string method, string path, object body = null, int limit = 4 * 1024 * 1024) =>
            Request(method, path, body == null ? null : Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)), "application/json", limit, false);

        async Task<byte[]> Request(string method, string path, byte[] payload, string contentType, int limit, bool photo)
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
                if (payload != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(payload);
                    req.SetRequestHeader("Content-Type", contentType);
                }
                await Send(req, cancel);
                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (req.responseCode == 412 && path == "/api/world") throw new WorldConflictException();
                    string message = download.ExceededLimit
                        ? "服务器返回的数据超过客户端大小限制，请在工作室检查资源尺寸。"
                        : photo ? PhotoFailure(req.responseCode, path == "/api/pets/with-photo")
                        : ClientErrors.RequestFailure(req.responseCode, path == "/api/auth/login");
                    throw ClientErrors.ForUser(new InvalidOperationException(message));
                }
                if (path == "/api/world")
                    worldTag = req.GetResponseHeader("ETag") ?? throw ClientErrors.ForUser(new FormatException("服务器未返回世界版本信息，请确认客户端和服务器版本一致后重新载入。"));
                return req.downloadHandler.data;
            }
        }

        static string PhotoFailure(long code, bool creating)
        {
            switch (code)
            {
                case 404 when creating: return "当前服务器缺少照片建档接口，请更新服务器后再试。（状态码 404）";
                case 409: return creating ? "这次提交的宠物信息已改变，请重新选择照片或重新打开表单。（状态码 409）" :
                    "每只宠物最多可保存 12 张照片，请先在工作室移除不再需要的照片。（状态码 409）";
                case 413: return "单张照片最多 12 MiB，请缩小文件后再上传。（状态码 413）";
                case 415: return "请选择单帧 JPG、PNG 或 WebP 照片。（状态码 415）";
                case 422: return "请确认照片能正常打开，短边至少 32 像素、总计不超过 1600 万像素，宠物名字不超过 80 字。（状态码 422）";
                default: return ClientErrors.RequestFailure(code, false);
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
