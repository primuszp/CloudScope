using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CloudScope.Selection
{
    public sealed class SelectionPreviewWorker : IDisposable
    {
        private readonly object _gate = new();
        private CancellationTokenSource? _cts;
        private Func<CancellationToken, PreviewResult>? _pendingWork;
        private Task? _runner;
        private PreviewResult? _latest;
        private bool _dirty;
        private bool _disposed;

        /// <summary>
        /// The points a preview highlights, and which of them the volume caught.
        /// </summary>
        /// <remarks>
        /// The array travels with the indices because an out-of-core preview has no cloud in
        /// memory to index into — it reads the points it found and hands them over together.
        /// For an in-memory cloud the array is simply the cloud itself.
        /// </remarks>
        public readonly record struct PreviewResult(PointData[] Points, IReadOnlyList<int> Indices);

        public void Request(IPointSelectionQuery query, PointData[] points)
            => Request(token => new PreviewResult(points, query.Resolve(points, token)));

        /// <summary>
        /// Runs <paramref name="resolve"/> off the interaction thread, cancelling whatever it
        /// replaces. Only the newest request survives, so dragging a gizmo does not queue up a
        /// backlog of selections nobody will look at.
        /// </summary>
        public void Request(Func<CancellationToken, PreviewResult> resolve)
        {
            lock (_gate)
            {
                if (_disposed) return;
                _pendingWork = resolve;
                _cts?.Cancel();
                _runner ??= Task.Run(ProcessRequests);
            }
        }

        public bool IsRunning
        {
            get { lock (_gate) return _runner != null; }
        }

        public bool HasUnreadResult
        {
            get { lock (_gate) return _dirty; }
        }

        private void ProcessRequests()
        {
            while (true)
            {
                Func<CancellationToken, PreviewResult> resolve;
                using var cts = new CancellationTokenSource();
                lock (_gate)
                {
                    if (_pendingWork == null)
                    {
                        _runner = null;
                        return;
                    }

                    resolve = _pendingWork;
                    _pendingWork = null;
                    _cts = cts;
                }

                PreviewResult? result = null;
                try
                {
                    result = resolve(cts.Token);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError($"Selection preview failed: {ex}");
                }

                lock (_gate)
                {
                    if (!cts.IsCancellationRequested)
                    {
                        _latest = result;
                        _dirty = true;
                    }
                    _cts = null;
                }
            }
        }

        public bool TryTakeLatest(out PreviewResult? result)
        {
            lock (_gate)
            {
                result = _latest;
                if (!_dirty)
                    return false;

                _dirty = false;
                return true;
            }
        }

        public void Clear(bool waitForCompletion = false)
        {
            Task? runner;
            lock (_gate)
            {
                _pendingWork = null;
                _cts?.Cancel();
                runner = _runner;
                if (_latest != null)
                {
                    _latest = null;
                    _dirty = true;
                }
            }

            // A source being closed must outlive the last read of its mapped point file.
            if (waitForCompletion) runner?.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            lock (_gate) _disposed = true;
            Clear(waitForCompletion: true);
        }
    }
}
