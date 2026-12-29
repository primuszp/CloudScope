using System;
using CloudScope.Commands;
using System.Collections.Generic;

namespace CloudScope.Labeling
{
    /// <summary>
    /// Stores point-index → annotation mappings with undo support.
    /// Fires <see cref="LabelsChanged"/> whenever the label set is mutated
    /// so that the highlight renderer can rebuild its GPU buffer.
    /// </summary>
    public sealed class LabelManager(bool trackLocalHistory = true)
    {
        // ── Primary storage ──────────────────────────────────────────────────
        private readonly Dictionary<int, PointAnnotation> _annotations = new();

        // ── Undo stack ───────────────────────────────────────────────────────
        private readonly List<LabelAction> _undoStack = new();
        private readonly List<LabelAction> _redoStack = new();
        private const int MaxUndoDepth = 200;
        private long _revision, _savedRevision, _nextRevision;
        public long Revision => _revision;
        public bool HasUnsavedChanges => _revision != _savedRevision;
        public void MarkSaved() => _savedRevision = _revision;

        /// <summary>Raised after any mutation (apply / undo / clear / load).</summary>
        public event Action? LabelsChanged;

        /// <summary>
        /// Raised when a new reversible label change is made. The viewer records one undo
        /// action per raise, which is how a labelling command becomes a single undo step.
        /// </summary>
        public event Action<IUndoableAction>? ActionRecorded;

        // ── Public API ───────────────────────────────────────────────────────

        /// <summary>Read-only view of all current annotations.</summary>
        public IReadOnlyDictionary<int, PointAnnotation> AllAnnotations => _annotations;

        /// <summary>Number of annotated points.</summary>
        public int Count => _annotations.Count;

        /// <summary>Returns the label for a point, or null if unlabeled.</summary>
        public string? GetLabel(int pointIndex)
            => _annotations.TryGetValue(pointIndex, out var annotation) ? annotation.LabelName : null;

        /// <summary>Returns the full annotation for a point, or null if unlabeled.</summary>
        public PointAnnotation? GetAnnotation(int pointIndex)
            => _annotations.TryGetValue(pointIndex, out var annotation) ? annotation : null;

        /// <summary>
        /// Apply <paramref name="labelName"/> to every index in <paramref name="pointIndices"/>.
        /// Previous labels (or null for unlabeled) are recorded for undo.
        /// </summary>
        public void ApplyLabel(IReadOnlyCollection<int> pointIndices, string labelName)
            => ApplyAnnotation(pointIndices, new PointAnnotation(labelName, null));

        /// <summary>
        /// Apply <paramref name="annotation"/> to every index in <paramref name="pointIndices"/>.
        /// Previous annotations (or null for unlabeled) are recorded for undo.
        /// </summary>
        public void ApplyAnnotation(IReadOnlyCollection<int> pointIndices, PointAnnotation annotation)
            => Change(pointIndices, annotation);

        /// <summary>Remove labels from a set of points.</summary>
        public void RemoveLabels(IReadOnlyCollection<int> pointIndices) => Change(pointIndices, null);

        private void Change(IReadOnlyCollection<int> pointIndices, PointAnnotation? annotation)
        {
            Dictionary<int, PointAnnotation?>? previous = null;
            foreach (int index in pointIndices)
            {
                var old = GetAnnotation(index);
                if (old == annotation) continue;
                previous ??= new(pointIndices.Count);
                previous[index] = old;
                SetAnnotation(index, annotation);
            }
            if (previous != null) RecordChange(previous);
        }

        public bool Undo() => Replay(_undoStack, _redoStack);
        public bool Redo() => Replay(_redoStack, _undoStack);

        private bool Replay(List<LabelAction> source, List<LabelAction> destination)
        {
            if (source.Count == 0) return false;
            var action = source[^1];
            var inverse = Snapshot(action.Values.Keys);
            source.RemoveAt(source.Count - 1);
            destination.Add(new(inverse, _revision));
            Restore(action.Values, action.Revision);
            return true;
        }

