using UnityEngine;

// The look shared by the panels on the screen: dark, plain and easy to read
public static class HudStyle
{
    public static readonly Color Panel = new Color(0.05f, 0.07f, 0.09f, 0.82f);
    public static readonly Color Text = new Color(0.93f, 0.95f, 0.97f);
    public static readonly Color Soft = new Color(0.66f, 0.71f, 0.76f);
    public static readonly Color Safe = new Color(0.27f, 0.74f, 0.45f);
    public static readonly Color Warning = new Color(0.96f, 0.70f, 0.18f);
    public static readonly Color Danger = new Color(0.92f, 0.27f, 0.24f);

    public static readonly Color Accent = new Color(0.88f, 0.54f, 0.24f);
    public static readonly Color Edge = new Color(1, 1, 1, 0.24f);
    static readonly Color Dark = new Color(0.08f, 0.09f, 0.11f);

    static Font normal, bold;
    static GUIStyle label;

    // Everything is laid out for a screen 720 high. Returns the width in those units.
    public static float Begin()
    {
        float scale = Screen.height / 720f;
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
        label.fontSize = size;
        label.alignment = place;
        label.wordWrap = wrap;
        label.normal.textColor = colour;
        GUI.Label(area, text, label);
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
