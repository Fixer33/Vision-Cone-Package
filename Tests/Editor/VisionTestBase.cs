using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Fixer33.VisionCone.Tests
{
    /// <summary>
    /// Builds a source at the origin facing +Z with a manually ticked system, and destroys everything after each test.
    /// Layer 4 ("Water") is the occluder layer; Default is a non-occluder layer.
    /// </summary>
    public abstract class VisionTestBase
    {
        protected const int OccluderLayer = 4;
        protected const float ConeAngle = 90f;      // 45 degrees to each side
        protected const float ViewDistance = 15f;
        protected const float NearRadius = 2f;

        private readonly List<Object> _created = new();

        protected VisionConfig Config { get; private set; }
        protected VisionSource Source { get; private set; }
        protected VisionSystem Vision { get; private set; }

        [SetUp]
        public void BuildRig()
        {
            Config = Track(VisionConfig.Create(
                coneAngle: ConeAngle,
                viewDistance: ViewDistance,
                nearRadius: NearRadius,
                occluders: 1 << OccluderLayer,
                eyeHeight: 1f,
                meshRayCount: 90,
                targetsPerFrame: 0));

            var sourceObject = NewObject("source");
            sourceObject.transform.position = Vector3.zero;
            Source = sourceObject.AddComponent<VisionSource>();
            Source.Config = Config;
            Source.Direction = Vector3.forward;

            Vision = NewObject("system").AddComponent<VisionSystem>();
            Vision.AutoTick = false;
            Vision.SetSource(Source);
        }

        [TearDown]
        public void DestroyCreated()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null)
                    Object.DestroyImmediate(_created[i]);
            _created.Clear();
        }

        protected T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }

        protected GameObject NewObject(string name) => Track(new GameObject(name));

        /// <summary>Creates a target at a position, with one child renderer when asked.</summary>
        protected VisibilityTarget NewTarget(Vector3 position, bool withRenderer = false)
        {
            var go = NewObject("target");
            go.transform.position = position;
            if (withRenderer)
            {
                var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(visual.GetComponent<Collider>());
                visual.transform.SetParent(go.transform, false);
            }
            return go.AddComponent<VisibilityTarget>();
        }

        /// <summary>A box collider on the given layer. Centre and size are in world units.</summary>
        protected GameObject NewWall(Vector3 center, Vector3 size, int layer = OccluderLayer)
        {
            var go = NewObject("wall");
            go.layer = layer;
            go.transform.position = center;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// <summary>Syncs physics and evaluates once (what the game does each frame, synchronously).</summary>
        protected void Tick()
        {
            Physics.SyncTransforms();
            Vision.Tick();
        }

        protected static int CountVisible(IEnumerable<VisibilityTarget> targets)
        {
            var count = 0;
            foreach (var target in targets)
                if (target.IsVisible)
                    count++;
            return count;
        }

        protected static Vector3 AtAngle(float degreesFromForward, float distance) =>
            Quaternion.Euler(0f, degreesFromForward, 0f) * Vector3.forward * distance;
    }
}
