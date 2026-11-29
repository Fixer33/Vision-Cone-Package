using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// Marks the colliders on this GameObject as see-through for vision (a door with windows, bars, glass): while this component is enabled they
    /// still block movement and every other physics query, but never the target rays, the mesh rays or <see cref="VisionSource.CanSee"/>.
    /// Only colliders on the SAME GameObject are affected (not children). Works from the collider alone, so objects spawned at run time are fine.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class SeeThroughOccluder : MonoBehaviour
    {
        /// <summary>Number of enabled components; 0 lets the system skip the filter (one hit per ray).</summary>
        public static int EnabledCount { get; private set; }

        /// <summary>True when the collider's GameObject has an enabled <see cref="SeeThroughOccluder"/>. Main thread only.</summary>
        public static bool IsSeeThrough(Collider collider) =>
            EnabledCount > 0 && collider != null && collider.TryGetComponent<SeeThroughOccluder>(out var marker) && marker.isActiveAndEnabled;

        private void OnEnable() => EnabledCount++;

        private void OnDisable() => EnabledCount = Mathf.Max(0, EnabledCount - 1);
    }
}
