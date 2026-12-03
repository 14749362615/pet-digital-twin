using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AnimalTwin.Editor
{
    // The portable Unity project includes its offline action labels. In the monorepo,
    // refresh that projection from the same catalog used by the worker and web studio.
    public sealed class HabitatLabelProjection : IPreprocessBuildWithReport
    {
        const string AssetPath = "Assets/Resources/HabitatActionLabels.json";
        [DataContract] sealed class Source {
            [DataMember(Name = "actions")] public Dictionary<string, Entry> Actions { get; set; }
        }
        [DataContract] sealed class Entry {
            [DataMember(Name = "label")] public string Label { get; set; }
        }

        public int callbackOrder => 0;
        public void OnPreprocessBuild(BuildReport report) => Synchronize();

        [InitializeOnLoadMethod]
        static void OnOpen() => EditorApplication.delayCall += Synchronize;

        public static void Synchronize()
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../resources/actions/v2.json"));
            if (!File.Exists(source)) return;
            var reader = new DataContractJsonSerializer(typeof(Source),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            Source catalog;
            using (var stream = File.OpenRead(source)) catalog = (Source)reader.ReadObject(stream);
            var labels = catalog.Actions.OrderBy(pair => pair.Key, System.StringComparer.Ordinal).Select(pair =>
                new HabitatLabels.ActionLabel { id = pair.Key, label = pair.Value.Label }).ToArray();
            if (labels.Length == 0 || labels.Any(entry => string.IsNullOrWhiteSpace(entry.label)))
                throw new InvalidDataException("动作目录中缺少中文名称。");
            string json = JsonUtility.ToJson(new HabitatLabels.Catalog { actions = labels }, true) + "\n";
            string destination = Path.Combine(Application.dataPath, "Resources/HabitatActionLabels.json");
            if (File.Exists(destination) && File.ReadAllText(destination).Replace("\r\n", "\n") == json) return;
            File.WriteAllText(destination, json, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
