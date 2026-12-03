using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class WorldClient
    {
        static readonly Color Paper = new Color(.97f, .96f, .90f, .97f);
        static readonly Color Ink = new Color(.16f, .22f, .17f);
        static readonly Color Green = new Color(.23f, .36f, .25f);
        static readonly Color Clay = new Color(.49f, .32f, .22f);
        GUIStyle heading, section, body, control, field, toggle;
        void OnApplicationFocus(bool focus) { if (focus) HabitatLocalClock.Invalidate(); }
        float PanelWidth => Mathf.Min(Screen.width * .42f, Mathf.Clamp(245f + (Screen.width - 1080f) * .125f, 208f, 294f));
        void Styles()
        {
            if (heading != null) return;
            var font = Resources.Load<Font>("Fonts/NotoSansCJKsc-Regular");
            if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei",
                "Noto Sans CJK SC", "Source Han Sans SC", "PingFang SC", "SimHei", "WenQuanYi Micro Hei" }, 16);
            body = new GUIStyle(GUI.skin.label) { font = font, fontSize = 14, wordWrap = true };
            body.normal.textColor = Ink;
            heading = new GUIStyle(body) { fontSize = 26, fontStyle = FontStyle.Bold };
            section = new GUIStyle(body) { fontSize = 15, fontStyle = FontStyle.Bold };
            section.normal.textColor = Green;
            control = new GUIStyle(GUI.skin.button) { font = font, fontSize = 14, alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(8, 8, 6, 6), margin = new RectOffset(2, 2, 3, 3) };
            field = new GUIStyle(GUI.skin.textField) { font = font, fontSize = 15, padding = new RectOffset(7, 7, 6, 6) };
            toggle = new GUIStyle(GUI.skin.toggle) { font = font, fontSize = 15, wordWrap = true };
            foreach (var state in new[] { toggle.normal, toggle.hover, toggle.active, toggle.focused,
                toggle.onNormal, toggle.onHover, toggle.onActive, toggle.onFocused }) state.textColor = Ink;
        }
        static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color; GUI.color = color; GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = previous;
        }
        void Label(string text) => GUILayout.Label(text, body);
        bool Button(string text) => GUILayout.Button(text, control);
        void OnGUI()
        {
            Styles();
            var clock = new Rect(Screen.width - 122, 10, 112, 27);
            Fill(clock, Paper);
            GUI.Label(new Rect(clock.x + 6, clock.y + 1, 102, 25),
                HabitatLocalClock.Caption, body);
            if (!signedIn)
            {
                float w = Mathf.Min(408, Screen.width - 20), h = Mathf.Min(450, Screen.height - 20);
                var rect = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
                Fill(rect, Paper); Fill(new Rect(rect.x, rect.y, rect.width, 5), Green);
                GUILayout.BeginArea(new Rect(rect.x + 24, rect.y + 17, w - 48, h - 34));
                GUILayout.Label("栖野观察窗", heading);
                GUILayout.Space(5); Label("使用工作室账户登录，陪伴栖息地里的宠物。");
                GUILayout.Space(10); Label("服务地址");
                address = GUILayout.TextField(address ?? "", 300, field);
                Label("邮箱"); email = GUILayout.TextField(email ?? "", 254, field);
                Label("密码"); password = GUILayout.PasswordField(password ?? "", '•', 256, field);
                GUILayout.Space(6); GUI.enabled = !busy;
                if (Button(busy ? "正在连接…" : "进入栖息地")) Run(() => Connect(address, email, password));
                GUI.enabled = true;
                if (!string.IsNullOrEmpty(status)) Label(status);
                GUILayout.EndArea(); return;
            }

            float panel = PanelWidth;
            Fill(new Rect(0, 0, panel, Screen.height), Paper);
            Fill(new Rect(0, 0, panel, 4), Green);
            GUILayout.BeginArea(new Rect(14, 12, panel - 28, Screen.height - 24));
            GUILayout.Label(HabitatLabels.Scene(scene), heading);
            detailsScroll = GUILayout.BeginScrollView(detailsScroll);
            GUI.enabled = !busy;
            if (worldConflict)
            {
                Label("其他设备已更新栖息地，自动保存已暂停。选择合并时，如果两台设备修改了同一项设置，将保留你的本地修改。");
                if (Button("合并本地修改")) Run(() => ResolveConflict(true));
                if (Button("放弃本地修改，重新加载")) Run(() => ResolveConflict(false));
                GUI.enabled = false;
            }
            GUILayout.BeginHorizontal();
            foreach (var destination in new[] { "home", "meadow", "orchard" })
            {
                if (destination == scene) continue;
                string target = destination;
                if (Button(HabitatLabels.Scene(target))) Run(() => SwitchHabitat(target));
            }
            if (Button("刷新")) Run(Refresh);
            GUILayout.EndHorizontal();
            GUILayout.Space(8); GUILayout.Label("我的宠物", section);
            if (pets.Length == 0) Label("请先在工作室创建宠物档案，生成并确认动作后，就可以带它进入栖息地。");
            foreach (var pet in pets)
            {
                string presence = residents.ContainsKey(pet.id) ? "  ·  在栖息地" : "";
                var prior = GUI.backgroundColor;
                if (pet.id == selected) GUI.backgroundColor = new Color(.68f, .85f, .66f);
                if (Button(pet.DisplayName + presence)) { selected = pet.id; }
                GUI.backgroundColor = prior;
            }
            if (selected != null)
            {
                GUILayout.Space(8); GUILayout.Label("观察宠物", section);
                if (residents.TryGetValue(selected, out var actor))
                {
                    tracking = GUILayout.Toggle(tracking, "镜头跟随宠物", toggle);
                    actor.Autonomous = GUILayout.Toggle(actor.Autonomous, "自然活动", toggle);
                    Label("模拟活动  " + actor.ActivityText);
                    var player = actor.Player;
                    if (player.Current != null)
                        Label(HabitatLabels.Action(player.Current.actionId) + " · " + HabitatLabels.Direction(player.Current.direction) +
                            " · 第 " + (player.Frame + 1) + " / " + player.Current.frameCount + " 帧");
                    Label("播放速度  " + player.Speed.ToString("0.0") + " 倍");
                    player.Speed = GUILayout.HorizontalSlider(player.Speed, .25f, 2);
                    GUILayout.Space(8); GUILayout.Label("动作队列", section);
                    foreach (var clip in player.Library)
                        if (Button(HabitatLabels.Action(clip.actionId) + "   ·   " + HabitatLabels.Direction(clip.direction))) actor.Perform(clip);
                }
                else
                {
                    if (problems.TryGetValue(selected, out var issue)) Label(issue);
                    if (Button(placements.ContainsKey(selected) ? "重新加载宠物" : "加入栖息地")) Run(Place);
                }
                if (placements.ContainsKey(selected) && Button("移出栖息地")) Run(Remove);
            }
            GUILayout.Space(12);
            Label("方向键平移镜头，滚轮缩放，右键指定目的地。");
            GUILayout.EndScrollView();
            if (busy) Label("正在同步…");
            if (!string.IsNullOrEmpty(status)) { var prior = GUI.contentColor; GUI.contentColor = Clay; Label(status); GUI.contentColor = prior; }
            if (Button("保存并退出登录")) Run(Disconnect);
            GUI.enabled = true; GUILayout.EndArea();
        }
    }
}
