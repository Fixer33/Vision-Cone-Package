using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>
    /// Cost of the vision system with 100 targets (2 sample points each) and 30 occluder boxes.
    /// Logs the average main-thread ms per frame with AutoTick (complete + apply + schedule in LateUpdate) and the
    /// average ms of a synchronous Tick() (includes running the raycast jobs to completion).
    /// </summary>
    [Category("Perf")]
    public class VisionPerfTests
    {
        private const int OccluderLayer = 4;
        private const int TargetCount = 100;
        private const int OccluderCount = 30;
        private const int WarmupFrames = 10;
        private const int MeasuredFrames = 120;

        private readonly List<Object> _created = new();

        [TearDown]
        public void DestroyCreated()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null)
                    Object.Destroy(_created[i]);
            _created.Clear();
        }

        [UnityTest]
        public IEnumerator HundredTargets_ThirtyOccluders_LogsMillisecondsPerFrame()
        {
            var config = VisionConfig.Create(occluders: 1 << OccluderLayer);
            _created.Add(config);

            var random = new System.Random(1234);
            float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

            for (var i = 0; i < OccluderCount; i++)
            {
                var wall = new GameObject("occluder");
                _created.Add(wall);
                wall.layer = OccluderLayer;
                wall.transform.SetPositionAndRotation(
                    new Vector3(Range(-20f, 20f), 1.5f, Range(-20f, 20f)),
                    Quaternion.Euler(0f, Range(0f, 180f), 0f));
                wall.AddComponent<BoxCollider>().size = new Vector3(Range(1f, 5f), 3f, Range(0.3f, 3f));
            }

            var targets = new List<VisibilityTarget>();
            for (var i = 0; i < TargetCount; i++)
            {
                var go = new GameObject("target");
                _created.Add(go);
                go.transform.position = new Vector3(Range(-18f, 18f), 0f, Range(-18f, 18f));
                targets.Add(go.AddComponent<VisibilityTarget>());
            }

            var sourceObject = new GameObject("source");
            _created.Add(sourceObject);
            var source = sourceObject.AddComponent<VisionSource>();
            source.Config = config;

            var systemObject = new GameObject("system");
            _created.Add(systemObject);
            var system = systemObject.AddComponent<VisionSystem>();
            system.SetSource(source);
            system.AutoTick = true;
            Physics.SyncTransforms();

            var angle = 0f;
            for (var frame = 0; frame < WarmupFrames + MeasuredFrames; frame++)
            {
                if (frame == WarmupFrames)
                {
                    system.AutoTickMilliseconds = 0;
                    system.AutoTickFrames = 0;
                }
                angle += 3f;
                source.Direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                yield return null;
            }

            var autoTickMs = system.AutoTickMilliseconds / Mathf.Max(1, system.AutoTickFrames);
            var measuredFrames = system.AutoTickFrames;

            system.AutoTick = false;
            var stopwatch = Stopwatch.StartNew();
            for (var i = 0; i < MeasuredFrames; i++)
            {
                angle += 3f;
                source.Direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                system.Tick();
            }
            stopwatch.Stop();
            var syncTickMs = stopwatch.Elapsed.TotalMilliseconds / MeasuredFrames;

            var visible = 0;
            foreach (var target in targets)
                if (target.IsVisible)
                    visible++;

            var message = $"[VisionCone perf] {TargetCount} targets x2 points, {OccluderCount} occluders: " +
                          $"AutoTick main thread {autoTickMs:F3} ms/frame over {measuredFrames} frames; " +
                          $"synchronous Tick {syncTickMs:F3} ms; visible now {visible}";
            Debug.Log(message);

            Assert.That(measuredFrames, Is.GreaterThanOrEqualTo(MeasuredFrames - 1));
            Assert.That(source.VisibleAreaMesh.vertexCount, Is.GreaterThan(0));
            Assert.Pass(message);
        }
    }
}
