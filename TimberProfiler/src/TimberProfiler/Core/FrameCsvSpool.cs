using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace TimberProfiler.Core {
  // A bounded queue keeps disk writes off the frame callback. Backpressure is reported by Submit.
  internal sealed class FrameCsvSpool : IDisposable {
    private readonly BlockingCollection<string> _chunks = new BlockingCollection<string>(8);
    private readonly Task _writer;
    private readonly string _temporaryPath;
    private bool _completed;
    private long _writeTicks;
    public long WriteTicks => Interlocked.Read(ref _writeTicks);

    public FrameCsvSpool(string temporaryPath, string header) {
      _temporaryPath = temporaryPath;
      _writer = Task.Run(() => {
        using (var output = new StreamWriter(new FileStream(_temporaryPath, FileMode.CreateNew,
            FileAccess.Write, FileShare.None))) {
          foreach (var chunk in _chunks.GetConsumingEnumerable()) {
            var started = Stopwatch.GetTimestamp();
            output.Write(chunk);
            Interlocked.Add(ref _writeTicks, Stopwatch.GetTimestamp() - started);
          }
          var flushStarted = Stopwatch.GetTimestamp();
          output.Flush();
          Interlocked.Add(ref _writeTicks, Stopwatch.GetTimestamp() - flushStarted);
        }
      });
      Submit(header);
    }

    public void Submit(string chunk) {
      if (_completed) throw new InvalidOperationException("CSV spool is closed.");
      for (var attempt = 0; attempt < 20; attempt++) {
        if (_writer.IsFaulted) _writer.GetAwaiter().GetResult();
        if (_chunks.TryAdd(chunk, 50)) return;
      }
      throw new TimeoutException("CSV writer did not drain its bounded queue within one second.");
    }

    public void CompleteTo(string destination) {
      Complete();
      _writer.GetAwaiter().GetResult();
      File.Move(_temporaryPath, destination);
    }

    private void Complete() {
      if (_completed) return;
      _completed = true;
      _chunks.CompleteAdding();
    }

    public void Dispose() {
      Complete();
      try { _writer.GetAwaiter().GetResult(); }
      finally {
        _chunks.Dispose();
        if (File.Exists(_temporaryPath)) File.Delete(_temporaryPath);
      }
    }
  }
}
