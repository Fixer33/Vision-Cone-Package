using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fixer33.VisionCone
{
    /// <summary>
    /// Put on every actor or item that must only be visible inside the view cone (enemies, characters, pickups).
    /// Enabled targets are listed in <see cref="All"/> and evaluated by <see cref="VisionSystem"/>.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class VisibilityTarget : MonoBehaviour
    {
        private static readonly List<VisibilityTarget> AllTargets = new();

        [SerializeField] private Vector3[] _samplePoints = { Vector3.zero, Vector3.up };
        [SerializeField] private bool _toggleRenderers = true;

        private int _index = -1;
        private bool _visionResult;
        private bool _isVisible;
        private HashSet<object> _forceKeys;
        private readonly List<Renderer> _hiddenRenderers = new();
        private bool _renderersHidden;

        /// <summary>All enabled targets. A target leaves the list when disabled or destroyed.</summary>
        public static IReadOnlyList<VisibilityTarget> All => AllTargets;

        /// <summary>
        /// Result of the last evaluation. False until the first evaluation (in Play Mode renderers start hidden).
        /// True while any <see cref="ForceVisible"/> key is held.
        /// </summary>
        public bool IsVisible => _isVisible;

        /// <summary>
        /// Points to test, in the target local space. The target is visible when ANY point passes (angle, distance, no occluder).
        /// Default: the pivot and one meter up, (0,0,0) and (0,1,0). Setting null restores the default; an empty array
        /// means the target is only visible while forced.
        /// </summary>
        public Vector3[] SamplePoints
        {
            get => _samplePoints;
            set => _samplePoints = value ?? new[] { Vector3.zero, Vector3.up };
        }

        internal Vector3[] SamplePointsRaw => _samplePoints;

        /// <summary>
        /// When true (default), child renderers are disabled while not visible and enabled when visible. When false,
        /// renderers are never touched (renderers this component hid are re-enabled when it is switched off).
        /// </summary>
        public bool ToggleRenderers
        {
            get => _toggleRenderers;
            set
            {
                if (_toggleRenderers == value)
                    return;
                _toggleRenderers = value;
                if (!value)
                    ShowHiddenRenderers();
                else if (Application.isPlaying)
                    SyncRenderers();
            }
        }

        /// <summary>
        /// Makes the target visible regardless of the cone (for example a character being escorted). Each distinct key
        /// counts once; the target stays forced until every key was released.
        /// </summary>
        public void ForceVisible(object key)
        {
            _forceKeys ??= new HashSet<object>();
            if (_forceKeys.Add(key))
                Refresh();
        }

        /// <summary>Removes a key added by <see cref="ForceVisible"/>. Unknown keys are ignored. Once no key is left, visibility follows the evaluation again.</summary>
        public void ReleaseForceVisible(object key)
        {
            if (_forceKeys != null && _forceKeys.Remove(key))
                Refresh();
        }

        /// <summary>
        /// Puts the target back to its "never evaluated" state: releases every <see cref="ForceVisible"/> key, clears the last evaluation (<see cref="IsVisible"/> false) and hides the
        /// renderers again (in Play Mode). For pooled objects that start a new life: <c>OnEnable</c> would otherwise show the renderers with the visible state of the last life.
        /// Raises <see cref="VisibilityChanged"/>(false) when it was visible.
        /// </summary>
        public void ResetVisibility()
        {
            _forceKeys?.Clear();
            _visionResult = false;
            var wasVisible = _isVisible;
            _isVisible = false;
            if (Application.isPlaying)
                SyncRenderers();
            if (wasVisible)
                RaiseChanged(false);
        }

        /// <summary>Raised when <see cref="IsVisible"/> changes (not on every evaluation).</summary>
        public event Action<bool> VisibilityChanged;

        /// <summary>Applied by <see cref="VisionSystem"/> with the evaluation result of one tick.</summary>
        internal void ApplyEvaluation(bool visibleByVision)
        {
            _visionResult = visibleByVision;
            Refresh();
            SyncRenderers();
        }

        private void OnEnable()
        {
            if (_index < 0)
            {
                _index = AllTargets.Count;
                AllTargets.Add(this);
            }
            // Never touch renderers in edit mode outside an evaluation (it would be saved into scenes and prefabs).
            if (Application.isPlaying)
                SyncRenderers();
        }

        private void OnDisable()
        {
            if (_index >= 0 && _index < AllTargets.Count && AllTargets[_index] == this)
            {
                var last = AllTargets.Count - 1;
                var moved = AllTargets[last];
                AllTargets[_index] = moved;
                moved._index = _index;
                AllTargets.RemoveAt(last);
            }
            else
            {
                AllTargets.Remove(this);
            }
            _index = -1;
            ShowHiddenRenderers();
        }

        private void Refresh()
        {
            var visible = _visionResult || (_forceKeys != null && _forceKeys.Count > 0);
            if (visible == _isVisible)
                return;
            _isVisible = visible;
            SyncRenderers();
            RaiseChanged(visible);
        }

        private void SyncRenderers()
        {
            if (!_toggleRenderers)
                return;
            if (_isVisible)
                ShowHiddenRenderers();
            else
                HideRenderers();
        }

        private void HideRenderers()
        {
            if (_renderersHidden)
                return;
            _renderersHidden = true;
            GetComponentsInChildren(true, _hiddenRenderers);
            var kept = 0;
            for (var i = 0; i < _hiddenRenderers.Count; i++)
            {
                var renderer = _hiddenRenderers[i];
                if (!renderer.enabled)
                    continue;
                renderer.enabled = false;
                _hiddenRenderers[kept++] = renderer;
            }
            _hiddenRenderers.RemoveRange(kept, _hiddenRenderers.Count - kept);
        }

        private void ShowHiddenRenderers()
        {
            if (!_renderersHidden)
                return;
            _renderersHidden = false;
            for (var i = 0; i < _hiddenRenderers.Count; i++)
                if (_hiddenRenderers[i] != null)
                    _hiddenRenderers[i].enabled = true;
            _hiddenRenderers.Clear();
        }

        private void RaiseChanged(bool visible) => VisibilityChanged?.Invoke(visible);
    }
}
