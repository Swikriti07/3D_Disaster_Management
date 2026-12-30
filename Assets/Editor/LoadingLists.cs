using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Lists what VillageScene and CityScene need, in parts of about the same size, for SceneLoader,
// and what both of them need ("Shared").
// Run again after adding many new models. An old list does no harm, loading is only less smooth.
public static class LoadingLists
{
    const string Folder = "Assets/Resources/Loading";
    const int Parts = 40;

    [MenuItem("Tools/Rebuild Loading Lists For Open Scene")]
    public static void Rebuild() { Debug.Log(Build()); }

    public static string Build()
    {
        Scene scene = SceneManager.GetActiveScene();
        Directory.CreateDirectory(Folder);
        AssetDatabase.Refresh();

        List<Object> found = EditorUtility.CollectDependencies(scene.GetRootGameObjects())
            .Where(o => o && (o is Texture || o is Mesh || o is Material || o is AudioClip || o is AnimationClip || o is TerrainData))
            .Where(o => AssetDatabase.GetAssetPath(o).StartsWith("Assets/")).Distinct().ToList();
        // textures first: a material would otherwise pull all of its textures into one part
        long Size(Object o) { return UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(o) + 60000; }
        found = found.OrderBy(o => o is Texture ? 0 : o is Mesh ? 1 : 2).ToList();
        long each = found.Sum(o => Size(o)) / Parts + 1, sum = 0;

        List<List<Object>> parts = new List<List<Object>> { new List<Object>() };
        foreach (Object o in found)
        {
            if (sum > each) { parts.Add(new List<Object>()); sum = 0; }
            parts[parts.Count - 1].Add(o);
            sum += Size(o);
        }
        for (int i = 0; i < parts.Count; i++)
        {
            string path = Folder + "/" + scene.name + "_" + i + ".asset";
            SceneAssets list = AssetDatabase.LoadAssetAtPath<SceneAssets>(path);
            if (!list) { list = ScriptableObject.CreateInstance<SceneAssets>(); AssetDatabase.CreateAsset(list, path); }
            list.parts = parts.Count;
            list.assets = parts[i].ToArray();
            EditorUtility.SetDirty(list);
        }
        int both = BuildShared(scene.name, found);
        AssetDatabase.SaveAssets();
        return scene.name + ": " + found.Count + " files in " + parts.Count + " parts, " + both + " also used by the other scene";
    }

    // Compares the open scene with the saved lists of the other scene
    static int BuildShared(string scene, List<Object> found)
    {
        string other = scene == "CityScene" ? "VillageScene" : "CityScene";
        HashSet<string> ids = new HashSet<string>();
        foreach (string file in Directory.GetFiles(Folder, other + "_*.asset"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"fileID: (-?\d+), guid: (\w+)"))
                ids.Add(m.Groups[2].Value + m.Groups[1].Value);

        string path = Folder + "/Shared.asset";
        SceneAssets list = AssetDatabase.LoadAssetAtPath<SceneAssets>(path);
        if (!list) { list = ScriptableObject.CreateInstance<SceneAssets>(); AssetDatabase.CreateAsset(list, path); }
        list.parts = 1;
        list.assets = found.Where(o => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string guid, out long id)
                                       && ids.Contains(guid + id)).ToArray();
        EditorUtility.SetDirty(list);
        return list.assets.Length;
    }
}
