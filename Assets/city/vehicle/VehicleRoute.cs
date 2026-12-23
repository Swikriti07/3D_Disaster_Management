using UnityEngine;

public class VehicleRoute : MonoBehaviour
{
    public bool loop = false;
    public Color lineColor = Color.cyan;
    public LayerMask groundMask = ~0;

    // Waypoints = the child objects, in hierarchy order
    public Transform[] Points
    {
        get
        {
            var pts = new Transform[transform.childCount];
            for (int i = 0; i < pts.Length; i++) pts[i] = transform.GetChild(i);
            return pts;
        }
    }

    [ContextMenu("Add Waypoint At End")]
    void AddWaypoint()
    {
        var go = new GameObject("WP_" + (transform.childCount + 1));
        go.transform.SetParent(transform);
        if (transform.childCount > 1)
        {
            var last = transform.GetChild(transform.childCount - 2).position;
            go.transform.position = last + Vector3.forward * 10f;
        }
        else go.transform.position = transform.position;
#if UNITY_EDITOR
        UnityEditor.Undo.RegisterCreatedObjectUndo(go, "Add Waypoint");
        UnityEditor.Selection.activeGameObject = go;
#endif
    }

    [ContextMenu("Snap Waypoints To Ground")]
    void SnapToGround()
    {
        foreach (Transform p in Points)
        {
            if (Physics.Raycast(p.position + Vector3.up * 200f, Vector3.down, out RaycastHit hit,
                                500f, groundMask, QueryTriggerInteraction.Ignore))
            {
#if UNITY_EDITOR
                UnityEditor.Undo.RecordObject(p, "Snap Waypoint");
#endif
                p.position = new Vector3(p.position.x, hit.point.y + 0.1f, p.position.z);
            }
        }
    }

    void OnDrawGizmos()
    {
        var pts = Points;
        Gizmos.color = lineColor;
        for (int i = 0; i < pts.Length; i++)
        {
            Gizmos.DrawSphere(pts[i].position, 0.6f);
            if (i < pts.Length - 1) Gizmos.DrawLine(pts[i].position, pts[i + 1].position);
        }
        if (loop && pts.Length > 2) Gizmos.DrawLine(pts[pts.Length - 1].position, pts[0].position);
    }
}