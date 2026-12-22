using System;
using System.Collections.Generic;
using System.Threading;

namespace TimberReload.Core
{
    /// <summary>
    /// Takes a snapshot of each folder on a thread of its own, so the file listing and the opens it costs never land in
    /// a frame. The thread only produces snapshots; what they mean is decided by whoever takes them.
    /// </summary>
    public sealed class SnapshotPoller : IDisposable
    {
        private sealed class Slot
        {
            public IReadOnlyDictionary<string, string> Snapshot;
            public bool Fresh;
        }

        private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>();
        private readonly Func<string, IReadOnlyDictionary<string, string>> _take;
        private readonly Action<Exception> _onError;
        private readonly TimeSpan _interval;
        private readonly ManualResetEventSlim _stop = new ManualResetEventSlim();
        private readonly Thread _thread;

        /// <param name="take">How a folder is read; <see cref="ModSnapshot.Take"/> unless a test supplies its own.</param>
        public SnapshotPoller(IEnumerable<string> folders, TimeSpan interval,
            Func<string, IReadOnlyDictionary<string, string>> take = null, Action<Exception> onError = null)
        {
            foreach (var folder in folders)
            {
                _slots[folder] = new Slot();
            }

            _interval = interval;
            _take = take ?? ModSnapshot.Take;
            _onError = onError;
            _thread = new Thread(Run) { IsBackground = true, Name = "TimberReload watcher" };
            _thread.Start();
        }

        /// <summary>The newest snapshot of a folder, once; false until another poll has finished. Null means a build is writing.</summary>
        public bool TryTake(string folder, out IReadOnlyDictionary<string, string> snapshot)
        {
            var slot = _slots[folder];
            lock (slot)
            {
                snapshot = slot.Snapshot;
                var fresh = slot.Fresh;
                slot.Fresh = false;
                return fresh;
            }
        }

        public void Dispose()
        {
            _stop.Set();
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        private void Run()
        {
            do
            {
                foreach (var pair in _slots)
                {
                    if (_stop.IsSet)
                    {
                        return;
                    }

                    try
                    {
                        var snapshot = _take(pair.Key);
                        lock (pair.Value)
                        {
                            pair.Value.Snapshot = snapshot;
                            pair.Value.Fresh = true;
                        }
                    }
                    catch (Exception e)
                    {
                        // A failed poll is skipped; an unhandled exception on this thread would take the game down.
                        _onError?.Invoke(e);
                    }
                }
            }
            while (!_stop.Wait(_interval));
        }
    }
}
