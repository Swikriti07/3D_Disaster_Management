using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Keeps the frame rate up in a very large scene. Works only in Play mode and
// changes nothing in the saved scene: disable this object to turn it all off.
public class ScenePerformance : MonoBehaviour
{
    [Header("Hide small objects that are far away")]
    public bool hideSmallObjects = true;
    public float distancePerMetre = 45f;     // a 1 m object is drawn up to 45 m away
    public float minDistance = 30f;
    public float neverHideAbove = 8f;        // objects bigger than this are always drawn

    [Header("House obstacles that trap the NPCs")]
    public bool disableSceneryObstacles = true;

    [Header("Light probe volumes on bushes (useless without baked probes)")]
    public bool disableUnusedProbeVolumes = true;

    const float CellSize = 20f;

    class Group
    {
        public Bounds bounds;
        public float distance;
        public bool hidden;
        public readonly List<Renderer> parts = new List<Renderer>();
    }

    readonly List<Group> groups = new List<Group>();
    Camera cam;
    int next;

    // OnEnable, not Start: it also runs again if scripts reload during Play mode
    void OnEnable()
    {
        if (disableSceneryObstacles)
            foreach (NavMeshObstacle o in FindObjectsOfType<NavMeshObstacle>())
                if (!o.GetComponentInParent<Rigidbody>()) o.enabled = false;

        LightProbes probes = LightmapSettings.lightProbes;
        if (disableUnusedProbeVolumes && (!probes || probes.count == 0))
            foreach (LightProbeProxyVolume v in FindObjectsOfType<LightProbeProxyVolume>())
            {
                Renderer r = v.GetComponent<Renderer>();
                if (r) r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                v.enabled = false;
            }

        if (hideSmallObjects) BuildGroups();
    }

    void BuildGroups()
    {
        groups.Clear();
        next = 0;
        var lookup = new Dictionary<Vector4, Group>();
        foreach (MeshRenderer r in FindObjectsOfType<MeshRenderer>())
        {
            Bounds b = r.bounds;
            float size = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (size > neverHideAbove) continue;
            if (r.GetComponentInParent<Rigidbody>() || r.GetComponentInParent<NavMeshAgent>() ||
                r.GetComponentInParent<CharacterController>()) continue;   // these move

            // objects of similar size in the same 20 m square share one distance check
            float sizeClass = size <= 1f ? 1f : size <= 2f ? 2f : size <= 4f ? 4f : neverHideAbove;
            var key = new Vector4(Mathf.Floor(b.center.x / CellSize), Mathf.Floor(b.center.y / CellSize),
                                  Mathf.Floor(b.center.z / CellSize), sizeClass);
            if (!lookup.TryGetValue(key, out Group g))
            {
                g = new Group { bounds = b, distance = Mathf.Max(minDistance, sizeClass * distancePerMetre) };
                lookup.Add(key, g);
                groups.Add(g);
            }
            g.bounds.Encapsulate(b);
            g.parts.Add(r);
        }
    }

    void LateUpdate()
    {
        if (groups.Count == 0) return;
        if (!cam) { cam = Camera.main; if (!cam) return; }

        // a tenth of the groups each frame, so there is never a hitch
        Vector3 eye = cam.transform.position;
        int count = Mathf.Min(groups.Count, groups.Count / 10 + 1);
        for (int i = 0; i < count; i++)
        {
            next = (next + 1) % groups.Count;
            Group g = groups[next];
            float limit = g.hidden ? g.distance : g.distance + 5f;   // 5 m margin stops flicker
            bool hide = g.bounds.SqrDistance(eye) > limit * limit;
            if (hide == g.hidden) continue;
            g.hidden = hide;
            foreach (Renderer r in g.parts) if (r) r.forceRenderingOff = hide;
        }
    }

    void OnDisable()
    {
        foreach (Group g in groups)
        {
            if (!g.hidden) continue;
            g.hidden = false;
            foreach (Renderer r in g.parts) if (r) r.forceRenderingOff = false;
        }
    }
}
