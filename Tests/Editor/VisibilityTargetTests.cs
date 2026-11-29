using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>VisibilityTarget behaviour: force-visible keys, events, renderer toggling, registry.</summary>
    public class VisibilityTargetTests : VisionTestBase
    {
        private static readonly object KeyA = new object();
        private static readonly object KeyB = new object();

        [Test]
        public void ForceVisible_MakesTargetVisibleOutsideCone_ReleaseHidesItAgain()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f));
            Tick();
            Assert.That(target.IsVisible, Is.False);

            target.ForceVisible(KeyA);
            Tick();
            Assert.That(target.IsVisible, Is.True);

            target.ReleaseForceVisible(KeyA);
            Tick();
            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void ForceVisible_OverridesAnOccluder()
        {
            NewWall(new Vector3(0f, 1f, 3f), new Vector3(4f, 4f, 1f));
            var target = NewTarget(new Vector3(0f, 0f, 7f));
            target.ForceVisible(KeyA);

            Tick();

            Assert.That(target.IsVisible, Is.True);
        }

        [Test]
        public void ForceVisible_WithTwoKeys_StaysVisibleUntilBothAreReleased()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f));
            target.ForceVisible(KeyA);
            target.ForceVisible(KeyB);
            Tick();

            target.ReleaseForceVisible(KeyA);
            Tick();
            Assert.That(target.IsVisible, Is.True, "key B is still held");

            target.ReleaseForceVisible(KeyB);
            Tick();
            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void ReleaseForceVisible_UnknownKey_IsIgnored()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));

            Assert.DoesNotThrow(() => target.ReleaseForceVisible(KeyA));
            Tick();
            Assert.That(target.IsVisible, Is.True, "normal evaluation is unaffected");
        }

        [Test]
        public void IsVisible_BeforeFirstEvaluation_IsFalse()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));

            Assert.That(target.IsVisible, Is.False);
        }

        [Test]
        public void VisibilityChanged_FiresOnlyWhenVisibilityChanges()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f));
            var changes = new List<bool>();
            target.VisibilityChanged += changes.Add;

            Tick();
            Tick();
            Assert.That(changes, Is.Empty, "stayed invisible: no event");

            target.transform.position = new Vector3(0f, 0f, 6f);
            Tick();
            Assert.That(changes, Is.EqualTo(new[] { true }));

            Tick();
            Tick();
            Assert.That(changes, Is.EqualTo(new[] { true }), "stayed visible: no event");

            target.transform.position = new Vector3(0f, 0f, -8f);
            Tick();
            Assert.That(changes, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void VisibilityChanged_FiresForForceVisibleAndRelease()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f));
            Tick();
            var changes = new List<bool>();
            target.VisibilityChanged += changes.Add;

            target.ForceVisible(KeyA);
            Tick();
            target.ReleaseForceVisible(KeyA);
            Tick();

            Assert.That(changes, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void ToggleRenderers_HidesChildRenderersWhenInvisibleAndShowsThemWhenVisible()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f), withRenderer: true);
            var renderer = target.GetComponentInChildren<Renderer>();

            Tick();
            Assert.That(renderer.enabled, Is.False, "outside the cone");

            target.transform.position = new Vector3(0f, 0f, 6f);
            Tick();
            Assert.That(renderer.enabled, Is.True, "inside the cone");

            target.transform.position = new Vector3(0f, 0f, -8f);
            Tick();
            Assert.That(renderer.enabled, Is.False, "left the cone again");
        }

        [Test]
        public void ResetVisibility_ClearsKeysAndResult_AndFiresChanged()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));
            target.ForceVisible(KeyA);
            Tick();
            Assert.That(target.IsVisible, Is.True);
            var changes = new List<bool>();
            target.VisibilityChanged += changes.Add;

            target.ResetVisibility();

            Assert.That(target.IsVisible, Is.False);
            Assert.That(changes, Is.EqualTo(new[] { false }));
            target.ResetVisibility();
            Assert.That(changes, Has.Count.EqualTo(1), "already reset: no second event");
            Tick();
            Assert.That(target.IsVisible, Is.True, "the next evaluation decides again (target is in the cone)");
        }

        [Test]
        public void ToggleRenderersFalse_LeavesRenderersAlone()
        {
            var target = NewTarget(new Vector3(0f, 0f, -8f), withRenderer: true);
            target.ToggleRenderers = false;
            var renderer = target.GetComponentInChildren<Renderer>();

            Tick();

            Assert.That(target.IsVisible, Is.False, "visibility is still evaluated");
            Assert.That(renderer.enabled, Is.True, "but the renderer was not touched");
        }

        [Test]
        public void ToggleRenderers_DefaultIsTrue()
        {
            var target = NewTarget(Vector3.zero);

            Assert.That(target.ToggleRenderers, Is.True);
        }

        [Test]
        public void EnabledTarget_IsListedInAll_DisabledTargetLeaves()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));
            Assert.That(VisibilityTarget.All, Has.Member(target));

            target.enabled = false;
            Assert.That(VisibilityTarget.All, Has.No.Member(target));

            target.enabled = true;
            Assert.That(VisibilityTarget.All, Has.Member(target));
        }

        [Test]
        public void DeactivatedGameObject_LeavesAll()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));

            target.gameObject.SetActive(false);

            Assert.That(VisibilityTarget.All, Has.No.Member(target));
        }

        [Test]
        public void DestroyedTarget_LeavesAll_AndTickDoesNotThrow()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));
            var other = NewTarget(new Vector3(1f, 0f, 6f));

            Object.DestroyImmediate(target.gameObject);

            Assert.That(VisibilityTarget.All, Has.No.Member(target));
            Assert.That(VisibilityTarget.All, Has.Member(other));
            Assert.DoesNotThrow(Tick);
            Assert.That(other.IsVisible, Is.True);
        }

        [Test]
        public void DisabledTarget_IsNotEvaluated()
        {
            var target = NewTarget(new Vector3(0f, 0f, 6f));
            target.enabled = false;

            Tick();

            Assert.That(target.IsVisible, Is.False);
        }
    }
}
