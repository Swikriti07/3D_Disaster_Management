using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class FencePainter : EditorWindow
{
    // Fence
    private GameObject fencePrefab;
    private bool autoSpacing = true;
    private float manualSpacing = 2f;
    private float extraGap = 0f;
    private float prefabScale = 1f;
    private float heightOffset = 0f;

    // Ground
    private int groundLayer = 0;
    private bool alignToGround = false;

    // Direction
    private bool useXAxis = false;
    private bool pivotAtCenter = true;

    // Drawing
    private float sampleDistance = 0.3f;
    private bool isDrawing = false;

    private readonly List<Vector3> path = new List<Vector3>();
    private readonly List<GameObject> generatedGroups = new List<GameObject>();

    [MenuItem("Tools/Fence Painter")]
    public static void OpenWindow()
    {
        GetWindow<FencePainter>("Fence Painter");
    }

    private void OnEnable()  { SceneView.duringSceneGui += OnSceneGUI; }
    private void OnDisable() { SceneView.duringSceneGui -= OnSceneGUI; }

    private void OnGUI()
    {
        GUILayout.Label("FENCE PAINTER", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        EditorGUILayout.LabelField("Fence Settings", EditorStyles.boldLabel);
        fencePrefab = (GameObject)EditorGUILayout.ObjectField(
            "Fence Prefab", fencePrefab, typeof(GameObject), false);
        prefabScale = EditorGUILayout.FloatField("Prefab Scale", prefabScale);
        heightOffset = EditorGUILayout.FloatField("Height Offset", heightOffset);

        autoSpacing = EditorGUILayout.Toggle("Auto Spacing", autoSpacing);
        if (autoSpacing)
        {
            extraGap = EditorGUILayout.FloatField("Extra Gap", extraGap);
            if (fencePrefab != null)
                EditorGUILayout.LabelField("Piece Length", GetPrefabLength().ToString("F2"));
        }
        else
        {
            manualSpacing = EditorGUILayout.FloatField("Fence Spacing", manualSpacing);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Ground Settings", EditorStyles.boldLabel);
        groundLayer = EditorGUILayout.LayerField("Ground Layer", groundLayer);
        alignToGround = EditorGUILayout.Toggle("Align To Ground", alignToGround);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Prefab Direction", EditorStyles.boldLabel);
        useXAxis = EditorGUILayout.Toggle("Prefab Length Along X", useXAxis);
        pivotAtCenter = EditorGUILayout.Toggle("Pivot At Center", pivotAtCenter);

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "1. Assign your fence prefab.\n" +
            "2. Set the Ground Layer.\n" +
            "3. Hold LEFT MOUSE on the ground and drag.\n" +
            "4. Release to generate fences.\n\n" +
            "If pieces face sideways, toggle 'Prefab Length Along X'.\n" +
            "If pieces are offset from the line, toggle 'Pivot At Center'.",
            MessageType.Info);

        EditorGUILayout.LabelField("Drawing Points: " + path.Count);
        EditorGUILayout.Space();

        if (GUILayout.Button("Generate Fence From Path")) GenerateFence();

        if (GUILayout.Button("Clear Drawing"))
        {
            path.Clear();
            isDrawing = false;
            SceneView.RepaintAll();
        }

        if (GUILayout.Button("Delete Generated Fences")) DeleteGeneratedFences();
    }

    // ---------- Measuring the prefab ----------

    // Length of one fence piece in world units (after scale)
    private float GetPrefabLength()
    {
        if (fencePrefab == null) return manualSpacing;

        Transform root = fencePrefab.transform;
        Matrix4x4 rootInv = root.worldToLocalMatrix;

        bool found = false;
        Bounds bounds = new Bounds();

        foreach (MeshFilter mf in fencePrefab.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;

            Matrix4x4 m = rootInv * mf.transform.localToWorldMatrix;
            Bounds mb = mf.sharedMesh.bounds;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3(
                    (i & 1) == 0 ? -1 : 1,
                    (i & 2) == 0 ? -1 : 1,
                    (i & 4) == 0 ? -1 : 1));

                Vector3 p = m.MultiplyPoint3x4(corner);

                if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; }
                else bounds.Encapsulate(p);
            }
        }

        if (!found) return manualSpacing;

        float length = useXAxis
            ? bounds.size.x * Mathf.Abs(root.localScale.x)
            : bounds.size.z * Mathf.Abs(root.localScale.z);

        return Mathf.Max(0.1f, length * prefabScale);
    }

    private float GetSpacing()
    {
        float s = autoSpacing ? GetPrefabLength() + extraGap : manualSpacing;
        return Mathf.Max(0.1f, s);
    }

    // ---------- Scene input ----------

    private bool GetGroundPoint(Vector2 mousePosition, out Vector3 point)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
        int mask = 1 << groundLayer;

        if (Physics.Raycast(ray, out RaycastHit hit, 10000f, mask,
            QueryTriggerInteraction.Ignore))
        {
            point = hit.point;
            return true;
        }

        point = Vector3.zero;
        return false;
    }

    private void OnSceneGUI(SceneView sceneView)
    {
        Event e = Event.current;
        int controlID = GUIUtility.GetControlID(FocusType.Passive);

        if (e.type == EventType.Layout)
            HandleUtility.AddDefaultControl(controlID);

        if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && fencePrefab != null)
        {
            if (GetGroundPoint(e.mousePosition, out Vector3 point))
            {
                path.Clear();
                path.Add(point);
                isDrawing = true;
                GUIUtility.hotControl = controlID;
                e.Use();
            }
        }

        if (e.type == EventType.MouseDrag && e.button == 0 && isDrawing)
        {
            if (GetGroundPoint(e.mousePosition, out Vector3 point))
            {
                if (Vector3.Distance(path[path.Count - 1], point) >= sampleDistance)
                    path.Add(point);
            }
            e.Use();
        }

        if (e.type == EventType.MouseUp && e.button == 0 && isDrawing)
        {
            if (GetGroundPoint(e.mousePosition, out Vector3 point))
            {
                if (Vector3.Distance(path[path.Count - 1], point) > 0.01f)
                    path.Add(point);
            }

            isDrawing = false;
            GUIUtility.hotControl = 0;
            GenerateFence();
            e.Use();
        }

        DrawPreview();

        if (isDrawing) sceneView.Repaint();
    }

    private void DrawPreview()
    {
        if (path.Count == 0) return;

        Handles.color = Color.green;

        if (path.Count > 1)
            Handles.DrawAAPolyLine(5f, path.ToArray());

        foreach (Vector3 p in path)
            Handles.DrawSolidDisc(p, Vector3.up, 0.08f);
    }

    // ---------- Path helpers ----------

    private float GetPathLength()
    {
        float total = 0f;
        for (int i = 0; i < path.Count - 1; i++)
            total += Vector3.Distance(path[i], path[i + 1]);
        return total;
    }

    private Vector3 GetPointAtDistance(float distance)
    {
        float travelled = 0f;

        for (int i = 0; i < path.Count - 1; i++)
        {
            Vector3 start = path[i];
            Vector3 end = path[i + 1];
            float segLen = Vector3.Distance(start, end);

            if (segLen < 0.001f) continue;

            if (travelled + segLen >= distance)
            {
                float t = Mathf.Clamp01((distance - travelled) / segLen);
                return Vector3.Lerp(start, end, t);
            }

            travelled += segLen;
        }

        return path[path.Count - 1];
    }

    // ---------- Generation ----------

    private void GenerateFence()
    {
        if (fencePrefab == null)
        {
            Debug.LogWarning("Please assign a fence prefab.");
            return;
        }

        if (path.Count < 2)
        {
            Debug.LogWarning("Draw a longer path first.");
            return;
        }

        float spacing = GetSpacing();
        float totalLength = GetPathLength();

        int fenceCount = Mathf.FloorToInt(totalLength / spacing);

        if (fenceCount < 1)
        {
            Debug.LogWarning("Path is shorter than one fence piece.");
            path.Clear();
            return;
        }

        GameObject group = new GameObject("Generated Fences");
        Undo.RegisterCreatedObjectUndo(group, "Create Fence Group");
        generatedGroups.Add(group);

        for (int i = 0; i < fenceCount; i++)
        {
            float startDist = i * spacing;
            float endDist = startDist + spacing;

            Vector3 a = GetPointAtDistance(startDist);
            Vector3 b = GetPointAtDistance(endDist);

            // Chord direction: each piece connects its start and end point
            Vector3 direction = b - a;
            direction.y = 0f;

            if (direction.sqrMagnitude < 0.0001f) continue;
            direction.Normalize();

            Vector3 position = pivotAtCenter ? (a + b) * 0.5f : a;

            PlaceFence(group.transform, position, direction);
        }

        path.Clear();
        Debug.Log("Fence generation completed. Pieces: " + fenceCount);
        SceneView.RepaintAll();
    }

    private void PlaceFence(Transform parent, Vector3 position, Vector3 direction)
    {
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fencePrefab);
        if (instance == null) return;

        Undo.RegisterCreatedObjectUndo(instance, "Place Fence");
        instance.transform.SetParent(parent, true);

        Vector3 up = Vector3.up;

        // Snap to ground and tilt with the surface
        if (Physics.Raycast(position + Vector3.up * 50f, Vector3.down,
            out RaycastHit hit, 200f, 1 << groundLayer,
            QueryTriggerInteraction.Ignore))
        {
            position = hit.point;

            if (alignToGround)
            {
                up = hit.normal;
                direction = Vector3.ProjectOnPlane(direction, up).normalized;
            }
        }

        instance.transform.position = position + Vector3.up * heightOffset;

        Quaternion rotation = Quaternion.LookRotation(direction, up);
        if (useXAxis) rotation *= Quaternion.Euler(0f, -90f, 0f);

        instance.transform.rotation = rotation;
        instance.transform.localScale = fencePrefab.transform.localScale * prefabScale;
    }

    private void DeleteGeneratedFences()
    {
        foreach (GameObject g in generatedGroups)
        {
            if (g != null) Undo.DestroyObjectImmediate(g);
        }

        generatedGroups.Clear();
        Debug.Log("Generated fences deleted.");
    }
}