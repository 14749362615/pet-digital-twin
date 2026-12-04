using System;
using System.Globalization;
using UnityEngine;
using static AnimalTwin.ObservationArt;

namespace AnimalTwin
{
    public sealed partial class WorldClient
    {
        GUIStyle titleText, sectionText, itemName, secondaryText, readingText, centerText, primaryText, miniText, clockText, editField;
        HabitatPortraits portraits;
        Vector2 loginScroll;
        bool showMore;
        int firstCard;
        string lastCardSelection, lastClock, clockDigits;
        Rect drawnNotice;
        int scaleDrag;
        PetBehaviour scaleSubject;

        const float DockHeight = 88;
        bool NarrowHud => Screen.width < 620;
        float FooterHeight => NarrowHud ? 116 : DockHeight;
        Rect CameraViewportPixels => signedIn
            ? new Rect(0, FooterHeight, Screen.width, Mathf.Max(1, Screen.height - FooterHeight))
            : new Rect(0, 0, Screen.width, Screen.height);
        bool HudIsModal => !signedIn || showMore || showPetForm || worldConflict;
        Rect ClockRect => new Rect(Screen.width - 171, 14, 155, 42);
        Rect ScalePanel
        {
            get
            {
                float width = Mathf.Min(288, Screen.width - 24);
                return new Rect(Screen.width - 16 - width, ClockRect.yMax + 8, width, 90);
            }
        }
        Rect MoreRect => new Rect(Screen.width - Mathf.Min(435, Screen.width - 20) - 10, 10,
            Mathf.Min(435, Screen.width - 20), Mathf.Max(42, Screen.height - 20));
        bool PointerOverHabitatUI(Vector2 screenPoint)
        {
            if (HudIsModal) return true;
            var p = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
            return scaleDrag != 0 || p.y >= Screen.height - FooterHeight || ClockRect.Contains(p) || ScalePanel.Contains(p) ||
                (!string.IsNullOrEmpty(status) && drawnNotice.Contains(p));
        }

