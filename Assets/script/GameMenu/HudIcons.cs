using UnityEngine;

// White icons for the panels, drawn here once. The panels give them their colour.
public static class HudIcons
{
    static Texture2D damaged, destroyed, swept, arrow, pin;

    public static Texture2D HouseDamaged { get { return Get(ref damaged, Damaged); } }
    public static Texture2D HouseDestroyed { get { return Get(ref destroyed, Destroyed); } }
    public static Texture2D PersonSwept { get { return Get(ref swept, Swept); } }
    public static Texture2D Arrow { get { return Get(ref arrow, ArrowUp); } }
    public static Texture2D Pin { get { return Get(ref pin, PinDown); } }

    public static void Draw(Rect area, Texture2D icon, Color colour)
    {
        GUI.DrawTexture(area, icon, ScaleMode.ScaleToFit, true, 0, colour, 0, 0);
    }

    // Turned clockwise by "angle" around its middle
    public static void Draw(Rect area, Texture2D icon, Color colour, float angle)
    {
        Matrix4x4 before = GUI.matrix;
        Vector3 m = area.center;
        GUI.matrix = before * Matrix4x4.Translate(m) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, angle)) * Matrix4x4.Translate(-m);
        Draw(area, icon, colour);
        GUI.matrix = before;
    }

    // ---------- Shapes, on a field of 100 x 100 with y upwards ----------
    static bool Damaged(Vector2 p)
    {
        bool house = Inside(p, 50, 94, 96, 54, 84, 54, 84, 8, 16, 8, 16, 54, 4, 54);
        if (!house) return false;
        if (Inside(p, 24, 20, 24, 40, 38, 40, 38, 20)) return false;            // window
        return !(Line(p, 60, 96, 50, 68, 2.6f) || Line(p, 50, 68, 64, 52, 2.6f) || Line(p, 64, 52, 52, 32, 2.6f) || Line(p, 52, 32, 62, 4, 2.6f));
    }

    static bool Destroyed(Vector2 p)
    {
        if (Inside(p, 4, 4, 96, 4, 88, 16, 74, 12, 62, 24, 46, 14, 30, 26, 18, 14)) return true;     // rubble
        if (Inside(p, 10, 30, 24, 34, 20, 66, 12, 60)) return true;                                 // what is left of a wall
        if (Inside(p, 78, 20, 90, 22, 90, 48, 82, 40, 76, 46)) return true;
        return Line(p, 26, 82, 66, 54, 5.5f) || Line(p, 66, 54, 88, 66, 5.5f);                      // the roof, fallen in
    }

    static bool Swept(Vector2 p)
    {
        if ((p - new Vector2(50, 78)).sqrMagnitude < 121) return true;
        if (Line(p, 50, 58, 50, 44, 9)) return true;
        if (Line(p, 44, 58, 22, 76, 4.5f) || Line(p, 56, 58, 78, 76, 4.5f)) return true;
        float wave = Mathf.Sin(p.x * 0.19f) * 4.5f;
        return p.x > 3 && p.x < 97 && (Mathf.Abs(p.y - 30 - wave) < 4 || Mathf.Abs(p.y - 13 - wave) < 4);
    }

    static bool ArrowUp(Vector2 p) { return Inside(p, 50, 96, 88, 8, 50, 28, 12, 8); }

    static bool PinDown(Vector2 p)
    {
        float far = (p - new Vector2(50, 64)).magnitude;
        return (far < 33 && far > 12) || (far >= 33 && Inside(p, 21, 48, 79, 48, 50, 3));
    }

    static bool Inside(Vector2 p, params float[] c)
    {
        bool inside = false;
        for (int i = 0, k = c.Length - 2; i < c.Length; k = i, i += 2)
            if (c[i + 1] > p.y != c[k + 1] > p.y && p.x < (c[k] - c[i]) * (p.y - c[i + 1]) / (c[k + 1] - c[i + 1]) + c[i]) inside = !inside;
        return inside;
    }

    static bool Line(Vector2 p, float ax, float ay, float bx, float by, float half)
    {
        Vector2 a = new Vector2(ax, ay), d = new Vector2(bx, by) - a;
        return (p - a - d * Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude)).sqrMagnitude < half * half;
    }

    static Texture2D Get(ref Texture2D made, System.Predicate<Vector2> shape)
    {
        if (made) return made;
        const int Size = 128, Fine = 3;
        Color32[] c = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int n = 0;
                for (int a = 0; a < Fine; a++)
                    for (int b = 0; b < Fine; b++)
                        if (shape(new Vector2(x + (a + 0.5f) / Fine, y + (b + 0.5f) / Fine) * (100f / Size))) n++;
                c[y * Size + x] = new Color32(255, 255, 255, (byte)(255 * n / (Fine * Fine)));
            }
        made = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave };
        made.SetPixels32(c);
        made.Apply(true, true);
        return made;
    }
}
