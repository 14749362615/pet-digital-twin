using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class WorldClient : MonoBehaviour
    {
        WorldApi api;
        Habitat habitat;
        Camera viewer;
        PetInfo[] pets = Array.Empty<PetInfo>();
        readonly Dictionary<string, Placement> placements = new Dictionary<string, Placement>();
        readonly Dictionary<string, PetBehaviour> residents = new Dictionary<string, PetBehaviour>();
        readonly Dictionary<string, string> problems = new Dictionary<string, string>();
        string email = "", password = "", address, scene, selected, status;
        bool signedIn, busy, tracking, worldConflict;
        bool quitting, allowQuit, discardOnNextClose;
        WorldState baseline;
        int generation, revision, savedRevision;
        float nextSave;
        int viewportWidth, viewportHeight;
        string framedScene;
        float fitSize;
        Task saving;
        Vector2 detailsScroll;

        void Awake()
        {
            Application.targetFrameRate = 60;
            address = ServerPreference.Load();
            viewer = new GameObject("Observation camera").AddComponent<Camera>();
            viewer.orthographic = true; viewer.orthographicSize = 5.7f;
            viewer.clearFlags = CameraClearFlags.SolidColor; viewer.backgroundColor = new Color(.39f, .34f, .29f);
            viewer.transform.position = new Vector3(0, 0, -10);
            habitat = new GameObject("Habitat").AddComponent<Habitat>();
            habitat.Load("home");
            if (!Application.isEditor) Application.wantsToQuit += BeforeQuit;
        }

        async void Run(Func<Task> operation)
        {
            if (busy) return;
            busy = true; status = null;
            try { await operation(); }
            catch (Exception ex) { if (this) status = ClientErrors.ForDisplay(ex, "操作未完成，请稍后重试。"); }
            finally { if (this) busy = false; }
        }
        public async Task Connect(string server, string account, string secret, bool rememberAddress = true)
        {
            address = server; email = account;
            api?.Dispose(); api = new WorldApi(address);
            await api.SignIn(email.Trim(), secret); password = "";
            try { await Refresh(); }
            catch { try { await api.SignOut(); } finally { ClearSession(); } throw; }
            signedIn = true;
            FrameViewport();
            if (rememberAddress) PlayerPrefs.SetString(ServerPreference.Key, address);
        }
        async Task Refresh()
        {
            if (signedIn) await Flush();
            var found = await api.Pets();
            var state = await api.World();
            await Restore(found, state);
        }
        async Task Restore(PetInfo[] found, WorldState state)
        {
            ClearResidents();
            baseline = WorldMerge.Copy(state);
            worldConflict = false;
            discardOnNextClose = false;
            pets = found;
            selected = pets.Any(p => p.id == selected) ? selected : pets.FirstOrDefault()?.id;
            scene = state.scene;
            habitat.Load(scene);
            placements.Clear(); problems.Clear(); revision = 0; savedRevision = 0;
            foreach (var p in state.pets ?? Array.Empty<Placement>()) placements[p.pet_id] = p;
            foreach (var p in placements.Values.ToArray()) await Spawn(p);
            nextSave = Time.realtimeSinceStartup + 15f;
        }
        public async Task ResolveConflict(bool merge)
        {
            if (!worldConflict) return;
            var found = await api.Pets();
            var latest = await api.World();
            if (merge)
            {
                latest = WorldMerge.Resolve(baseline, Capture(), latest, new HashSet<string>(found.Select(p => p.id)));
                await api.Save(latest);
            }
            await Restore(found, latest);
            status = merge ? "本机更改已合并到最新的世界。" : "已载入服务器上的世界。";
        }
        async Task Spawn(Placement p)
        {
            int at = generation;
            try
            {
                var manifest = await api.Manifest(p.pet_id);
                if (manifest.pet_id != p.pet_id) throw ClientErrors.ForUser(new FormatException("资源清单与所选宠物不一致，请刷新宠物列表。"));
                var clips = new List<ClipDefinition>();
                foreach (var link in manifest.animations ?? Array.Empty<ClipLink>())
                {
                    var clip = await api.Json<ClipDefinition>("GET", link.metadata_url);
                    clip.Validate(p.pet_id, link);
                    if (clips.Any(c => c.Key == clip.Key)) throw ClientErrors.ForUser(new FormatException("同一朝向的动作有多个生效版本，请在工作室检查发布记录。"));
                    clips.Add(clip);
                }
                if (clips.Count == 0) throw ClientErrors.ForUser(new InvalidOperationException("这只宠物尚无已发布的动作。请先在工作室审核并发布至少一个动作。"));
                if (!clips.Any(c => c.startPose == "standing")) throw ClientErrors.ForUser(new InvalidOperationException("请先在工作室发布一个以站姿开始的动作，再放入这只宠物。"));
                if (!this || generation != at) return;
                var obj = new GameObject(manifest.DisplayName);
                obj.transform.position = habitat.Grid.Restore(new Vector2(p.x, p.y), atPoint =>
                    residents.Values.All(other => ((Vector2)other.transform.position - atPoint).sqrMagnitude >=
                        PetBehaviour.Clearance * PetBehaviour.Clearance));
                var player = obj.AddComponent<PetPlayer>();
                var mind = obj.AddComponent<PetBehaviour>();
                player.Initialize(api, clips);
                player.Message += message => { if (this) status = manifest.DisplayName + " · " + message; };
                residents[p.pet_id] = mind;
                mind.Changed = () => revision++;
                mind.Bind(p, manifest.species, player, habitat, () => residents.Values);
                problems.Remove(p.pet_id);
            }
            catch (Exception e)
            {
                if (this && at == generation)
                {
                    var detail = ClientErrors.ForDisplay(e, "宠物载入失败，请确认动作已发布后重试。");
                    problems[p.pet_id] = detail; status = detail;
                }
            }
        }
        async Task Place()
        {
            var id = selected;
            if (!placements.TryGetValue(id, out var placement))
                placement = new Placement { pet_id = id, direction = "right", y = scene == "home" ? -.75f : 0f };
            await Spawn(placement);
            if (residents.ContainsKey(id)) { placements[id] = placement; revision++; await Flush(); }
        }
        async Task Remove()
        {
            var id = selected;
            if (residents.TryGetValue(id, out var resident)) { resident.Retire(); Destroy(resident.gameObject); }
            residents.Remove(id); placements.Remove(id); problems.Remove(id);
            revision++; await Flush();
        }
        public Task SwitchHabitat() => SwitchHabitat(scene == "home" ? "meadow" : scene == "meadow" ? "orchard" : "home");
        public async Task SwitchHabitat(string destination)
        {
            if (scene == destination) return;
            scene = destination;
            habitat.Load(scene);
            FrameViewport();
            foreach (var p in residents.Values) p.Relocate();
            revision++; await Flush();
        }
        WorldState Capture()
        {
            foreach (var item in residents)
            {
                if (!placements.TryGetValue(item.Key, out var p)) continue;
                Vector2 v = item.Value.transform.position; p.x = v.x; p.y = v.y; p.direction = item.Value.Facing;
                p.routine = item.Value.Routine;
            }
            return new WorldState { scene = scene, pets = placements.Values.ToArray() };
        }
        async Task Flush()
        {
            if (saving != null) await saving;
            if (worldConflict) throw new WorldConflictException();
            int snapshot = revision;
            if (snapshot == savedRevision) return;
            var next = WorldMerge.Copy(Capture());
            var outstanding = api.Save(next); saving = outstanding;
            try { await outstanding; savedRevision = snapshot; baseline = next; discardOnNextClose = false; }
            catch (WorldConflictException)
            {
                worldConflict = true;
                foreach (var resident in residents.Values) resident.enabled = false;
                throw;
            }
            finally { if (saving == outstanding) saving = null; }
        }
        public async Task Disconnect()
        {
            await Flush();
            try { await api.SignOut(); }
            finally { ClearSession(); }
        }
        void ClearResidents()
        {
            generation++; foreach (var p in residents.Values) if (p) { p.Retire(); Destroy(p.gameObject); }
            residents.Clear();
        }
        void ClearSession()
        {
            ClearResidents(); placements.Clear(); problems.Clear(); pets = Array.Empty<PetInfo>();
            selected = null; signedIn = false; api?.Dispose(); api = null;
            password = ""; tracking = false; revision = savedRevision = 0;
            worldConflict = false; baseline = null; discardOnNextClose = false;
            framedScene = null;
            if (viewer) { viewer.rect = new Rect(0, 0, 1, 1); viewer.transform.position = Vector3.back * 10; }
        }
        void OnDestroy() { Application.wantsToQuit -= BeforeQuit; ClearSession(); }

        bool BeforeQuit()
        {
            if (allowQuit || !signedIn || discardOnNextClose) return true;
            if (quitting) return false;
            quitting = true;
            foreach (var resident in residents.Values) resident.enabled = false;
            SaveBeforeExit();
            return false;
        }
        async void SaveBeforeExit()
        {
            try
            {
                await Task.Yield();
                await Flush();
                allowQuit = true;
                Application.Quit();
            }
            catch (Exception e)
            {
                quitting = false; discardOnNextClose = true;
                if (!worldConflict) foreach (var resident in residents.Values) resident.enabled = true;
                status = ClientErrors.ForDisplay(e, "世界保存失败。") + " 可先处理并保存，或再次关闭窗口放弃未保存的更改。";
            }
        }

        void FrameViewport()
        {
            if (!viewer || habitat.Width == 0) return;
            viewportWidth = Screen.width; viewportHeight = Screen.height; framedScene = scene;
            float left = PanelWidth / Mathf.Max(1, viewportWidth);
            viewer.rect = new Rect(left, 0, 1 - left, 1);
            float aspect = Mathf.Max(.1f, (viewportWidth - PanelWidth) / Mathf.Max(1, viewportHeight));
            fitSize = Mathf.Max(habitat.Height * .5f, habitat.Width * .5f / aspect);
            // Frame the doorway through the litter tray, with the whole house one zoom-out away.
            viewer.orthographicSize = scene == "home" ? Mathf.Max(5.3f, 9.6f / aspect) : Mathf.Min(fitSize, 5.7f);
            viewer.backgroundColor = scene == "home" ? new Color(.39f, .34f, .29f) : new Color(.49f, .61f, .43f);
            viewer.transform.position = new Vector3(scene == "home" ? -.6f : 0, 0, -10);
        }
        void Update()
        {
            if (!signedIn || busy || worldConflict || quitting) return;
            if (framedScene != scene || viewportWidth != Screen.width || viewportHeight != Screen.height) FrameViewport();
            if (Time.realtimeSinceStartup > nextSave)
            {
                nextSave = Time.realtimeSinceStartup + 15;
                if (saving == null && savedRevision != revision) SaveInBackground();
            }
            bool hasPet = selected != null && residents.TryGetValue(selected, out _);
            Vector3 p = viewer.transform.position;
            if (tracking && hasPet)
                p = Vector3.Lerp(p, residents[selected].transform.position + Vector3.back * 10, 1 - Mathf.Exp(-4 * Time.deltaTime));
            float dx = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            float dy = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
            if (dx != 0 || dy != 0) { tracking = false; p += new Vector3(dx, dy, 0) * (5 * Time.deltaTime); }
            if (Input.mousePosition.x > PanelWidth)
            {
                viewer.orthographicSize = Mathf.Clamp(viewer.orthographicSize - Input.mouseScrollDelta.y * .35f, 2, Mathf.Max(8, fitSize));
                if (Input.GetMouseButtonDown(1) && hasPet &&
                    !residents[selected].Go(viewer.ScreenToWorldPoint(Input.mousePosition), false))
                    status = "宠物无法走到这里。请换一个可到达的位置，或在工作室发布相应朝向的行走动作。";
                if (Input.GetMouseButtonDown(0))
                {
                    Vector2 mouse = viewer.ScreenToWorldPoint(Input.mousePosition);
                    foreach (var pet in residents.Values)
                    {
                        var renderer = pet.GetComponent<SpriteRenderer>();
                        if (renderer.enabled && renderer.bounds.Contains(new Vector3(mouse.x, mouse.y, 0))) { selected = pet.Id; break; }
                    }
                }
            }
            float panX = habitat.Width * .5f, panY = habitat.Height * .5f;
            if (scene == "home")
            {
                panX = Mathf.Max(0, panX - viewer.orthographicSize * viewer.aspect);
                panY = Mathf.Max(0, panY - viewer.orthographicSize);
            }
            viewer.transform.position = new Vector3(Mathf.Clamp(p.x, -panX, panX), Mathf.Clamp(p.y, -panY, panY), -10);
        }
        async void SaveInBackground()
        {
            try { await Flush(); }
            catch (Exception e)
            {
                if (signedIn && this) status = ClientErrors.ForDisplay(e, "世界保存失败，请确认服务可用后重试。");
            }
        }
    }
}
