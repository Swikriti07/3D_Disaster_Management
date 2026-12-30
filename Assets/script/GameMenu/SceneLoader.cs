using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Loads a scene behind a progress bar:
// 1. leaves the old scene, so village and city are never both in memory;
//    only the files both use (people, trees, ...) stay, more than half of the city
// 2. reads the files of the new scene in small parts
// 3. opens the new scene, which is quick because its files are already there
public class SceneLoader : MonoBehaviour
{
    const string EmptyScene = "LoadingScene";

    public static bool Busy { get; private set; }

    float target, shown;
    string label;
    Texture2D white;
    GUIStyle text;
    readonly List<SceneAssets> keep = new List<SceneAssets>();   // holds the files until the scene uses them
    ThreadPriority priority;
    int uploadTime, uploadBuffer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Busy = false; }

    public static void Load(string scene, string label)
    {
        if (Busy) return;
        Busy = true;
        SceneLoader loader = new GameObject("Scene Loader").AddComponent<SceneLoader>();
        DontDestroyOnLoad(loader.gameObject);
        loader.label = label;
        loader.StartCoroutine(loader.Run(scene));
    }

    IEnumerator Run(string scene)
    {
        Time.timeScale = 1;
        // nothing else happens now, so loading may use most of each frame
        priority = Application.backgroundLoadingPriority;
        uploadTime = QualitySettings.asyncUploadTimeSlice;
        uploadBuffer = QualitySettings.asyncUploadBufferSize;
        Application.backgroundLoadingPriority = ThreadPriority.High;
        QualitySettings.asyncUploadTimeSlice = 10;
        QualitySettings.asyncUploadBufferSize = 32;
        yield return null;                       // show the bar before the work starts
        yield return null;

        SceneAssets shared = Resources.Load<SceneAssets>("Loading/Shared");
        if (shared) keep.Add(shared);
        if (Application.CanStreamedLevelBeLoaded(EmptyScene))
            yield return SceneManager.LoadSceneAsync(EmptyScene, LoadSceneMode.Single);
        target = 0.05f;
        yield return null;

        for (int i = 0, parts = 1; i < parts; i++)
        {
            ResourceRequest request = Resources.LoadAsync<SceneAssets>("Loading/" + scene + "_" + i);
            yield return request;
            SceneAssets part = request.asset as SceneAssets;
            if (!part) break;                    // no list: the scene simply loads in one go
            keep.Add(part);
            parts = part.parts;
            target = 0.05f + 0.75f * (i + 1) / parts;
            yield return null;
        }

        AsyncOperation open = SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
        while (!open.isDone)
        {
            target = Mathf.Max(target, 0.8f + 0.2f * open.progress);
            yield return null;
        }
        target = shown = 1f;
        yield return null;                       // the first frame does the start-up work
        yield return null;
        keep.Clear();
        Busy = false;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (white) Destroy(white);
        if (uploadTime == 0) return;             // Run never started
        Application.backgroundLoadingPriority = priority;
        QualitySettings.asyncUploadTimeSlice = uploadTime;
        QualitySettings.asyncUploadBufferSize = uploadBuffer;
    }

    void Update() { shown = Mathf.MoveTowards(shown, target, Time.unscaledDeltaTime * 1.5f); }

    void OnGUI()
    {
        if (!white)
        {
            white = new Texture2D(1, 1);
            white.SetPixel(0, 0, Color.white);
            white.Apply();
            text = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleLeft };
            text.normal.textColor = new Color(0.9f, 0.92f, 0.94f);
        }
        GUI.depth = -100;                        // in front of every other menu
        float scale = Screen.height / 720f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        float width = Screen.width / scale, bar = Mathf.Min(640, width - 80), x = (width - bar) / 2;

        Fill(new Rect(0, 0, width, 720), new Color(0.05f, 0.06f, 0.08f));
        text.alignment = TextAnchor.MiddleLeft;
        GUI.Label(new Rect(x, 330, bar, 32), label, text);
        text.alignment = TextAnchor.MiddleRight;
        GUI.Label(new Rect(x, 330, bar, 32), Mathf.RoundToInt(shown * 100) + "%", text);
        Fill(new Rect(x, 370, bar, 6), new Color(1, 1, 1, 0.12f));
        Fill(new Rect(x, 370, bar * shown, 6), new Color(0.88f, 0.55f, 0.2f));
    }

    void Fill(Rect area, Color colour)
    {
        GUI.color = colour;
        GUI.DrawTexture(area, white);
        GUI.color = Color.white;
    }
}
