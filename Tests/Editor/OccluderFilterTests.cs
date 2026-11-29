using NUnit.Framework;
using UnityEngine;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>
    /// The occluder filter: <see cref="VisionConfig.MinOccluderHeight"/> (low colliders are looked over) and <see cref="SeeThroughOccluder"/>
    /// (windows), for target rays, mesh rays, <see cref="VisionSource.CanSee"/> and <see cref="VisionSource.CastOccluders"/>.
    /// The low box (1.2 m) is taller than the eye (1 m), so only the filter, not the geometry, lets the rays pass. The source stands at Y = 0.
    /// </summary>
    public class OccluderFilterTests : VisionTestBase
    {
        private const float LimitHeight = 1.4f;
        private const float LowHeight = 1.2f;
        private const float TallHeight = 3f;
        private const float Epsilon = 0.06f;

        private GameObject Box(float z, float height, float width = 4f) =>
            NewWall(new Vector3(0f, height * 0.5f, z), new Vector3(width, height, 0.4f));

        /// <summary>Farthest mesh vertex straight ahead (|x| below 0.5 m).</summary>
        private float ReachAhead()
        {
            var reach = 0f;
            foreach (var vertex in Source.VisibleAreaMesh.vertices)
                if (Mathf.Abs(vertex.x) < 0.5f && vertex.z > reach)
                    reach = vertex.z;
            return reach;
        }

        [Test]
        public void LowOccluder_WithMinHeight_DoesNotHideTheTargetNorClipTheMesh()
        {
            Config.MinOccluderHeight = LimitHeight;
            Box(3f, LowHeight);
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();

            Assert.That(target.IsVisible, Is.True, "a collider at most MinOccluderHeight tall is looked over");
            Assert.That(ReachAhead(), Is.GreaterThan(ViewDistance - 1f), "the mesh rays pass the low box");
        }

        [Test]
        public void TallOccluder_WithMinHeight_StillHidesAndClips()
        {
            Config.MinOccluderHeight = LimitHeight;
            Box(3f, TallHeight);
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();

            Assert.That(target.IsVisible, Is.False, "a wall taller than the limit blocks");
            Assert.That(ReachAhead(), Is.LessThanOrEqualTo(2.8f + Epsilon), "the mesh stops at the wall's front face");
        }

        [Test]
        public void LowOccluder_WithoutMinHeight_Blocks_TheDefaultIsUnchanged()
        {
            Assert.That(Config.MinOccluderHeight, Is.EqualTo(0f), "default: no low-occluder rule");
            Box(3f, LowHeight);
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();

            Assert.That(target.IsVisible, Is.False);
            Assert.That(ReachAhead(), Is.LessThanOrEqualTo(2.8f + Epsilon));
        }

        [Test]
        public void LowOccluderInFrontOfAWall_TheMeshStopsAtTheWall_AndTheTargetBehindItIsHidden()
        {
            Config.MinOccluderHeight = LimitHeight;
            Box(3f, LowHeight);
            Box(6f, TallHeight);
            var between = NewTarget(new Vector3(0f, 0f, 4.5f));
            var behind = NewTarget(new Vector3(0f, 0f, 9f));

            Tick();

            Assert.That(between.IsVisible, Is.True, "seen over the low box");
            Assert.That(behind.IsVisible, Is.False, "the wall behind the low box still blocks");
            Assert.That(ReachAhead(), Is.EqualTo(5.8f).Within(Epsilon), "the nearest BLOCKING hit ends the ray");
        }

        [Test]
        public void RaisedOccluder_ShortButAboveTheLimit_StillBlocks()
        {
            // A window pane from 1 m to 2 m: only 1 m tall, but its top is above the limit, so it is not "low".
            Config.MinOccluderHeight = LimitHeight;
            NewWall(new Vector3(0f, 1.5f, 3f), new Vector3(4f, 1f, 0.4f));
            var target = NewTarget(new Vector3(0f, 0f, 7f));
            target.SamplePoints = new[] { Vector3.up };

            Tick();

            Assert.That(target.IsVisible, Is.False, "the top counts, not the size");
            Assert.That(ReachAhead(), Is.LessThanOrEqualTo(2.8f + Epsilon));
        }

        [Test]
        public void SeeThroughOccluder_TallWall_DoesNotBlock_UntilTheComponentIsDisabled()
        {
            var wall = Box(3f, TallHeight);
            var window = wall.AddComponent<SeeThroughOccluder>();
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();
            Assert.That(target.IsVisible, Is.True, "a see-through collider never blocks vision");
            Assert.That(ReachAhead(), Is.GreaterThan(ViewDistance - 1f));

            window.enabled = false;
            Tick();
            Assert.That(target.IsVisible, Is.False, "disabled marker: the wall blocks again");
            Assert.That(ReachAhead(), Is.LessThanOrEqualTo(2.8f + Epsilon));
        }

        [Test]
        public void SeeThroughOccluder_OnlyItsOwnGameObject_ChildCollidersStillBlock()
        {
            var parent = NewObject("door");
            parent.AddComponent<SeeThroughOccluder>();
            var wall = Box(3f, TallHeight);
            wall.transform.SetParent(parent.transform, true);
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();

            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void CanSee_FollowsTheFilter()
        {
            Config.MinOccluderHeight = LimitHeight;
            var low = Box(3f, LowHeight);
            Physics.SyncTransforms();
            Assert.That(Source.CanSee(new Vector3(0f, 1f, 7f)), Is.True, "over the low box");

            Object.DestroyImmediate(low);
            Box(3f, TallHeight);
            Physics.SyncTransforms();
            Assert.That(Source.CanSee(new Vector3(0f, 1f, 7f)), Is.False, "not through the wall");
        }

        [Test]
        public void CastOccluders_ReturnsTheFirstBlockingDistance()
        {
            Config.MinOccluderHeight = LimitHeight;
            Box(3f, LowHeight);
            Box(6f, TallHeight);
            Physics.SyncTransforms();

            var blocked = Source.CastOccluders(Source.EyePosition, Vector3.forward, ViewDistance, out var distance);
            Assert.That(blocked, Is.True);
            Assert.That(distance, Is.EqualTo(5.8f).Within(Epsilon), "the low box in front is skipped");

            var open = Source.CastOccluders(Source.EyePosition, Vector3.back, 1.5f, out var free);
            Assert.That(open, Is.False);
            Assert.That(free, Is.EqualTo(1.5f), "nothing blocks: distance = max distance");
        }

        [Test]
        public void IsBlocking_LowTallSeeThroughAndNull()
        {
            Config.MinOccluderHeight = LimitHeight;
            var low = Box(3f, LowHeight).GetComponent<Collider>();
            var tall = Box(6f, TallHeight).GetComponent<Collider>();
            var window = Box(9f, TallHeight);
            window.AddComponent<SeeThroughOccluder>();
            Physics.SyncTransforms();

            Assert.That(Config.IsBlocking(low, 0f), Is.False, "low");
            Assert.That(Config.IsBlocking(tall, 0f), Is.True, "tall");
            Assert.That(Config.IsBlocking(window.GetComponent<Collider>(), 0f), Is.False, "see-through");
            Assert.That(Config.IsBlocking(null, 0f), Is.False, "null");
            Assert.That(Config.IsBlocking(low, -1f), Is.True, "measured from the viewer's feet: a viewer 1 m lower does not look over it");
            Assert.That(Config.HasOccluderFilter, Is.True);
        }

        [Test]
        public void FullHitList_IsCastAgainPastTheFarthestHit()
        {
            // 0.2.1: a ray that fills MaxHitsPerRay is cast again from past its farthest hit, so low boxes alone do not block.
            Config.MinOccluderHeight = LimitHeight;
            Config.MaxHitsPerRay = 2;
            Box(3f, LowHeight);
            Box(4f, LowHeight);
            Box(5f, LowHeight);
            var target = NewTarget(new Vector3(0f, 0f, 9f));

            Tick();

            Assert.That(target.IsVisible, Is.True, "three low boxes on a two-hit ray: still looked over");
        }

        private void LowRow(int count)
        {
            for (var i = 0; i < count; i++)
                Box(3f + i * 0.6f, LowHeight);
        }

        [Test]
        public void RowOfMoreLowOccludersThanMaxHits_StillStopsAtTheWallBehindIt()
        {
            Config.MinOccluderHeight = LimitHeight;
            Assert.That(Config.MaxHitsPerRay, Is.EqualTo(8));
            LowRow(12);
            Box(11f, TallHeight);
            var target = NewTarget(new Vector3(0f, 0f, 13f));

            Tick();

            Assert.That(target.IsVisible, Is.False, "the wall behind 12 low boxes blocks the target");
            Assert.That(ReachAhead(), Is.LessThanOrEqualTo(10.8f + Epsilon), "the mesh stops at the wall, not at the first low box");
            Assert.That(Source.CastOccluders(new Vector3(0f, 1f, 0f), Vector3.forward, ViewDistance, out var distance), Is.True);
            Assert.That(distance, Is.EqualTo(10.8f).Within(Epsilon));
        }

        [Test]
        public void RowOfMoreLowOccludersThanMaxHits_WithoutAWall_IsLookedOver()
        {
            Config.MinOccluderHeight = LimitHeight;
            LowRow(12);
            var target = NewTarget(new Vector3(0f, 0f, 13f));

            Tick();

            Assert.That(target.IsVisible, Is.True);
            Assert.That(ReachAhead(), Is.GreaterThan(ViewDistance - 1f));
            Assert.That(Source.CastOccluders(new Vector3(0f, 1f, 0f), Vector3.forward, ViewDistance, out _), Is.False);
        }
    }
}
