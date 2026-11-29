using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// The viewer (the player). Owns the view direction and the visible-area mesh.
    /// Geometry is flat (XZ plane); the eye sits <see cref="VisionConfig.EyeHeight"/> above the transform.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class VisionSource : MonoBehaviour
    {
        [SerializeField] private VisionConfig _config;

        private Vector3 _direction;
        private bool _hasDirection;
        private Mesh _mesh;
        private int _meshVertexCount = -1;
        private bool _meshClosed;
        private VisionBatch _ownBatch;

        private static readonly RaycastHit[] SyncHits = new RaycastHit[32];

        /// <summary>Tuning values. Must be set before the first evaluation.</summary>
        public VisionConfig Config
        {
            get => _config;
            set => _config = value;
        }

        /// <summary>
        /// Flat direction (Y ignored, normalized on set) the cone points to; the game sets it from the aim.
        /// Defaults to the transform forward, flattened. A zero flat vector is ignored.
        /// </summary>
        public Vector3 Direction
        {
            get
            {
                if (_hasDirection)
                    return _direction;
                var forward = transform.forward;
                forward.y = 0f;
                return forward.sqrMagnitude > 1e-8f ? forward.normalized : Vector3.forward;
            }
            set
            {
                value.y = 0f;
                if (value.sqrMagnitude < 1e-8f)
                    return;
                _direction = value.normalized;
                _hasDirection = true;
            }
        }

        /// <summary>World position the rays start from: transform position + up * <see cref="VisionConfig.EyeHeight"/>.</summary>
        public Vector3 EyePosition => transform.position + Vector3.up * (_config != null ? _config.EyeHeight : 0f);

        /// <summary>
        /// Geometry plus occlusion test for one world point, synchronous (one physics raycast, no jobs).
        /// True when the point is inside the cone (angle and <see cref="VisionConfig.ViewDistance"/>) or inside
        /// <see cref="VisionConfig.NearRadius"/>, and no occluder is between the eye and the point. False without a config.
        /// </summary>
        public bool CanSee(Vector3 worldPoint)
        {
            if (_config == null)
                return false;

            var direction = Direction;
            var halfAngle = math.radians(VisionMath.ClampConeAngle(_config.ConeAngle) * 0.5f);
            if (!VisionMath.InsideArea(transform.position, new float2(direction.x, direction.z), math.cos(halfAngle),
                    _config.ViewDistance * _config.ViewDistance, _config.NearRadius * _config.NearRadius, worldPoint))
                return false;

            var eye = EyePosition;
            var toPoint = worldPoint - eye;
            var length = toPoint.magnitude;
            if (length < 1e-5f)
                return true;
            return !Cast(eye, toPoint / length, length, out _);
        }

        /// <summary>
        /// One synchronous ray from <paramref name="origin"/> with the same occluder rule as the system (layers in <see cref="VisionConfig.Occluders"/>,
        /// triggers ignored, low colliders (measured from this source's feet) and see-through ones skipped, see <see cref="VisionConfig.IsBlocking"/>). True with the distance of the first
        /// blocking occluder; false (distance = <paramref name="maxDistance"/>) when nothing blocks or without a config. For extra light pools or
        /// game rays that must agree with the cone. No allocations.
        /// </summary>
        public bool CastOccluders(Vector3 origin, Vector3 direction, float maxDistance, out float distance) =>
            Cast(origin, direction.normalized, maxDistance, out distance);

        private bool Cast(Vector3 origin, Vector3 direction, float maxDistance, out float distance)
        {
            distance = maxDistance;
            if (_config == null || maxDistance <= 0f)
                return false;

            var scene = gameObject.scene.GetPhysicsScene();
            if (!_config.HasOccluderFilter)
            {
                if (!scene.Raycast(origin, direction, out var single, maxDistance, _config.Occluders, QueryTriggerInteraction.Ignore))
                    return false;
                distance = single.distance;
                return true;
            }

            return CastFiltered(scene, _config, transform.position.y, origin, direction, maxDistance, out distance);
        }

        /// <summary>Extra casts after a ray filled the whole hit buffer (each continues just past the farthest hit of the previous one).</summary>
        internal const int MaxRecasts = 4;

        /// <summary>
        /// The nearest blocking hit along a ray with the occluder filter. A ray that fills the hit buffer is cast again from just past its
        /// farthest hit (at most <see cref="MaxRecasts"/> times), so a row of low or see-through colliders does not hide a wall behind it.
        /// When the casts run out the ray counts as blocked where the last one started.
        /// </summary>
        internal static bool CastFiltered(PhysicsScene scene, VisionConfig config, float groundY, Vector3 origin, Vector3 direction, float maxDistance, out float distance)
        {
            distance = maxDistance;
            var start = origin;
            var remaining = maxDistance;
            var travelled = 0f;
            for (var attempt = 0; attempt <= MaxRecasts; attempt++)
            {
                var count = scene.Raycast(start, direction, SyncHits, remaining, config.Occluders, QueryTriggerInteraction.Ignore);
                var nearestBlocking = float.MaxValue;
                var farthest = 0f;
                for (var i = 0; i < count; i++)
                {
                    var hit = SyncHits[i];
                    if (hit.distance > farthest)
                        farthest = hit.distance;
                    if (hit.distance < nearestBlocking && BlocksCached(config, hit.collider, groundY))
                        nearestBlocking = hit.distance;
                    SyncHits[i] = default;
                }

                if (nearestBlocking < float.MaxValue)
                {
                    distance = travelled + nearestBlocking;
                    return true;
                }
                if (count < SyncHits.Length)
                    return false;

                var step = farthest + RecastSkip;
                travelled += step;
                start += direction * step;
                remaining -= step;
                if (remaining <= 0f)
                    return false;
            }

            distance = Mathf.Min(travelled, maxDistance);
            return true;
        }

        private const float RecastSkip = 0.01f;

        private static readonly System.Collections.Generic.Dictionary<int, bool> VerdictCache = new();
        private static bool _isCachingVerdicts;

        /// <summary>
        /// Starts a group of <see cref="CastOccluders"/> calls (a fan of light-pool rays in one frame) that share one verdict per collider
        /// (<see cref="VisionConfig.IsBlocking"/> reads bounds and components). Call <see cref="EndCastGroup"/> afterwards; colliders must not change in between.
        /// </summary>
        public static void BeginCastGroup()
        {
            VerdictCache.Clear();
            _isCachingVerdicts = true;
        }

        /// <summary>Ends the group started by <see cref="BeginCastGroup"/> and forgets its verdicts.</summary>
        public static void EndCastGroup()
        {
            _isCachingVerdicts = false;
            VerdictCache.Clear();
        }

        private static bool BlocksCached(VisionConfig config, Collider collider, float groundY)
        {
            if (!_isCachingVerdicts)
                return config.IsBlocking(collider, groundY);

            var id = collider.GetInstanceID();
            if (!VerdictCache.TryGetValue(id, out var blocks))
            {
                blocks = config.IsBlocking(collider, groundY);
                VerdictCache[id] = blocks;
            }
            return blocks;
        }

        /// <summary>
        /// The visible area: the cone clipped by occluders plus the near circle, as one triangle fan around the source.
        /// Vertices are in WORLD space at the source ground height (transform Y); draw it with an identity matrix.
        /// Empty until the first rebuild.
        /// </summary>
        public Mesh VisibleAreaMesh => EnsureMesh();

        /// <summary>Raised after <see cref="VisibleAreaMesh"/> was rebuilt.</summary>
        public event Action Updated;

        /// <summary>
        /// Rebuilds <see cref="VisibleAreaMesh"/> now (mesh rays only, synchronous) and raises <see cref="Updated"/>.
        /// A <see cref="VisionSystem"/> driving this source already rebuilds the mesh from its own batch every tick;
        /// call this only for a source without a system. Does nothing without a config.
        /// </summary>
        public void UpdateVisibleArea()
        {
            _ownBatch ??= new VisionBatch();
            if (_ownBatch.Schedule(this, null, 0, 0))
                _ownBatch.CompleteAndApply();
        }

        /// <summary>Writes the fan built by a batch into the mesh and raises <see cref="Updated"/>.</summary>
        internal void ApplyVisibleArea(NativeArray<Vector3> vertices, int vertexCount, bool closed, Vector3 min, Vector3 max)
        {
            var mesh = EnsureMesh();
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

            if (vertexCount != _meshVertexCount || closed != _meshClosed)
            {
                mesh.Clear();
                mesh.SetVertices(vertices, 0, vertexCount, flags);
                var rays = vertexCount - 1;
                var triangles = closed ? rays : rays - 1;
                var indices = new NativeArray<int>(triangles * 3, Allocator.Temp);
                for (var t = 0; t < triangles; t++)
                {
                    indices[t * 3] = 0;
                    indices[t * 3 + 1] = t + 1;
                    indices[t * 3 + 2] = (t + 1) % rays + 1;
                }
                mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
                indices.Dispose();
                _meshVertexCount = vertexCount;
                _meshClosed = closed;
            }
            else
            {
                mesh.SetVertices(vertices, 0, vertexCount, flags);
            }

            var size = max - min;
            size.y = math.max(size.y, 0.01f);
            mesh.bounds = new Bounds((min + max) * 0.5f, size);
            RaiseUpdated();
        }

        private Mesh EnsureMesh()
        {
            if (_mesh != null)
                return _mesh;
            _mesh = new Mesh { name = "VisibleArea", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            _meshVertexCount = -1;
            return _mesh;
        }

        private void OnDisable()
        {
            _ownBatch?.Dispose();
            _ownBatch = null;
        }

        private void OnDestroy()
        {
            _ownBatch?.Dispose();
            _ownBatch = null;
            if (_mesh == null)
                return;
            if (Application.isPlaying)
                Destroy(_mesh);
            else
                DestroyImmediate(_mesh);
            _mesh = null;
        }

        private void RaiseUpdated() => Updated?.Invoke();
    }
}