        /// <summary>Clear all labels (pushes one big undo frame).</summary>
        public void ClearAll()
        {
            if (_annotations.Count == 0) return;

            var previous = new Dictionary<int, PointAnnotation?>(_annotations.Count);
            foreach (var (idx, annotation) in _annotations)
                previous[idx] = annotation;

            _annotations.Clear();
            RecordChange(previous);
        }

        /// <summary>
        /// Replace all labels from an external source (e.g. file load).
        /// Clears undo history.
        /// </summary>
        public void LoadFrom(Dictionary<int, string> labels)
        {
            _annotations.Clear();
            foreach (var (idx, lbl) in labels)
                _annotations[idx] = new PointAnnotation(lbl, null);

            ResetHistory();
        }

        /// <summary>
        /// Replace all annotations from an external source (e.g. file load).
        /// Clears undo history.
        /// </summary>
        public void LoadFromAnnotations(Dictionary<int, PointAnnotation> annotations)
        {
            if (!ReferenceEquals(annotations, _annotations))
            {
                _annotations.Clear();
                foreach (var (idx, annotation) in annotations)
                    _annotations[idx] = annotation;
            }

            ResetHistory();
        }

        /// <summary>Clears document state without creating an undo operation.</summary>
        public void Reset()
        {
            _annotations.Clear();
            ResetHistory();
        }

        private void ResetHistory()
        {
            _undoStack.Clear();
            _redoStack.Clear();
            _revision = ++_nextRevision;
            MarkSaved();
            LabelsChanged?.Invoke();
        }

        /// <summary>Retain only changed indices, even when importing a complete annotation file.</summary>
        public void ReplaceAnnotations(IReadOnlyDictionary<int, PointAnnotation> annotations)
        {
            var previous = new Dictionary<int, PointAnnotation?>();
            foreach (var (index, old) in _annotations)
                if (!annotations.TryGetValue(index, out var next) || next != old)
                    previous[index] = old;
            foreach (int index in annotations.Keys)
                if (!_annotations.ContainsKey(index)) previous[index] = null;

            if (previous.Count == 0) return;
            foreach (int index in previous.Keys)
                SetAnnotation(index, annotations.TryGetValue(index, out var next) ? next : null);
            RecordChange(previous);
        }

        private void SetAnnotation(int index, PointAnnotation? annotation)
        {
            if (annotation is { } value) _annotations[index] = value;
            else _annotations.Remove(index);
        }

        private Dictionary<int, PointAnnotation?> Snapshot(IEnumerable<int> indices) =>
            indices.ToDictionary(index => index, GetAnnotation);

        private void Restore(Dictionary<int, PointAnnotation?> snapshot, long revision)
        {
            foreach (var (index, annotation) in snapshot) SetAnnotation(index, annotation);
            _revision = revision;
            LabelsChanged?.Invoke();
        }

        private void RecordChange(Dictionary<int, PointAnnotation?> before)
        {
            long beforeRevision = _revision;
            long afterRevision = _revision = ++_nextRevision;
            if (trackLocalHistory)
            {
                _undoStack.Add(new(before, beforeRevision));
                _redoStack.Clear();
                if (_undoStack.Count > MaxUndoDepth) _undoStack.RemoveAt(0);
            }
            // Command history must remain usable after the local history has been trimmed.
            if (ActionRecorded is { } record)
            {
                // Large segmentations need one compact entry per changed point, without two hash tables.
                var changes = new (int Index, PointAnnotation? Before, PointAnnotation? After)[before.Count];
                int i = 0;
                foreach (var (index, old) in before)
                    changes[i++] = (index, old, GetAnnotation(index));
                record(new DelegateUndoAction("Label change", () => Apply(false), () => Apply(true),
                    256 + (long)changes.Length * 64));

                void Apply(bool forward)
                {
                    foreach (var change in changes)
                        SetAnnotation(change.Index, forward ? change.After : change.Before);
                    _revision = forward ? afterRevision : beforeRevision;
                    LabelsChanged?.Invoke();
                }
            }
            LabelsChanged?.Invoke();
        }

        private sealed record LabelAction(Dictionary<int, PointAnnotation?> Values, long Revision);
    }
}
