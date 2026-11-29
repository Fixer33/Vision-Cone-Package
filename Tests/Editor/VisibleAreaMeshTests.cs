using NUnit.Framework;
using UnityEngine;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>The visible-area mesh the GPU mask draws: cone clipped by occluders plus the near circle.</summary>
    public class VisibleAreaMeshTests : VisionTestBase
    {
        private const float Epsilon = 0.06f;

        [Test]
        public void VisibleAreaMesh_AfterTick_IsNotEmpty()
        {
            Tick();

            var mesh = Source.VisibleAreaMesh;
            Assert.That(mesh, Is.Not.Null);
            Assert.That(mesh.vertexCount, Is.GreaterThan(0));
            Assert.That(mesh.triangles.Length, Is.GreaterThan(0));
        }

        [Test]
        public void VisibleAreaMesh_WithoutOccluders_ReachesViewDistanceAheadAndStaysInsideTheCone()
        {
            Tick();

            var maxZ = float.MinValue;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
            {
                maxZ = Mathf.Max(maxZ, vertex.z);
                var flat = new Vector2(vertex.x, vertex.z);
                var distance = flat.magnitude;
                if (distance > NearRadius + Epsilon)
                {
                    var angle = Vector2.Angle(Vector2.up, flat);
                    Assert.That(angle, Is.LessThanOrEqualTo(ConeAngle * 0.5f + 0.5f),
                        $"vertex {vertex} is outside the cone and outside the near circle");
                    Assert.That(distance, Is.LessThanOrEqualTo(ViewDistance + Epsilon));
                }
            }
            Assert.That(maxZ, Is.GreaterThan(ViewDistance * 0.8f), "open cone reaches far ahead");
        }

        [Test]
        public void VisibleAreaMesh_OccluderInFront_DoesNotExtendPastTheOccluder()
        {
            // Wall front face at z = 2.5, spans x -2..2. Everything straight behind it is in shadow.
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(4f, 4f, 1f));
            Tick();

            var checkedVertices = 0;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
            {
                if (Mathf.Abs(vertex.x) < 1.5f && vertex.z > 0f)
                {
                    checkedVertices++;
                    Assert.That(vertex.z, Is.LessThanOrEqualTo(2.5f + Epsilon),
                        $"vertex {vertex} lies behind the wall");
                }
            }
            Assert.That(checkedVertices, Is.GreaterThan(0), "the mesh has vertices in front of the wall");
        }

        [Test]
        public void VisibleAreaMesh_OccluderInFront_StillShowsTheOpenSideOfTheCone()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(4f, 4f, 1f));
            Tick();

            var reachesFarOnTheSide = false;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
                if (vertex.x > 4f && vertex.z > 8f)
                    reachesFarOnTheSide = true;

            Assert.That(reachesFarOnTheSide, Is.True, "rays beside the wall travel on");
        }

        [Test]
        public void VisibleAreaMesh_NonOccluderLayer_DoesNotClipTheMesh()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(4f, 4f, 1f), layer: 0);
            Tick();

            var maxZ = float.MinValue;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
                maxZ = Mathf.Max(maxZ, vertex.z);

            Assert.That(maxZ, Is.GreaterThan(ViewDistance * 0.8f));
        }

        [Test]
        public void VisibleAreaMesh_FollowsDirection()
        {
            Source.Direction = Vector3.back;
            Tick();

            var maxZ = float.MinValue;
            var minZ = float.MaxValue;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
            {
                maxZ = Mathf.Max(maxZ, vertex.z);
                minZ = Mathf.Min(minZ, vertex.z);
            }

            Assert.That(minZ, Is.LessThan(-ViewDistance * 0.8f), "cone now reaches behind");
            Assert.That(maxZ, Is.LessThanOrEqualTo(NearRadius + Epsilon), "nothing ahead except the near circle");
        }

        [Test]
        public void Updated_FiresOncePerTick()
        {
            var count = 0;
            Source.Updated += () => count++;

            Tick();
            Tick();

            Assert.That(count, Is.EqualTo(2));
        }
    }
}
