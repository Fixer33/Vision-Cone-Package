using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// Evaluates every enabled <see cref="VisibilityTarget"/> against one <see cref="VisionSource"/>.
    /// Per tick: a Burst job runs the cone / near-circle test for all sample points, one batched
    /// <c>RaycastCommand</c> job casts eye-to-point rays for the survivors, results are applied to the targets,
    /// and the visible-area mesh of the source is rebuilt (its mesh rays go in the same batch).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]
    public sealed class VisionSystem : MonoBehaviour
    {
        private static readonly ProfilerMarker ApplyMarker = new("VisionSystem.Apply");
        private static readonly ProfilerMarker ScheduleMarker = new("VisionSystem.Schedule");

        [SerializeField] private bool _autoTick = true;
        [SerializeField] private VisionSource _source;

        private VisionBatch _batch;
        private int _cursor;

        /// <summary>Main-thread time spent in <see cref="LateUpdate"/> (complete, apply, schedule), summed. For perf tests.</summary>
        internal double AutoTickMilliseconds;

        /// <summary>Number of <see cref="LateUpdate"/> calls summed in <see cref="AutoTickMilliseconds"/>.</summary>
        internal int AutoTickFrames;

        /// <summary>
        /// When true (default) the system ticks itself every frame in Play Mode: in LateUpdate it applies the batch
        /// scheduled one frame earlier, then schedules the next one (results one frame late, no main-thread stall).
        /// Set false to drive it with <see cref="Tick"/>; a batch still in flight is applied at once.
        /// </summary>
        public bool AutoTick
        {
            get => _autoTick;
            set
            {
                _autoTick = value;
                if (!value)
                    _batch?.CompleteAndApply();
            }
        }

        /// <summary>The viewer being evaluated, or null.</summary>
        public VisionSource Source => _source;

        /// <summary>Sets the viewer. Null stops evaluation; targets keep their last state.</summary>
        public void SetSource(VisionSource source) => _source = source;

        /// <summary>
        /// Evaluates now and completes the jobs synchronously: when it returns, <see cref="VisibilityTarget.IsVisible"/>
        /// and <see cref="VisionSource.VisibleAreaMesh"/> are up to date. Evaluates at most
        /// <see cref="VisionConfig.TargetsPerFrame"/> targets per call (0 = all), continuing round-robin where the
        /// previous call stopped; targets not evaluated keep their last state. Does nothing without a source or config.
        /// Call <c>Physics.SyncTransforms()</c> first when transforms moved in the same frame.
        /// </summary>
        public void Tick()
        {
            if (ScheduleNext())
                _batch.CompleteAndApply();
        }

        private void LateUpdate()
        {
            if (!_autoTick || !Application.isPlaying)
                return;

            var started = Stopwatch.GetTimestamp();
            if (_batch != null)
            {
                using (ApplyMarker.Auto())
                    _batch.CompleteAndApply();
            }
            using (ScheduleMarker.Auto())
                ScheduleNext();
            AutoTickMilliseconds += (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            AutoTickFrames++;
        }

        /// <summary>Applies any pending batch, then schedules a new one. False when there is nothing to evaluate.</summary>
        private bool ScheduleNext()
        {
            _batch?.CompleteAndApply();
            if (_source == null || _source.Config == null)
                return false;

            var targets = VisibilityTarget.All;
            var total = targets.Count;
            var cap = _source.Config.TargetsPerFrame;
            int start, count;
            if (cap > 0 && cap < total)
            {
                start = _cursor % total;
                count = cap;
                _cursor = (start + count) % total;
            }
            else
            {
                start = 0;
                count = total;
                _cursor = 0;
            }

            _batch ??= new VisionBatch();
            return _batch.Schedule(_source, targets, start, count);
        }

        private void OnDisable() => DisposeBatch();

        private void OnDestroy() => DisposeBatch();

        private void DisposeBatch()
        {
            _batch?.Dispose();
            _batch = null;
        }
    }
}
