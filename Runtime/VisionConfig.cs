using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// Tuning values of one <see cref="VisionSource"/>. Create as an asset
    /// (Create > Fixer33 > Vision Cone > Vision Config) or in code with <see cref="Create"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Fixer33/Vision Cone/Vision Config", fileName = "VisionConfig")]
    public sealed class VisionConfig : ScriptableObject
    {
        /// <summary>Full opening angle of the cone in degrees (90 = 45 degrees to each side of <see cref="VisionSource.Direction"/>).</summary>
        [Range(1f, 360f)] public float ConeAngle = 90f;

        /// <summary>How far the cone reaches, in meters, measured from the eye.</summary>
        [Min(0.1f)] public float ViewDistance = 12f;

        /// <summary>Radius of the circle around the source that is visible regardless of angle. Occluders still block it. 0 disables it.</summary>
        [Min(0f)] public float NearRadius = 2f;

        /// <summary>Layers whose colliders block sight (walls, closed doors). Everything else is ignored by the rays.</summary>
        public LayerMask Occluders = ~0;

        /// <summary>Height of the eye above the source transform position; rays start here.</summary>
        [Min(0f)] public float EyeHeight = 1f;

        /// <summary>Rays used to build <see cref="VisionSource.VisibleAreaMesh"/> across the cone.</summary>
        [Range(8, 720)] public int MeshRayCount = 90;

        /// <summary>Maximum targets evaluated per <see cref="VisionSystem.Tick"/>. 0 = all targets every tick (default).</summary>
        [Min(0)] public int TargetsPerFrame = 0;

        /// <summary>
        /// Low-occluder rule: an occluder collider whose TOP (<c>Collider.bounds.max.y</c>) is at most this many metres above the viewer's feet
        /// (the source transform Y) does NOT block the target rays, the mesh rays, <see cref="VisionSource.CanSee"/> or <see cref="VisionSource.CastOccluders"/>
        /// (fences, crates, low walls the viewer looks over). The top counts, not the size: a window pane from 1 to 2 m still blocks.
        /// 0 (default) = every occluder blocks. Colliders with an enabled <see cref="SeeThroughOccluder"/> never block, whatever this value.
        /// </summary>
        [Min(0f)] public float MinOccluderHeight = 0f;

        /// <summary>
        /// Hits read per ray while a filter is active (<see cref="MinOccluderHeight"/> above 0 or any <see cref="SeeThroughOccluder"/> enabled), so the
        /// first BLOCKING occluder behind ignored ones is found. A ray that fills all of them is treated conservatively: it stops at the nearest hit
        /// of any kind. Without a filter every ray reads one hit (no extra cost).
        /// </summary>
        [Range(2, 32)] public int MaxHitsPerRay = 8;

        /// <summary>True when <see cref="MinOccluderHeight"/> or any enabled <see cref="SeeThroughOccluder"/> can make an occluder hit not block.</summary>
        public bool HasOccluderFilter => MinOccluderHeight > 0f || SeeThroughOccluder.EnabledCount > 0;

        /// <summary>
        /// The occluder rule for one collider already known to be on <see cref="Occluders"/>, for a viewer standing at <paramref name="groundY"/>:
        /// false for a low collider (top at most <see cref="MinOccluderHeight"/> above <paramref name="groundY"/>) or one with an enabled
        /// <see cref="SeeThroughOccluder"/> on its GameObject; true otherwise. Main thread only. Game code can reuse it for its own sight rays.
        /// </summary>
        public bool IsBlocking(Collider collider, float groundY)
        {
            if (collider == null)
                return false;
            if (MinOccluderHeight > 0f && collider.bounds.max.y - groundY <= MinOccluderHeight)
                return false;
            return !SeeThroughOccluder.IsSeeThrough(collider);
        }

        /// <summary>Creates a config instance in code (not saved as an asset). The caller destroys it.</summary>
        public static VisionConfig Create(
            float coneAngle = 90f,
            float viewDistance = 12f,
            float nearRadius = 2f,
            LayerMask? occluders = null,
            float eyeHeight = 1f,
            int meshRayCount = 90,
            int targetsPerFrame = 0,
            float minOccluderHeight = 0f)
        {
            var config = CreateInstance<VisionConfig>();
            config.ConeAngle = coneAngle;
            config.ViewDistance = viewDistance;
            config.NearRadius = nearRadius;
            config.Occluders = occluders ?? ~0;
            config.EyeHeight = eyeHeight;
            config.MeshRayCount = meshRayCount;
            config.TargetsPerFrame = targetsPerFrame;
            config.MinOccluderHeight = minOccluderHeight;
            return config;
        }
    }
}
