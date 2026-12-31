using EFT;
using EFT.Hideout;
using UnityEngine;

namespace EnhancedGunsmith;

// Read-only scene queries. No preview, lighting or snapshot state is required.
internal static class BenchAnchor
{
    internal static HideoutArea Find()
    {
        foreach (var area in Object.FindObjectsByType<HideoutArea>(FindObjectsSortMode.None))
        {
            if (area && area.AreaTemplate != null && area.AreaTemplate.Type == EAreaType.Workbench && area.AreaCamera)
            {
                return area;
            }
        }

        return null;
    }

    internal static void Pose(HideoutArea bench, out Vector3 position, out Quaternion rotation)
    {
        var anchor = bench.AreaCamera;
        var state = anchor.State;
        position = state.FinalPosition;
        rotation = state.FinalOrientation;
        if (position.sqrMagnitude < 0.0001f || Quaternion.Dot(rotation, rotation) < 0.9f)
        {
            position = anchor.transform.position;
            rotation = anchor.transform.rotation;
        }
    }
}
