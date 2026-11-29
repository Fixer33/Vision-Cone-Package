using NUnit.Framework;
using UnityEngine;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>Vision and Light acceptance criteria 1-6, as geometry plus occlusion rules.</summary>
    public class VisibilityRulesTests : VisionTestBase
    {
        [Test]
        public void EnemyInsideConeInsideViewDistanceNoWall_IsVisible()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));

            Tick();

            Assert.That(target.IsVisible, Is.True);
        }

        [Test]
        public void EnemyInsideConeNearEdge_IsVisible_AndJustOutsideTheEdgeIsNot()
        {
            var inside = NewTarget(AtAngle(40f, 8f));   // cone is 45 degrees to each side
            var outside = NewTarget(AtAngle(50f, 8f));

            Tick();

            Assert.That(inside.IsVisible, Is.True, "40 degrees off the aim is inside a 90 degree cone");
            Assert.That(outside.IsVisible, Is.False, "50 degrees off the aim is outside a 90 degree cone");
        }

        [Test]
        public void EnemyOutsideConeAndOutsideNearCircle_IsNotVisible()
        {
            var side = NewTarget(new Vector3(8f, 0f, 0f));
            var behind = NewTarget(new Vector3(0f, 0f, -8f));

            Tick();

            Assert.That(side.IsVisible, Is.False);
            Assert.That(behind.IsVisible, Is.False);
        }

        [Test]
        public void EnemyInsideConeBehindWall_IsNotVisible()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(2f, 4f, 1f));
            var hidden = NewTarget(new Vector3(0f, 0f, 7f));
            var beside = NewTarget(new Vector3(6f, 0f, 7f)); // inside the cone, wall does not cover it

            Tick();

            Assert.That(hidden.IsVisible, Is.False, "the wall is between the eye and the enemy");
            Assert.That(beside.IsVisible, Is.True, "the wall does not cover this line of sight");
        }

        [Test]
        public void EnemyDirectlyBehindSourceInsideNearCircle_IsVisible()
        {
            var target = NewTarget(new Vector3(0f, 0f, -1.2f));

            Tick();

            Assert.That(target.IsVisible, Is.True);
        }

        [Test]
        public void EnemyBesideSourceInsideNearCircle_IsVisible()
        {
            var target = NewTarget(new Vector3(1.5f, 0f, 0f));

            Tick();

            Assert.That(target.IsVisible, Is.True);
        }

        [Test]
        public void EnemyBehindSourceJustOutsideNearCircle_IsNotVisible()
        {
            var target = NewTarget(new Vector3(0f, 0f, -(NearRadius + 1.5f)));

            Tick();

            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void EnemyInsideNearCircleBehindWall_IsNotVisible()
        {
            NewWall(new Vector3(0f, 1f, -1f), new Vector3(4f, 4f, 0.2f));
            var target = NewTarget(new Vector3(0f, 0f, -1.6f));

            Tick();

            Assert.That(target.IsVisible, Is.False, "the near circle does not see through occluders");
        }

        [Test]
        public void EnemyBeyondViewDistance_IsNotVisible()
        {
            var inRange = NewTarget(new Vector3(0f, 0f, ViewDistance - 2f));
            var tooFar = NewTarget(new Vector3(0f, 0f, ViewDistance + 3f));

            Tick();

            Assert.That(inRange.IsVisible, Is.True);
            Assert.That(tooFar.IsVisible, Is.False);
        }

        [Test]
        public void VillagerGoldAndLootOutsideCone_AreNotVisible_InsideTheyAre()
        {
            // The package treats every VisibilityTarget the same; these stand in for villager, gold and loot.
            var villager = NewTarget(new Vector3(0f, 0f, 5f), withRenderer: true);
            var gold = NewTarget(new Vector3(0f, 0f, -6f), withRenderer: true);
            var loot = NewTarget(new Vector3(-7f, 0f, 1f), withRenderer: true);

            Tick();

            Assert.That(villager.IsVisible, Is.True);
            Assert.That(gold.IsVisible, Is.False);
            Assert.That(loot.IsVisible, Is.False);
            Assert.That(villager.GetComponentInChildren<Renderer>().enabled, Is.True);
            Assert.That(gold.GetComponentInChildren<Renderer>().enabled, Is.False);
            Assert.That(loot.GetComponentInChildren<Renderer>().enabled, Is.False);
        }

        [Test]
        public void RotatingDirection180Degrees_FlipsVisibility()
        {
            var front = NewTarget(new Vector3(0f, 0f, 6f));
            var back = NewTarget(new Vector3(0f, 0f, -6f));

            Tick();
            Assert.That(front.IsVisible, Is.True);
            Assert.That(back.IsVisible, Is.False);

            Source.Direction = Vector3.back;
            Tick();

            Assert.That(front.IsVisible, Is.False, "the cone no longer covers the old front");
            Assert.That(back.IsVisible, Is.True, "the cone now covers the old back");
        }

        [Test]
        public void Direction_IsFlattenedAndNormalized()
        {
            Source.Direction = new Vector3(0f, 5f, 3f);

            Assert.That(Source.Direction.y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(Source.Direction.magnitude, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Source.Direction.z, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void TargetMovingOutOfCone_BecomesInvisibleOnNextTick()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));
            Tick();
            Assert.That(target.IsVisible, Is.True);

            target.transform.position = new Vector3(9f, 0f, 0f);
            Tick();

            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void NonOccluderLayer_DoesNotBlockSight()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(2f, 4f, 1f), layer: 0);
            var target = NewTarget(new Vector3(0f, 0f, 7f));

            Tick();

            Assert.That(target.IsVisible, Is.True, "a wall on a layer outside VisionConfig.Occluders is ignored");
        }

        [Test]
        public void MultipleSamplePoints_OneVisiblePointIsEnough()
        {
            // Low wall at z=3 (top at 1.5 m) blocks the eye-level ray to the pivot, but not the ray to a point 3 m up.
            NewWall(new Vector3(0f, 0.75f, 3f), new Vector3(4f, 1.5f, 1f));
            var single = NewTarget(new Vector3(0f, 0f, 6f));
            single.SamplePoints = new[] { new Vector3(0f, 1f, 0f) };
            var multi = NewTarget(new Vector3(0f, 0f, 6f));
            multi.SamplePoints = new[] { new Vector3(0f, 1f, 0f), new Vector3(0f, 3f, 0f) };

            Tick();

            Assert.That(single.IsVisible, Is.False, "its only sample point is behind the low wall");
            Assert.That(multi.IsVisible, Is.True, "its high sample point clears the wall");
        }

        [Test]
        public void DefaultSamplePoints_ArePivotAndOneMeterUp()
        {
            var target = NewTarget(Vector3.zero);

            Assert.That(target.SamplePoints, Is.EquivalentTo(new[] { Vector3.zero, Vector3.up }));
        }

        [Test]
        public void TargetsPerFrameZero_EvaluatesAllTargetsInOneTick()
        {
            var targets = new VisibilityTarget[6];
            for (var i = 0; i < targets.Length; i++)
                targets[i] = NewTarget(new Vector3(i - 2.5f, 0f, 8f));

            Tick();

            Assert.That(CountVisible(targets), Is.EqualTo(targets.Length));
        }

        [Test]
        public void TargetsPerFrameCap_SpreadsEvaluationAcrossTicks()
        {
            Config.TargetsPerFrame = 2;
            var targets = new VisibilityTarget[5];
            for (var i = 0; i < targets.Length; i++)
                targets[i] = NewTarget(new Vector3(i - 2f, 0f, 8f));

            Tick();
            Assert.That(CountVisible(targets), Is.EqualTo(2), "first tick evaluates only the cap");

            Tick();
            Assert.That(CountVisible(targets), Is.EqualTo(4));

            Tick();
            Assert.That(CountVisible(targets), Is.EqualTo(5), "round-robin reaches every target after ceil(5/2) ticks");
        }

        [Test]
        public void Tick_WithoutSource_DoesNothingAndDoesNotThrow()
        {
            Vision.SetSource(null);
            var target = NewTarget(new Vector3(0f, 0f, 6f));

            Assert.DoesNotThrow(Tick);
            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void CanSee_FollowsTheSameRulesAsTargets()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(2f, 4f, 1f));

            Assert.That(Source.CanSee(new Vector3(6f, 1f, 7f)), Is.True, "inside the cone, uncovered");
            Assert.That(Source.CanSee(new Vector3(0f, 1f, 7f)), Is.False, "behind the wall");
            Assert.That(Source.CanSee(new Vector3(0f, 1f, -1f)), Is.True, "near circle behind the source");
            Assert.That(Source.CanSee(new Vector3(0f, 1f, -8f)), Is.False, "behind, outside the near circle");
            Assert.That(Source.CanSee(new Vector3(0f, 1f, ViewDistance + 5f)), Is.False, "beyond the view distance");
        }
    }
}
