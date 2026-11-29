using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// One evaluation batch: gathers sample points, runs <see cref="PrepareRaysJob"/> (Burst), schedules one
    /// <see cref="RaycastCommand"/> batch for mesh rays and surviving target points, and applies the results.
    /// Native arrays are persistent and only grow; no managed allocations in steady state.
    /// With an occluder filter (<see cref="VisionConfig.HasOccluderFilter"/>) every ray reads up to <see cref="VisionConfig.MaxHitsPerRay"/>
    /// hits and the nearest BLOCKING one counts (<see cref="VisionConfig.IsBlocking"/>, cached per collider for one batch).
    /// </summary>
    internal sealed class VisionBatch : IDisposable
    {
        private const int MinCommandsPerJob = 16;

        private NativeArray<float3> _points;
        private NativeArray<int> _pointSlot;
        private NativeArray<RaycastCommand> _commands;
        private NativeArray<RaycastHit> _hits;
        private NativeArray<int> _rayPoint;
        private NativeArray<float4> _meshRays;
        private NativeArray<int> _targetRayCount;
        private NativeArray<Vector3> _vertices;

        private VisibilityTarget[] _slots = Array.Empty<VisibilityTarget>();
        private bool[] _slotVisible = Array.Empty<bool>();
        private int _slotCount;
        private int _meshRayCount;
        private int _targetRays;
        private bool _meshClosed;
        private VisionSource _source;
        private VisionConfig _config;
        private int _maxHits = 1;
        private readonly Dictionary<EntityId, bool> _blocking = new();
        private Vector3 _center;
        private JobHandle _handle;

        public bool IsPending { get; private set; }

        /// <summary>
        /// Schedules mesh rays for <paramref name="source"/> plus rays for <paramref name="count"/> targets taken
        /// round-robin from <paramref name="targets"/> starting at <paramref name="start"/>. Completes and applies a
        /// pending batch first. Returns false (nothing scheduled) without a source or config.
        /// </summary>
        public bool Schedule(VisionSource source, IReadOnlyList<VisibilityTarget> targets, int start, int count)
        {
            if (IsPending)
                CompleteAndApply();

            var config = source != null ? source.Config : null;
            if (config == null)
                return false;

            var targetTotal = targets?.Count ?? 0;
            if (targetTotal == 0)
                count = 0;

            // Sample points, flattened. Two passes: size first, then fill (no mid-fill reallocation).
            var pointCount = 0;
            for (var i = 0; i < count; i++)
                pointCount += targets[(start + i) % targetTotal].SamplePointsRaw?.Length ?? 0;

            EnsureCapacity(ref _points, pointCount);
            EnsureCapacity(ref _pointSlot, pointCount);
            EnsureCapacity(ref _rayPoint, pointCount);
            if (_slots.Length < count)
            {
                var size = math.max(count, _slots.Length * 2);
                _slots = new VisibilityTarget[size];
                _slotVisible = new bool[size];
            }

            var p = 0;
            for (var i = 0; i < count; i++)
            {
                var target = targets[(start + i) % targetTotal];
                _slots[i] = target;
                var local = target.SamplePointsRaw;
                if (local == null || local.Length == 0)
                    continue;
                var matrix = target.transform.localToWorldMatrix;
                for (var j = 0; j < local.Length; j++)
                {
                    _points[p] = matrix.MultiplyPoint3x4(local[j]);
                    _pointSlot[p] = i;
                    p++;
                }
            }
            _slotCount = count;

            // Mesh layout and commands.
            VisionMath.MeshLayout(config, out var coneRays, out var circleRays, out var closed);
            var meshRays = coneRays + circleRays;
            var maxHits = config.HasOccluderFilter ? math.max(2, config.MaxHitsPerRay) : 1;
            EnsureCapacity(ref _meshRays, meshRays);
            EnsureCapacity(ref _commands, meshRays + pointCount);
            EnsureCapacity(ref _hits, (meshRays + pointCount) * maxHits);
            EnsureCapacity(ref _targetRayCount, 1);
            EnsureCapacity(ref _vertices, meshRays + 1);

            var position = source.transform.position;
            var eye = source.EyePosition;
            var forward = source.Direction;
            var coneAngle = VisionMath.ClampConeAngle(config.ConeAngle);
            var halfAngle = math.radians(coneAngle * 0.5f);

            new PrepareRaysJob
            {
                Points = _points,
                PointCount = pointCount,
                Source = position,
                Eye = eye,
                Forward = new float2(forward.x, forward.z),
                CosHalfAngle = math.cos(halfAngle),
                HalfAngle = halfAngle,
                ViewDistance = config.ViewDistance,
                NearRadius = config.NearRadius,
                ConeRays = coneRays,
                CircleRays = circleRays,
                FullCircle = coneAngle >= 359.99f,
                Scene = source.gameObject.scene.GetPhysicsScene(),
                Query = new QueryParameters(config.Occluders, false, QueryTriggerInteraction.Ignore, false),
                Commands = _commands,
                MeshRays = _meshRays,
                RayPoint = _rayPoint,
                TargetRayCount = _targetRayCount,
            }.Run();

            _targetRays = _targetRayCount[0];
            _meshRayCount = meshRays;
            _meshClosed = closed;
            _source = source;
            _scene = source.gameObject.scene.GetPhysicsScene();
            _config = config;
            _maxHits = maxHits;
            _center = position;

            var commandCount = meshRays + _targetRays;
            _handle = RaycastCommand.ScheduleBatch(
                _commands.GetSubArray(0, commandCount),
                _hits.GetSubArray(0, commandCount * maxHits),
                MinCommandsPerJob,
                maxHits);
            JobHandle.ScheduleBatchedJobs();
            IsPending = true;
            return true;
        }

        /// <summary>Completes the pending batch, applies target results and rebuilds the source mesh. No-op when nothing is pending.</summary>
        public void CompleteAndApply()
        {
            if (!IsPending)
                return;
            IsPending = false;
            _handle.Complete();
            _blocking.Clear();

            // Targets: visible when any of its surviving rays meets no blocking occluder.
            for (var s = 0; s < _slotCount; s++)
                _slotVisible[s] = false;
            for (var k = 0; k < _targetRays; k++)
                if (BlockingDistance(_meshRayCount + k) < 0f)
                    _slotVisible[_pointSlot[_rayPoint[k]]] = true;
            for (var s = 0; s < _slotCount; s++)
            {
                var target = _slots[s];
                _slots[s] = null;
                if (target != null && target.isActiveAndEnabled)
                    target.ApplyEvaluation(_slotVisible[s]);
            }
            _slotCount = 0;

            // Mesh: fan around the source at ground height, each ray clipped at its first occluder.
            var source = _source;
            _source = null;
            if (source == null)
                return;

            var center = _center;
            var min = center;
            var max = center;
            _vertices[0] = center;
            for (var i = 0; i < _meshRayCount; i++)
            {
                var ray = _meshRays[i];
                var blocked = BlockingDistance(i);
                var distance = blocked >= 0f ? blocked : ray.w;
                var vertex = new Vector3(center.x + ray.x * distance, center.y, center.z + ray.z * distance);
                _vertices[i + 1] = vertex;
                min = Vector3.Min(min, vertex);
                max = Vector3.Max(max, vertex);
            }
            source.ApplyVisibleArea(_vertices, _meshRayCount + 1, _meshClosed, min, max);
            _config = null;
        }

        /// <summary>
        /// Distance of the nearest blocking hit of one command, or -1 when nothing blocks. One hit per ray: any hit blocks. Several: the first
        /// invalid hit (no collider) ends the list; a full list may have dropped nearer hits, so it falls back to the nearest hit of any kind.
        /// </summary>
        private float BlockingDistance(int command)
        {
            if (_maxHits == 1)
            {
                var single = _hits[command];
                return single.colliderEntityId != EntityId.None ? single.distance : -1f;
            }

            var start = command * _maxHits;
            var nearestBlocking = float.MaxValue;
            var count = 0;
            for (var i = 0; i < _maxHits; i++)
            {
                var hit = _hits[start + i];
                if (hit.colliderEntityId == EntityId.None)
                    break;
                count++;
                if (hit.distance < nearestBlocking && IsBlocking(hit))
                    nearestBlocking = hit.distance;
            }

            if (count == _maxHits)
            {
                // A full list may have dropped hits: cast again with the continuing sync rule.
                var command_ = _commands[command];
                return VisionSource.CastFiltered(_scene, _config, _center.y, command_.from, command_.direction, command_.distance, out var farDistance)
                    ? farDistance
                    : -1f;
            }
            return nearestBlocking < float.MaxValue ? nearestBlocking : -1f;
        }

        private PhysicsScene _scene;

        private bool IsBlocking(RaycastHit hit)
        {
            var id = hit.colliderEntityId;
            if (_blocking.TryGetValue(id, out var blocks))
                return blocks;
            blocks = _config == null || _config.IsBlocking(hit.collider, _center.y);
            _blocking[id] = blocks;
            return blocks;
        }

        public void Dispose()
        {
            if (IsPending)
            {
                _handle.Complete();
                IsPending = false;
            }
            DisposeArray(ref _points);
            DisposeArray(ref _pointSlot);
            DisposeArray(ref _commands);
            DisposeArray(ref _hits);
            DisposeArray(ref _rayPoint);
            DisposeArray(ref _meshRays);
            DisposeArray(ref _targetRayCount);
            DisposeArray(ref _vertices);
            Array.Clear(_slots, 0, _slots.Length);
            _slotCount = 0;
            _source = null;
            _config = null;
            _blocking.Clear();
        }

        private static void EnsureCapacity<T>(ref NativeArray<T> array, int length) where T : struct
        {
            length = math.max(length, 1);
            if (array.IsCreated && array.Length >= length)
                return;
            var size = array.IsCreated ? math.max(length, array.Length * 2) : math.max(length, 16);
            if (array.IsCreated)
                array.Dispose();
            array = new NativeArray<T>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private static void DisposeArray<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
                array.Dispose();
            array = default;
        }
    }
}
