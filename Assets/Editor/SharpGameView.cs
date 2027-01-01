using System.Reflection;
using UnityEditor;
using UnityEngine;

// With Windows display scaling (125% and more) Unity's Game view can draw the game small and
// stretch it: "Low Resolution Aspect Ratios". All words get blurry. This keeps the option off.
[InitializeOnLoad]
public static class SharpGameView
{
    static SharpGameView()
    {
        EditorApplication.delayCall += Sharpen;
        EditorApplication.playModeStateChanged += change => Sharpen();
    }

    static void Sharpen()
    {
        System.Type type = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
        PropertyInfo low = type == null ? null : type.GetProperty("lowResolutionForAspectRatios", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (low == null || !low.CanWrite) return;
        foreach (Object view in Resources.FindObjectsOfTypeAll(type))
            if ((bool)low.GetValue(view, null))
            {
                low.SetValue(view, false, null);
                ((EditorWindow)view).Repaint();
            }
    }
}