        void OnApplicationFocus(bool focus)
        {
            if (focus) HabitatLocalClock.Invalidate();
            else scaleSubject = null;
        }
        static GUIStyle TextStyle(Font font, int size, Color color, bool bold = false,
                                  TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var style = new GUIStyle {
                font = font, fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = anchor, clipping = TextClipping.Clip, wordWrap = wrap, richText = false
            };
            style.normal.textColor = color;
            return style;
        }
        void Styles()
        {
            if (titleText != null) return;
            var font = Resources.Load<Font>("Fonts/NotoSansCJKsc-Regular");
            if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei",
                "Noto Sans CJK SC", "Source Han Sans SC", "PingFang SC", "SimHei" }, 16);
            titleText = TextStyle(font, 25, Ink, true);
            sectionText = TextStyle(font, 16, Ink, true);
            itemName = TextStyle(font, 16, Ink, true);
            secondaryText = TextStyle(font, 13, Muted);
            miniText = TextStyle(font, 12, Muted, false, TextAnchor.MiddleCenter);
            readingText = TextStyle(font, 14, Ink, false, TextAnchor.MiddleLeft, true);
            centerText = TextStyle(font, 14, Ink, false, TextAnchor.MiddleCenter);
            primaryText = TextStyle(font, 14, White, true, TextAnchor.MiddleCenter);
            clockText = TextStyle(font, 19, White, true, TextAnchor.MiddleCenter);
            editField = new GUIStyle(GUI.skin.textField) {
                font = font, fontSize = 16, padding = new RectOffset(9, 9, 4, 4),
                margin = new RectOffset(0, 0, 0, 0), alignment = TextAnchor.MiddleLeft
            };
            foreach (var state in new[] { editField.normal, editField.focused, editField.active, editField.hover })
            { state.background = Texture2D.whiteTexture; state.textColor = Ink; }
        }

        static bool Hit(Rect r) => GUI.Button(r, GUIContent.none, GUIStyle.none);
        bool ActionButton(Rect r, string caption, bool primary = false, Mark? icon = null)
        {
            bool over = GUI.enabled && r.Contains(Event.current.mousePosition);
            Color fill = primary ? Leaf : over ? Sage : White;
            if (!GUI.enabled) fill = new Color32(228, 226, 215, 255);
            Surface(r, fill, primary ? Leaf : Line, 7);
            var fg = primary && GUI.enabled ? White : Ink;
            GUIStyle style = primary && GUI.enabled ? primaryText : centerText;
            if (icon.HasValue)
            {
                float textWidth = string.IsNullOrEmpty(caption) ? 0 : style.CalcSize(new GUIContent(caption)).x;
                float pad = (r.width - 18 - (textWidth > 0 ? 7 + textWidth : 0)) / 2;
                Icon(icon.Value, new Rect(r.x + pad, r.center.y - 9, 18, 18), fg);
                if (textWidth > 0) GUI.Label(new Rect(r.x + pad + 25, r.y, textWidth + 1, r.height), caption, style);
            }
            else GUI.Label(r, caption, style);
            return Hit(r);
        }
        bool RowButton(string caption, bool primary = false)
        {
            var r = GUILayoutUtility.GetRect(40, 35, GUILayout.ExpandWidth(true));
            return ActionButton(r, caption, primary);
        }
        void Heading(string value) { GUILayout.Space(12); GUILayout.Label(value, sectionText, GUILayout.Height(26)); }
        void Read(string value) { if (!string.IsNullOrEmpty(value)) GUILayout.Label(value, readingText); }

        void OnGUI()
        {
            Styles();
            if (!signedIn)
            {
                EndScaleDrag();
                if (portraits) portraits.Bind(null, 0);
                showMore = false; firstCard = 0; lastCardSelection = null;
                DrawClock(); DrawSignIn();
                return;
            }
            if (!portraits) portraits = gameObject.AddComponent<HabitatPortraits>();
            portraits.Bind(api, generation);
            if (showMore && !showPetForm && !worldConflict && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            { showMore = false; Event.current.Use(); }
            bool modal = showPetForm || showMore || worldConflict;
            GUI.enabled = !modal && !busy;
            DrawDock();
            if (!modal) DrawScalePanel();
            else EndScaleDrag();
            GUI.enabled = true;
            DrawClock();
            if (!modal) DrawNotice();
            if (worldConflict) DrawConflict();
            else if (showPetForm) DrawPetPhotoForm();
            else if (showMore) DrawMore();
        }

        void DrawClock()
        {
            Rect r = ClockRect;
            Box(new Rect(r.x, r.y + 2, r.width, r.height), new Color(0, 0, 0, .17f), 12);
            Surface(r, new Color32(42, 54, 43, 248), new Color32(141, 148, 125, 255), 12);
            Icon(Mark.Clock, new Rect(r.x + 12, r.center.y - 10, 20, 20), new Color32(230, 211, 155, 255));
            string current = HabitatLocalClock.Caption;
            if (current != lastClock) { lastClock = current; clockDigits = current.Substring(current.Length - 5); }
            var prior = secondaryText.normal.textColor;
            secondaryText.normal.textColor = new Color32(227, 232, 211, 255);
            GUI.Label(new Rect(r.x + 39, r.y, 51, r.height), "本地时间", secondaryText);
            secondaryText.normal.textColor = prior;
            GUI.Label(new Rect(r.x + 90, r.y, 58, r.height), clockDigits, clockText);
        }

        void EndScaleDrag()
        {
            if (scaleDrag != 0 && GUIUtility.hotControl == scaleDrag) GUIUtility.hotControl = 0;
            scaleDrag = 0;
            scaleSubject = null;
        }

        void DrawScalePanel()
        {
            Rect r = ScalePanel;
            var pet = selected == null ? null : Array.Find(pets, p => p.id == selected);
            PetBehaviour actor = null;
            if (pet != null) residents.TryGetValue(pet.id, out actor);
            if (scaleDrag != 0 && (!GUI.enabled || !scaleSubject || scaleSubject != actor || GUIUtility.hotControl != scaleDrag))
                EndScaleDrag();
            Surface(r, Paper, Line, 9);
            GUI.Label(new Rect(r.x + 13, r.y + 3, 62, 28), "体型倍率", secondaryText);
            GUI.Label(new Rect(r.x + 80, r.y + 3, Mathf.Max(1, r.width - 160), 28), pet?.DisplayName ?? "", itemName);
            if (!actor)
            {
                GUI.Label(new Rect(r.x + 13, r.y + 35, r.width - 26, 28),
                    pet == null ? "请选择已入住的宠物" : "这只宠物入住后可调节", secondaryText);
                return;
            }
            const float min = PetPlayer.MinDisplayScale, max = PetPlayer.MaxDisplayScale;
            float left = r.x + 16, right = r.xMax - 16, trackY = r.y + 44;
            Rect touch = new Rect(r.x + 5, trackY - 14, r.width - 10, 28);
            int id = GUIUtility.GetControlID(0x50455453, FocusType.Passive, touch);
            var e = Event.current;
            var type = e.GetTypeForControl(id);
            if (GUI.enabled && type == EventType.MouseDown && e.button == 0 && touch.Contains(e.mousePosition))
            {
                GUIUtility.hotControl = scaleDrag = id;
                scaleSubject = actor;
            }
            if (scaleDrag == id && (type == EventType.MouseDown || type == EventType.MouseDrag || type == EventType.MouseUp))
            {
                float raw = Mathf.Lerp(min, max, Mathf.InverseLerp(left, right, e.mousePosition.x));
                float snapped = Mathf.RoundToInt(raw * 100) / 100f;
                if (!Mathf.Approximately(GetPetScale(actor), snapped)) SetPetScale(actor, snapped);
                if (type == EventType.MouseUp) EndScaleDrag();
                e.Use();
            }
            float value = GetPetScale(actor);
            GUI.Label(new Rect(r.xMax - 76, r.y + 3, 68, 28), value.ToString("0.00", CultureInfo.InvariantCulture) + " 倍", centerText);
            float knob = Mathf.Lerp(left, right, Mathf.InverseLerp(min, max, value));
            Box(new Rect(left, trackY - 2, right - left, 4), Line, 2);
            Box(new Rect(left, trackY - 2, knob - left, 4), Leaf, 2);
            Surface(new Rect(knob - 8, trackY - 8, 16, 16), scaleDrag == id ? Sage : White, Leaf, 8);
            float rowY = r.y + 58;
            GUI.Label(new Rect(r.x + 4, rowY, 39, 26), min.ToString("0.00", CultureInfo.InvariantCulture), miniText);
            GUI.Label(new Rect(r.xMax - 43, rowY, 39, 26), max.ToString("0.00", CultureInfo.InvariantCulture), miniText);
            float middleWidth = Mathf.Min(76, (r.width - 92) * .39f);
            var reset = new Rect(r.center.x - middleWidth / 2, rowY, middleWidth, 26);
            var minus = Rect.MinMaxRect(r.x + 45, rowY, reset.xMin - 5, rowY + 26);
            var plus = Rect.MinMaxRect(reset.xMax + 5, rowY, r.xMax - 45, rowY + 26);
            int ticks = Mathf.RoundToInt(value * 100);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ticks > Mathf.RoundToInt(min * 100);
            if (ActionButton(minus, "−0.01")) SetPetScale(actor, (ticks - 1) / 100f);
            GUI.enabled = enabled;
            if (ActionButton(reset, "恢复默认")) ResetPetScale(actor);
            GUI.enabled = enabled && ticks < Mathf.RoundToInt(max * 100);
            if (ActionButton(plus, "+0.01")) SetPetScale(actor, (ticks + 1) / 100f);
            GUI.enabled = enabled;
        }

        void DrawDock()
        {
            float w = Screen.width, top = Screen.height - FooterHeight;
            Box(new Rect(0, top, w, FooterHeight), Paper);
            Box(new Rect(0, top, w, 1), new Color32(127, 127, 104, 255));
            bool narrow = NarrowHud;
            float pad = narrow ? 8 : Mathf.Clamp(w * .016f, 12, 28);
            float navWidth = Mathf.Min(w - pad * 2, narrow ? 366 : 392);
            float navX = w - pad - navWidth;
            float navY = narrow ? top + 72 : top + 24;
            float navHeight = narrow ? 36 : 40;
            float btnWidth = (navWidth - 18) * .267f;
            if (ActionButton(new Rect(navX, navY, btnWidth, navHeight), "添加宠物", true))
            { OpenAddPetDialog(); GUIUtility.ExitGUI(); }
            navX += btnWidth + 6;
            if (ActionButton(new Rect(navX, navY, btnWidth, navHeight), "查看全屋", CameraIsOverview,
                btnWidth >= 86 ? (Mark?)Mark.Overview : null)) ShowWholeHabitat();
            bool available = GUI.enabled;
            GUI.enabled = available && residents.Count > 0;
            if (ActionButton(new Rect(navX + btnWidth + 6, navY, btnWidth, navHeight), "回到宠物", false,
                btnWidth >= 86 ? (Mark?)Mark.Return : null)) ReturnToPets();
            GUI.enabled = available;
            if (ActionButton(new Rect(navX + 2 * btnWidth + 12, navY, navWidth - 3 * btnWidth - 18, navHeight), "更多", false, Mark.More))
            { OpenMore(); }
            float left = pad;
            if (w >= 890)
            {
                Icon(Mark.House, new Rect(left, top + 30, 24, 24), Leaf);
                GUI.Label(new Rect(left + 36, top + 18, 95, 27), HabitatLabels.Scene(scene), itemName);
                GUI.Label(new Rect(left + 36, top + 46, 102, 18), "已入住 " + residents.Count + " 只", secondaryText);
                Box(new Rect(left + 138, top + 19, 1, 50), Line);
                left += 156;
            }
            float right = narrow ? w - pad : w - pad - navWidth - 14;
            DrawPetStrip(new Rect(left, narrow ? top + 8 : top + 13, Mathf.Max(1, right - left), narrow ? 56 : 62));
        }

        void DrawPetStrip(Rect r)
        {
            if (pets.Length == 0)
            {
                GUI.Label(r, "上传照片，添加你的第一只宠物。", readingText);
                return;
            }
            int count = Mathf.Max(1, Mathf.FloorToInt((r.width + 8) / 163));
            bool pages = count < pets.Length;
            float arrows = pages ? 50 : 0;
            if (pages) count = Mathf.Max(1, Mathf.FloorToInt((r.width - arrows + 8) / 163));
            count = Mathf.Min(count, pets.Length);
            int last = pets.Length - count;
            if (selected != lastCardSelection)
            {
                int at = Array.FindIndex(pets, p => p.id == selected);
                if (at >= 0 && (at < firstCard || at >= firstCard + count)) firstCard = Mathf.Clamp(at, 0, last);
                lastCardSelection = selected;
            }
            firstCard = Mathf.Clamp(firstCard, 0, last);
            if (pages)
            {
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && firstCard > 0;
                if (ActionButton(new Rect(r.x, r.center.y - 18, 21, 36), "", false, Mark.Left)) firstCard = Mathf.Max(0, firstCard - count);
                GUI.enabled = enabled && firstCard < last;
                if (ActionButton(new Rect(r.xMax - 21, r.center.y - 18, 21, 36), "", false, Mark.Right)) firstCard = Mathf.Min(last, firstCard + count);
                GUI.enabled = enabled;
            }
            float width = Mathf.Min(212, (r.width - arrows - (count - 1) * 8) / count);
            float x = r.x + (pages ? 25 : 0);
            for (int i = 0; i < count; i++)
                DrawPetCard(new Rect(x + i * (width + 8), r.y, width, r.height), pets[firstCard + i]);
        }

        void DrawPetCard(Rect r, PetInfo pet)
        {
            bool active = selected == pet.id;
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            Surface(r, active ? Sage : hover ? new Color32(242, 244, 230, 255) : White, active ? Leaf : Line, 9);
            if (active) Box(new Rect(r.x + 1, r.y + 12, 3, r.height - 24), Leaf, 1.5f);
            residents.TryGetValue(pet.id, out var actor);
            float side = Mathf.Min(46, r.height - 14);
            Rect thumb = new Rect(r.x + 9, r.center.y - side / 2, side, side);
            DrawPortrait(thumb, pet, actor);
            float x = thumb.xMax + 10, width = Mathf.Max(0, r.xMax - x - 7);
            GUI.Label(new Rect(x, r.center.y - 24, width, 26), pet.DisplayName, itemName);
            GUI.Label(new Rect(x, r.center.y + 2, width, 21), ActivityOf(pet, actor), secondaryText);
            if (Hit(r))
            {
                FocusPet(pet.id);
                if (!actor) { settingsTab = false; OpenMore(); }
            }
        }
        string ActivityOf(PetInfo pet, PetBehaviour actor) => actor ? actor.ActivityText :
            pet.habitat_status == "needs_photo" ? "待上传照片" : pet.habitat_status == "needs_standing_clip" ? "待建模" :
            pet.habitat_status == "refresh_needed" ? "待刷新" :
            problems.ContainsKey(pet.id) ? "载入失败" : placements.ContainsKey(pet.id) ? "正在载入" :
            pet.habitat_status == "ready" ? "可入住" : "尚未入住";
        void DrawPortrait(Rect r, PetInfo pet, PetBehaviour actor)
        {
            var mat = pet.species == "cat" ? new Color32(232, 211, 180, 255) : new Color32(213, 223, 194, 255);
            Box(r, mat, 5);
            Texture image = portraits.Get(pet.id, actor);
            if (image)
            {
                var inner = new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2);
                GUI.DrawTexture(inner, image, ScaleMode.ScaleAndCrop, true, 0, Color.white, 0, 4);
            }
            else GUI.Label(r, portraits.Loading(pet.id) ? "载入中" : "暂无图", miniText);
        }

        void OpenMore()
        {
            showMore = true;
            detailsScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }

        void DrawNotice()
        {
            string message = busy && string.IsNullOrEmpty(status) ? "正在同步…" : status;
            if (string.IsNullOrEmpty(message)) { drawnNotice = default; return; }
            float width = Mathf.Min(432, Screen.width - 24);
            float top = ClockRect.x < width + 26 ? ClockRect.yMax + 8 : 14;
            float height = Mathf.Max(40, readingText.CalcHeight(new GUIContent(message), width - 54) + 18);
            if (new Rect(12, top, width, height).Overlaps(ScalePanel)) top = ScalePanel.yMax + 8;
            drawnNotice = new Rect(12, top, width, height);
            Surface(drawnNotice, Paper, Line, 8);
            GUI.Label(new Rect(drawnNotice.x + 12, top + 6, width - 52, height - 12), message, readingText);
            if (!string.IsNullOrEmpty(status))
            {
                var close = new Rect(drawnNotice.xMax - 35, top + 3, 32, 32);
                Icon(Mark.Close, new Rect(close.x + 8, close.y + 8, 16, 16), Muted);
                if (Hit(close)) status = null;
            }
        }

        bool settingsTab;
        void DrawMore()
        {
            Rect r = MoreRect;
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && !r.Contains(Event.current.mousePosition))
            { showMore = false; Event.current.Use(); return; }
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(.07f, .11f, .07f, .26f));
            Surface(r, Paper, Line, 12);
            float x = r.x + 18, width = r.width - 36;
            GUI.Label(new Rect(x, r.y + 13, width - 50, 39), "更多", titleText);
            if (ActionButton(new Rect(r.xMax - 94, r.y + 14, 76, 34), "关闭", false, Mark.Close))
            { showMore = false; GUIUtility.ExitGUI(); }
            float half = (width - 6) / 2;
            if (ActionButton(new Rect(x, r.y + 64, half, 34), "宠物", !settingsTab))
            { if (settingsTab) { detailsScroll = Vector2.zero; settingsTab = false; GUIUtility.ExitGUI(); } }
            if (ActionButton(new Rect(x + half + 6, r.y + 64, half, 34), "场景与账户", settingsTab))
            { if (!settingsTab) { detailsScroll = Vector2.zero; settingsTab = true; GUIUtility.ExitGUI(); } }
            GUILayout.BeginArea(new Rect(x, r.y + 110, width, Mathf.Max(1, r.height - 125)));
            detailsScroll = GUILayout.BeginScrollView(detailsScroll, false, false);
            GUI.enabled = !busy;
            if (settingsTab) DrawSettings(); else DrawPetDetails();
            GUI.enabled = true;
            if (busy) { GUILayout.Space(8); Read("正在同步…"); }
            if (!string.IsNullOrEmpty(status)) { GUILayout.Space(8); Read(status); }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawSettings()
        {
            Heading("栖息地");
            foreach (string target in new[] { "home", "meadow", "orchard" })
            {
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && scene != target;
                if (RowButton(HabitatLabels.Scene(target) + (scene == target ? "  ·  当前" : ""))) Run(() => SwitchHabitat(target));
                GUI.enabled = enabled;
                GUILayout.Space(4);
            }
            Heading("镜头与移动");
            Read("点选头像或宠物可聚焦观察。使用方向键或 WASD 平移，滚轮缩放。右键点击可到达的地面，让所选宠物走过去。");
            Heading("账户");
            if (!string.IsNullOrEmpty(email)) Read(email);
            GUILayout.Space(6);
            if (RowButton("刷新宠物与栖息地")) Run(Refresh);
            GUILayout.Space(5);
            if (RowButton("保存并退出登录")) Run(Disconnect);
        }

        void DrawPetDetails()
        {
            var pet = Array.Find(pets, p => p.id == selected);
            if (pet == null)
            {
                if (RowButton("添加宠物", true)) { OpenAddPetDialog(); GUIUtility.ExitGUI(); }
                if (RowButton("刷新宠物列表")) Run(Refresh);
                return;
            }
            residents.TryGetValue(pet.id, out var actor);
            var header = GUILayoutUtility.GetRect(100, 59, GUILayout.ExpandWidth(true));
            DrawPortrait(new Rect(header.x + 1, header.y + 7, 44, 44), pet, actor);
            GUI.Label(new Rect(header.x + 56, header.y, header.width - 56, 34), pet.DisplayName, itemName);
            GUI.Label(new Rect(header.x + 56, header.y + 32, header.width - 56, 22), ActivityOf(pet, actor), secondaryText);
            if (problems.TryGetValue(pet.id, out var issue)) Read(issue);
            var portraitIssue = portraits.Error(pet.id);
            if (!string.IsNullOrEmpty(portraitIssue) && pet.habitat_status != "needs_photo") Read("头像暂不可用。" + portraitIssue);
            if (RowButton("补充照片")) { OpenAddPetDialog(pet); GUIUtility.ExitGUI(); }
            if (!actor)
            {
                GUILayout.Space(8);
                if (pet.habitat_status == "needs_photo") Read("上传一张宠物照片，开始建立它的数字形象。");
                else if (pet.habitat_status == "refresh_needed")
                { if (RowButton("刷新宠物状态")) Run(Refresh); }
                else if (pet.habitat_status == "needs_standing_clip")
                {
                    Read("在工作室确认形象并发布站姿动作后，就可以让它入住。");
                    if (RowButton("打开建模工作室", true)) OpenModelingStudio(pet.id);
                }
                else if (RowButton(placements.ContainsKey(selected) ? "重新加载宠物" : "加入栖息地", true)) Run(Place);
            }
            else
            {
                var player = actor.Player;
                Heading("自然活动");
                if (RowButton(actor.Autonomous ? "暂停自主活动" : "恢复自主活动")) actor.Autonomous = !actor.Autonomous;
                Heading("动作播放");
                if (player.Current != null)
                    Read(HabitatLabels.Action(player.Current.actionId) + " · " + HabitatLabels.Direction(player.Current.direction) +
                         " · 第 " + (player.Frame + 1) + " / " + player.Current.frameCount + " 帧");
                GUILayout.Space(8);
                Read("播放速度  " + player.Speed.ToString("0.0") + " 倍");
                player.Speed = GUILayout.HorizontalSlider(player.Speed, .25f, 2f, GUILayout.Height(20));
                Heading("手动动作");
                foreach (var clip in player.Library)
                {
                    if (RowButton(HabitatLabels.Action(clip.actionId) + "  ·  " + HabitatLabels.Direction(clip.direction)))
                        actor.Perform(clip);
                    GUILayout.Space(3);
                }
            }
            if (placements.ContainsKey(pet.id))
            {
                GUILayout.Space(14);
                if (RowButton("移出栖息地")) Run(Remove);
            }
        }

        void DrawConflict()
        {
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(.06f, .09f, .06f, .5f));
            float w = Mathf.Min(442, Screen.width - 22), h = Mathf.Min(274, Screen.height - 20);
            Rect r = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
            Surface(r, Paper, Line, 12);
            GUILayout.BeginArea(new Rect(r.x + 20, r.y + 14, w - 40, h - 26));
            GUILayout.Label("世界已有更新", titleText, GUILayout.Height(40));
            Read("其他设备已修改这个栖息地，自动保存已暂停。合并时，两台设备修改了同一项设置会保留本机修改。");
            GUILayout.Space(10);
            GUI.enabled = !busy;
            if (RowButton("合并本地修改", true)) Run(() => ResolveConflict(true));
            GUILayout.Space(5);
            if (RowButton("放弃本地修改，重新加载")) Run(() => ResolveConflict(false));
            GUI.enabled = true;
            if (busy) Read("正在同步…");
            else if (!string.IsNullOrEmpty(status)) Read(status);
            GUILayout.EndArea();
        }

        void DrawSignIn()
        {
            float w = Mathf.Min(406, Screen.width - 20), h = Mathf.Min(468, Screen.height - 20);
            var r = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
            Surface(r, Paper, Line, 13);
            GUILayout.BeginArea(new Rect(r.x + 22, r.y + 18, w - 44, h - 36));
            loginScroll = GUILayout.BeginScrollView(loginScroll, false, false);
            GUILayout.Label("栖野观察窗", titleText, GUILayout.Height(42));
            Read("使用工作室账户进入栖息地。");
            GUILayout.Space(12);
            string Field(string label, string value, bool secret, int limit)
            {
                GUILayout.Label(label, secondaryText, GUILayout.Height(22));
                return secret ? GUILayout.PasswordField(value ?? "", '•', limit, editField, GUILayout.Height(34)) :
                    GUILayout.TextField(value ?? "", limit, editField, GUILayout.Height(34));
            }
            GUI.enabled = !busy;
            address = Field("服务地址", address, false, 300);
            GUILayout.Space(4); email = Field("邮箱", email, false, 254);
            GUILayout.Space(4); password = Field("密码", password, true, 256);
            GUILayout.Space(15);
            if (RowButton(busy ? "正在连接…" : "进入栖息地", true)) Run(() => Connect(address, email, password));
            GUILayout.Space(5);
            if (RowButton("在工作室注册账户")) OpenStudioRegistration();
            GUI.enabled = true;
            if (!string.IsNullOrEmpty(status)) { GUILayout.Space(8); Read(status); }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
