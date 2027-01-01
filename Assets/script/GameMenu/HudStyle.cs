using UnityEngine;

// The look shared by the panels on the screen: dark, plain and easy to read
public static class HudStyle
{
    public static readonly Color Panel = new Color(0.05f, 0.07f, 0.09f, 0.90f);
    public static readonly Color Text = new Color(0.97f, 0.98f, 0.99f);
    public static readonly Color Soft = new Color(0.79f, 0.83f, 0.87f);
    public static readonly Color Safe = new Color(0.27f, 0.74f, 0.45f);
    public static readonly Color Warning = new Color(0.96f, 0.70f, 0.18f);
    public static readonly Color Danger = new Color(0.92f, 0.27f, 0.24f);

    public static readonly Color Accent = new Color(0.88f, 0.54f, 0.24f);
    public static readonly Color Edge = new Color(1, 1, 1, 0.24f);
    static readonly Color Dark = new Color(0.08f, 0.09f, 0.11f);

    static Font normal, bold;
    static GUIStyle label;

    static float scale = 1;

    // Height of the screen in the units the panels are laid out in
    public static float Height { get { return Screen.height / scale; } }

    // The menu is laid out for a screen 720 high. Returns the width in those units.
    public static float Begin() { return Begin(Screen.height / 720f); }

    // For the small panels during a scenario: they don't get tiny in a small window
    public static float BeginPanel()
    {
        return Begin(Mathf.Max(Screen.height / 720f, Mathf.Min(0.9f, Screen.width / 980f)));
    }

    static float Begin(float size)
    {
        scale = size;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        return Screen.width / scale;
    }

    public static void Box(Rect area, Color colour, float radius = 0)
    {
        GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, colour, 0, radius);
    }

    public static void Label(Rect area, string text, int size, Color colour,
                             TextAnchor place = TextAnchor.MiddleLeft, bool strong = false, bool wrap = false)
    {
        if (label == null || !normal)
        {
            normal = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 16);
            bold = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI Semibold", "Segoe UI", "Arial" }, 16);
            label = new GUIStyle { richText = false };
        }
        label.font = strong ? bold : normal;
        int real = Mathf.Max(1, Mathf.RoundToInt(size * scale));
        label.fontSize = Mathf.Max(real, Mathf.Min(13, real + 2));      // still readable in a small window
        label.alignment = place;
        label.wordWrap = wrap;
        label.normal.textColor = colour;
        // Letters are drawn in the real pixels of the screen. Drawn small and then
        // enlarged with the rest of the panel they would be blurry.
        Matrix4x4 before = GUI.matrix;
        GUI.matrix = Matrix4x4.identity;
        GUI.Label(new Rect(Mathf.Round(area.x * scale), Mathf.Round(area.y * scale),
                           Mathf.Round(area.width * scale), Mathf.Round(area.height * scale)), text, label);
        GUI.matrix = before;
    }

    public static void Outline(Rect area, Color colour, float radius, float width = 1)
    {
        GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, colour, width, radius);
    }

    // An outlined button. "lit" runs from 0 to 1 and fills it with the colour.
    public static void Button(Rect area, string text, float lit, Color colour)
    {
        if (lit > 0) Box(area, new Color(colour.r, colour.g, colour.b, lit), 5);
        if (lit < 1) Outline(area, Edge, 5);
        Label(area, text, 15, Color.Lerp(Text, colour == Accent ? Dark : Text, lit), TextAnchor.MiddleCenter, true);
    }
}
