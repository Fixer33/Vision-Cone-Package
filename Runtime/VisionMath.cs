using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>Flat (XZ) geometry shared by the Burst job and the synchronous <see cref="VisionSource.CanSee"/>.</summary>
    internal static class VisionMath
    {
        /// <summary>Degrees between two rays of the near-circle part of the mesh.</summary>
        public const float CircleStepDegrees = 7.5f;

        /// <summary>True when the point is inside the cone (angle and view distance) or inside the near circle. Flat XZ.</summary>
        public static bool InsideArea(float3 source, float2 forward, float cosHalfAngle, float viewDistanceSq, float nearRadiusSq, float3 point)
        {
            var delta = point.xz - source.xz;
            var distanceSq = math.lengthsq(delta);
            if (distanceSq <= nearRadiusSq)
                return true;
            if (distanceSq > viewDistanceSq)
                return false;
            if (distanceSq < 1e-8f)
                return true;
            return math.dot(delta, forward) >= cosHalfAngle * math.sqrt(distanceSq);
        }

        /// <summary>Rotates a flat direction by a yaw angle (radians, positive = clockwise seen from above, like Quaternion.Euler(0, a, 0)).</summary>
        public static float2 Rotate(float2 forward, float radians)
        {
            math.sincos(radians, out var s, out var c);
            return new float2(forward.x * c + forward.y * s, -forward.x * s + forward.y * c);
        }

        /// <summary>Cone angle clamped to (0, 360].</summary>
        public static float ClampConeAngle(float coneAngle) => math.clamp(coneAngle, 0.01f, 360f);

        /// <summary>Mesh ray layout for a config: cone rays (full view distance) then near-circle rays (near radius).</summary>
        public static void MeshLayout(VisionConfig config, out int coneRays, out int circleRays, out bool closed)
        {
            var coneAngle = ClampConeAngle(config.ConeAngle);
            var fullCircle = coneAngle >= 359.99f;
            coneRays = math.max(3, config.MeshRayCount);
            circleRays = !fullCircle && config.NearRadius > 0f
                ? math.max(2, (int)math.ceil((360f - coneAngle) / CircleStepDegrees) + 1)
                : 0;
            closed = fullCircle || circleRays > 0;
        }
    }

    /// <summary>
    /// Burst: builds the mesh rays and runs the cone / near-circle test for every sample point; only survivors get a ray.
    /// Output layout of <see cref="Commands"/>: [0, MeshRayCount) mesh rays, then one ray per surviving point.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct PrepareRaysJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Points;
        public int PointCount;

        public float3 Source;
        public float3 Eye;
        public float2 Forward;
        public float CosHalfAngle;
        public float HalfAngle;          // radians
        public float ViewDistance;
        public float NearRadius;
        public int ConeRays;
        public int CircleRays;
        public bool FullCircle;

        public PhysicsScene Scene;
        public QueryParameters Query;

        [WriteOnly] public NativeArray<RaycastCommand> Commands;
        [WriteOnly] public NativeArray<float4> MeshRays;     // xyz = flat direction, w = max distance
        [WriteOnly] public NativeArray<int> RayPoint;        // per target ray: index into Points
        [WriteOnly] public NativeArray<int> TargetRayCount;  // [0]

        public void Execute()
        {
            var index = 0;

            // Mesh rays: horizontal from the eye. Cone fan first, then the near circle around the back.
            if (FullCircle)
            {
                for (var i = 0; i < ConeRays; i++)
                    AddMeshRay(ref index, -math.PI + 2f * math.PI * i / ConeRays, ViewDistance);
            }
            else
            {
                for (var i = 0; i < ConeRays; i++)
                    AddMeshRay(ref index, -HalfAngle + 2f * HalfAngle * i / (ConeRays - 1), ViewDistance);
                var arc = 2f * math.PI - 2f * HalfAngle;
                for (var i = 0; i < CircleRays; i++)
                    AddMeshRay(ref index, HalfAngle + arc * i / (CircleRays - 1), NearRadius);
            }

            // Target rays: only for points inside the cone or the near circle.
            var viewSq = ViewDistance * ViewDistance;
            var nearSq = NearRadius * NearRadius;
            var targetRays = 0;
            for (var p = 0; p < PointCount; p++)
            {
                var point = Points[p];
                if (!VisionMath.InsideArea(Source, Forward, CosHalfAngle, viewSq, nearSq, point))
                    continue;

                var toPoint = point - Eye;
                var length = math.length(toPoint);
                var direction = length > 1e-5f ? toPoint / length : new float3(0f, 1f, 0f);
                Commands[index++] = new RaycastCommand(Scene, Eye, direction, Query, math.max(length, 1e-4f));
                RayPoint[targetRays++] = p;
            }

            TargetRayCount[0] = targetRays;
        }

        private void AddMeshRay(ref int index, float angle, float distance)
        {
            var flat = VisionMath.Rotate(Forward, angle);
            var direction = new float3(flat.x, 0f, flat.y);
            MeshRays[index] = new float4(direction, distance);
            Commands[index] = new RaycastCommand(Scene, Eye, direction, Query, math.max(distance, 1e-4f));
            index++;
        }
    }
}
