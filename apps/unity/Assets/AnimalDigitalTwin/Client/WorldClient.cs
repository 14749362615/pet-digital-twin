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
        bool signedIn, busy, worldConflict;
        bool quitting, allowQuit, discardOnNextClose;
        WorldState baseline;
        int generation, revision, savedRevision;
        float nextSave;
        float saveScalePreferencesAt = -1f;
        string scalePreferencePrefix;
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
            scalePreferencePrefix = "pet-display-scale/" + new Uri(address.Trim()).GetLeftPart(UriPartial.Authority) + "/";
            await api.SignIn(email.Trim(), secret); password = "";
            try { await Refresh(); }
            catch { try { await api.SignOut(); } finally { ClearSession(); } throw; }
            signedIn = true;
            ResetObservationCamera();
            if (rememberAddress) PlayerPrefs.SetString(ServerPreference.Key, address);
        }
        void OpenModelingStudio(string petId)
        {
            Application.OpenURL(new Uri(api.Origin, "/#/pet/" + Uri.EscapeDataString(petId) + "/model").AbsoluteUri);
        }

        void OpenStudioRegistration()
        {
            try
            {
                using (var server = new WorldApi(address))
                    Application.OpenURL(new Uri(server.Origin, "/#/register").AbsoluteUri);
            }
            catch (ArgumentException ex) { status = ClientErrors.ForDisplay(ex, "请先填写有效的服务地址。"); }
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
            if ((selected == null || !residents.ContainsKey(selected)) && residents.Count > 0)
                selected = pets.FirstOrDefault(p => residents.ContainsKey(p.id))?.id ?? residents.Keys.First();
            if (signedIn) ResetObservationCamera();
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
                player.Initialize(api, clips, manifest.species);
                player.Message += message => { if (this) status = manifest.DisplayName + " · " + message; };
                residents[p.pet_id] = mind;
                mind.Changed = () => revision++;
                mind.Bind(p, manifest.species, player, habitat, () => residents.Values);
                mind.SetDisplayScale(PlayerPrefs.GetFloat(scalePreferencePrefix + mind.Id, player.DisplayScale));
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
            foreach (var p in residents.Values) p.Relocate();
            ResetObservationCamera();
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
            ResetPetPhotoForm();
            SaveScalePreferences();
            ClearResidents(); placements.Clear(); problems.Clear(); pets = Array.Empty<PetInfo>();
            selected = null; signedIn = false; api?.Dispose(); api = null;
            password = ""; revision = savedRevision = 0;
            worldConflict = false; baseline = null; discardOnNextClose = false;
            framing.Reset();
            if (viewer) { viewer.rect = new Rect(0, 0, 1, 1); viewer.ResetAspect(); viewer.transform.position = Vector3.back * 10; viewer.orthographicSize = 5.7f; }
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

        void Update()
        {
            if (saveScalePreferencesAt >= 0 && Time.unscaledTime >= saveScalePreferencesAt) SaveScalePreferences();
            if (!signedIn || busy || worldConflict || quitting) return;
            if (Time.realtimeSinceStartup > nextSave)
            {
                nextSave = Time.realtimeSinceStartup + 15;
                if (saving == null && savedRevision != revision) SaveInBackground();
            }
            HandleObservationInput();
        }

        internal float GetPetScale(PetBehaviour pet) => pet.ObservationScale;

        internal void SetPetScale(PetBehaviour pet, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            float scale = Mathf.Round(Mathf.Clamp(value, PetPlayer.MinDisplayScale, PetPlayer.MaxDisplayScale) * 100f) / 100f;
            if (Mathf.Approximately(pet.ObservationScale, scale)) return;
            pet.SetDisplayScale(scale);
            string key = scalePreferencePrefix + pet.Id;
            if (Mathf.Approximately(scale, PetPlayer.ScaleForSpecies(pet.Routine.species))) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetFloat(key, scale);
            saveScalePreferencesAt = Time.unscaledTime + .4f;
        }

        internal void ResetPetScale(PetBehaviour pet) => SetPetScale(pet, PetPlayer.ScaleForSpecies(pet.Routine.species));

        void SaveScalePreferences()
        {
            if (saveScalePreferencesAt < 0) return;
            PlayerPrefs.Save();
            saveScalePreferencesAt = -1f;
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
