using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class WorldClient
    {
        enum CameraMode { Pets, Overview, Manual }
        readonly HabitatCameraFraming framing = new HabitatCameraFraming();
        readonly List<PetCameraTarget> cameraTargets = new List<PetCameraTarget>();
        sealed class BodyInCamera
        {
            readonly Rect unitFootprint;
            float measuredScale;
            public BodyInCamera(PetBehaviour actor)
            {
                unitFootprint = HabitatCameraFraming.StableFootprint(actor.Player.Library, 1);
                measuredScale = actor.ObservationScale;
            }
            public Rect AtScale(float scale, out bool grew)
            {
                grew = scale > measuredScale;
                measuredScale = scale;
                return new Rect(unitFootprint.position * scale, unitFootprint.size * scale);
            }
        }
        readonly ConditionalWeakTable<PetBehaviour, BodyInCamera> cameraBodies =
            new ConditionalWeakTable<PetBehaviour, BodyInCamera>();
        CameraMode cameraMode;
        float focusUntil;
        public string CameraAnchorId { get; private set; }
        public int FramedPetCount { get; private set; }
        public bool CameraIsManual => cameraMode == CameraMode.Manual;
        public bool CameraIsOverview => cameraMode == CameraMode.Overview ||
            (cameraMode == CameraMode.Pets && CameraAnchorId == null);
        public bool CameraTracksSelected => cameraMode == CameraMode.Pets && selected != null && selected == CameraAnchorId;

        public void FocusPet(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            selected = id;
            if (!residents.ContainsKey(id)) return;
            cameraMode = CameraMode.Pets;
            focusUntil = Time.unscaledTime + 1.25f;
            framing.Reset();
        }

        public void ReturnToPets()
        {
            cameraMode = CameraMode.Pets;
            focusUntil = 0;
            framing.Reset();
        }

        public void ShowWholeHabitat()
        {
            cameraMode = CameraMode.Overview;
            focusUntil = 0;
        }

        void ResetObservationCamera()
        {
            ReturnToPets();
            viewer.backgroundColor = scene == "home" ? new Color(.39f, .34f, .29f) : new Color(.49f, .61f, .43f);
            PositionCamera(true);
        }

        void LateUpdate()
        {
            if (signedIn && !busy && !quitting) PositionCamera(false);
        }

        void PositionCamera(bool snap)
        {
            Rect viewport = CameraViewportPixels;
            if (!viewer || viewport.width < 1 || viewport.height < 1) return;
            if (viewer.pixelRect != viewport) viewer.pixelRect = viewport;
            float aspect = viewport.width / viewport.height;
            if (!Mathf.Approximately(viewer.aspect, aspect)) viewer.aspect = aspect;
            var map = new Vector2(habitat.Width, habitat.Height);
            float overview = HabitatCameraFraming.OverviewSize(map, aspect);
            Vector2 center = viewer.transform.position;
            float size = viewer.orthographicSize;
            bool wasFollowing = CameraAnchorId != null;
            CameraAnchorId = null; FramedPetCount = 0;
            if (cameraMode == CameraMode.Pets)
            {
                cameraTargets.Clear();
                foreach (var item in residents)
                {
                    var actor = item.Value;
                    if (!actor) continue;
                    if (!cameraBodies.TryGetValue(actor, out var body))
                    {
                        body = new BodyInCamera(actor);
                        cameraBodies.Add(actor, body);
                    }
                    var footprint = body.AtScale(actor.ObservationScale, out bool grew);
                    // Keep an instant increase made by the slider visible in the same camera update.
                    snap |= wasFollowing && grew && item.Key == selected;
                    cameraTargets.Add(new PetCameraTarget(item.Key, actor.ObservationPosition, footprint, actor.AwayFromHabitat));
                }
                var shot = framing.Frame(cameraTargets, selected, Time.unscaledTime < focusUntil, viewport.size, map);
                center = shot.Center; size = shot.HalfHeight;
                CameraAnchorId = shot.Anchor; FramedPetCount = shot.Count;
            }
            else if (cameraMode == CameraMode.Overview) { center = Vector2.zero; size = overview; }
            else size = Mathf.Min(size, overview);

            float blend = snap ? 1 : 1 - Mathf.Exp(-6f * Time.unscaledDeltaTime);
            size = Mathf.Lerp(viewer.orthographicSize, size, blend);
            center = Vector2.Lerp(viewer.transform.position, center, blend);
            if (cameraMode != CameraMode.Pets)
                center = HabitatCameraFraming.ClampCenter(center, map, size, aspect);
            viewer.orthographicSize = size;
            viewer.transform.position = new Vector3(center.x, center.y, -10);
        }

        void HandleObservationInput()
        {
            if (HudIsModal) return;
            float dx = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0) -
                (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            float dy = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) -
                (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
            var pointer = (Vector2)Input.mousePosition;
            bool mapInput = CameraViewportPixels.Contains(pointer) && !PointerOverHabitatUI(pointer);
            float wheel = mapInput ? Input.mouseScrollDelta.y : 0;
            if (dx != 0 || dy != 0 || wheel != 0)
            {
                cameraMode = CameraMode.Manual;
                var viewport = CameraViewportPixels;
                if (viewport.height < 1) return;
                float overview = HabitatCameraFraming.OverviewSize(new Vector2(habitat.Width, habitat.Height), viewport.width / viewport.height);
                viewer.orthographicSize = Mathf.Clamp(viewer.orthographicSize * Mathf.Pow(.87f, wheel), 1, overview);
                var pan = Vector2.ClampMagnitude(new Vector2(dx, dy), 1) * (viewer.orthographicSize * 1.6f * Time.unscaledDeltaTime);
                viewer.transform.position += new Vector3(pan.x, pan.y, 0);
            }
            if (!mapInput) return;
            if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
            Vector2 world = viewer.ScreenToWorldPoint(pointer);
            if (Input.GetMouseButtonDown(1) && selected != null && residents.TryGetValue(selected, out var actor) &&
                !actor.Go(world, false))
                status = "宠物无法走到这里。请换一个可到达的位置，或在工作室发布相应朝向的行走动作。";
            if (Input.GetMouseButtonDown(0))
            {
                PetBehaviour hit = null;
                int topOrder = int.MinValue;
                foreach (var pet in residents.Values)
                {
                    var rendered = pet.VisibleSprite;
                    if (!rendered || !rendered.sprite || rendered.sortingOrder < topOrder ||
                        !rendered.bounds.Contains(new Vector3(world.x, world.y, rendered.bounds.center.z))) continue;
                    hit = pet; topOrder = rendered.sortingOrder;
                }
                if (hit) FocusPet(hit.Id);
            }
        }
    }
}
