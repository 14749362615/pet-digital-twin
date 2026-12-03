using System;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class PetBehaviour
    {
        float shownSince, nextGesture;
        int groomingPass;
        SpriteRenderer companionArt, doorPet;
        Transform doorwayStage;
        float poseStretch = 1;
        float BodyMultiplier => ObservationScale / AtlasScale;
        bool outside, releasedEntry;
        static readonly Vector2 ExitOffset = new Vector2(-1.05f, .65f);

        void StartPresentation(string id)
        {
            shownSince = Time.unscaledTime; nextGesture = shownSince + 2.5f; groomingPass = 0;
            if (id == "door_wait" || id == "outing" || id == "return_home") EnsureDoorSprites();
            // Reopening during an outing resumes the absence, without replaying the departure.
            if (id == "outing" && Now - Routine.startedUtc > 3) shownSince -= 3;
            outside = id == "outing"; releasedEntry = false;
            AnimateActivity();
        }

        void ResetPresentation()
        {
            SetPoseStretch(1); transform.localRotation = Quaternion.identity;
            if (companionArt) companionArt.enabled = false;
            if (doorPet) doorPet.enabled = false;
            if (sprite) sprite.enabled = true;
            outside = false;
        }

        void SetPoseStretch(float stretch)
        {
            poseStretch = stretch;
            float scale = BodyMultiplier;
            transform.localScale = new Vector3(scale, scale * stretch, 1);
        }

        void ResizePresentation()
        {
            SetPoseStretch(poseStretch);
            if (!doorwayStage) return;
            // Door positions and the human stay in scene units. Only the crossing pet
            // takes the same relative scale as its normal renderer.
            float scale = BodyMultiplier;
            doorwayStage.localScale = new Vector3(1 / scale, 1 / scale, 1);
            doorPet.transform.localScale = new Vector3(scale, scale, 1);
        }

        void AnimateActivity()
        {
            string id = Routine.current;
            float t = Time.unscaledTime - shownSince;
            float wave = (1f - Mathf.Cos(t * 3.8f)) * .5f;
            float sign = Facing == "left" ? 1 : -1;
            float angle = 0, stretch = 1;
            string action = Player.Current?.actionId;
            if (id == "door_wait" || id == "outing" || id == "return_home")
            {
                DoorFrame(id, t);
                if (id == "return_home" && t > 1.8f && Player.Moving && Player.Settled)
                    Player.Request(Player.Match("idle", Facing), 1, false);
                return;
            }

            // Small anchored motions supplement missing gestures, using the approved
            // sprite throughout. A published eating/drinking/grooming clip takes precedence.
            if ((id == "eat" || id == "drink") && action != id)
            { angle = sign * (4 + (id == "drink" ? 2 : 4) * wave); stretch -= .035f * wave; }
            else if (id == "sleep" && action != "sleep") stretch += .012f * Mathf.Sin(t * 1.2f);
            else if (id == "groom" && action != "lick_paw" && action != "wash_face" && action != "groom")
                angle = sign * (2 + 3 * wave);
            else if (id == "scratch" || id == "litter") { angle = sign * 2.5f * wave; stretch -= .018f * wave; }
            else if (id == "play" && action == "idle") { angle = sign * 3 * Mathf.Sin(t * 2); stretch += .025f * wave; }
            transform.localRotation = Quaternion.Euler(0, 0, angle);
            SetPoseStretch(stretch);
            if (Time.unscaledTime < nextGesture || !Player.Settled) return;
            if (id == "groom")
            {
                var wanted = groomingPass % 2 == 0 && Routine.species == "cat" ? "wash_face" :
                    Routine.species == "cat" ? "lick_paw" : "groom";
                var clip = Player.Match(wanted, Facing) ?? approach?.Pose;
                if (clip != null && PoseRouter.Find(Player.Current, "standing", clip, Player.Library) != null &&
                    (clip != Player.Current || Player.Finished)) Player.Request(clip, 1, false);
                groomingPass++; nextGesture = Time.unscaledTime + Mathf.Max(3.5f, clip?.Seconds ?? 0);
            }
            else if (id == "explore" || id == "play")
            {
                nextGesture = Time.unscaledTime + (id == "play" ? 5 : 9);
                if (id == "explore")
                {
                    var path = Roam(Directions());
                    if (path.Count > 0) SetTravel(path);
                }
                else if (approach?.Pose != null && Player.Finished) Player.Request(approach.Pose, 1, false);
            }
            else if ((id == "eat" || id == "drink" || id == "litter" || id == "scratch") &&
                Player.Finished && approach?.Pose != null && approach.Pose.loopMode != "transition")
            {
                nextGesture = Time.unscaledTime + .7f;
                Player.Request(approach.Pose, 1, false);
            }
        }

        void EnsureDoorSprites()
        {
            if (companionArt) return;
            doorwayStage = new GameObject("玄关").transform;
            doorwayStage.SetParent(transform, false);
            var human = new GameObject("模拟家庭成员");
            human.transform.SetParent(doorwayStage, false);
            companionArt = human.AddComponent<SpriteRenderer>();
            companionArt.sprite = HouseholdSprite(); companionArt.enabled = false;
            var dog = new GameObject("出入玄关的宠物");
            dog.transform.SetParent(doorwayStage, false);
            doorPet = dog.AddComponent<SpriteRenderer>(); doorPet.enabled = false;
            ResizePresentation();
        }

        void DoorFrame(string id, float elapsed)
        {
            if (!companionArt) return;
            const float seconds = 1.8f;
            float progress = Mathf.Clamp01(elapsed / seconds);
            float away = id == "outing" ? progress : id == "return_home" ? 1 - progress : 0;
            if (id == "door_wait")
            {
                companionArt.enabled = true;
                companionArt.transform.localPosition = new Vector2(.60f + (1 - progress) * 1.2f,
                    .05f + Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 4)) * .04f);
                companionArt.sortingOrder = sprite.sortingOrder - 1;
                return;
            }
            bool crossing = progress < 1;
            sprite.enabled = id == "return_home" && !crossing;
            doorPet.enabled = crossing;
            companionArt.enabled = crossing;
            if (crossing)
            {
                doorPet.sprite = sprite.sprite;
                doorPet.transform.localPosition = ExitOffset * away;
                doorPet.sortingOrder = Habitat.Order(doorPet.transform.position.y) + 1;
                companionArt.transform.localPosition = ExitOffset * away + new Vector2(.58f,
                    .08f + Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 5)) * .045f);
                companionArt.sortingOrder = Habitat.Order(companionArt.transform.position.y);
            }
            else if (id == "outing" && !releasedEntry)
            { map.Release(Id); releasedEntry = true; }
        }

        static Sprite HouseholdSprite()
        {
            // Original walking companion, drawn on the same low-resolution grid as the room.
            string[] pixels = {
                "    hhhh   ", "   hhhhh   ", "   hsshs   ", "   hsss    ", "    ss     ",
                "  ccccc    ", " cccllcc   ", " ccccllc   ", " sccccls   ", " sccccls   ",
                "  ccccc    ", "   pppp    ", "   pp pp   ", "   pp  p   ", "   pp  pp  ",
                "   bb  bb  ", "  bbb  bbb "
            };
            var texture = new Texture2D(11, pixels.Length, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var data = new Color32[texture.width * texture.height];
            for (int y = 0; y < pixels.Length; y++)
            for (int x = 0; x < pixels[y].Length; x++)
            {
                Color32 color;
                switch (pixels[y][x])
                {
                    case 'h': color = new Color32(91, 66, 53, 255); break;
                    case 's': color = new Color32(226, 185, 144, 255); break;
                    case 'c': color = new Color32(87, 127, 113, 255); break;
                    case 'l': color = new Color32(125, 158, 128, 255); break;
                    case 'p': color = new Color32(76, 81, 87, 255); break;
                    case 'b': color = new Color32(88, 66, 53, 255); break;
                    default: continue;
                }
                data[(pixels.Length - 1 - y) * texture.width + x] = color;
            }
            texture.SetPixels32(data); texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, 0), 11,
                0, SpriteMeshType.FullRect);
        }
    }
}
