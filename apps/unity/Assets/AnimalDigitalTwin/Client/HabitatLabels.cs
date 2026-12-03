using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    public static class HabitatLabels
    {
        [Serializable] public sealed class ActionLabel { public string id, label; }
        [Serializable] public sealed class Catalog { public ActionLabel[] actions; }
        static Dictionary<string, string> actions;

        public static string Action(string id)
        {
            if (actions == null)
            {
                actions = new Dictionary<string, string>(StringComparer.Ordinal);
                var asset = Resources.Load<TextAsset>("HabitatActionLabels");
                if (asset)
                {
                    var catalog = JsonUtility.FromJson<Catalog>(asset.text);
                    foreach (var entry in catalog.actions) actions.Add(entry.id, entry.label);
                }
                else Debug.LogError("缺少动作名称表，无法显示动作名称。");
            }
            return id != null && actions.TryGetValue(id, out var name) ? name : "未知动作";
        }

        public static string Direction(string direction)
        {
            switch (direction)
            {
                case "front": return "正面";
                case "back": return "背面";
                case "left": return "向左";
                case "right": return "向右";
                default: return "未知朝向";
            }
        }

        public static string Scene(string scene)
        {
            switch (scene)
            {
                case "meadow": return "林间草地";
                case "home": return "温馨住宅";
                case "orchard": return "果园";
                default: return "未知场景";
            }
        }
    }
}
