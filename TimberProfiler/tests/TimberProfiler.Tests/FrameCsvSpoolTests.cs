using System;
using System.IO;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameCsvSpoolTests {
  [Fact]
  public void BoundedSpoolWritesOrderedChunksAndMovesOnlyAfterCompletion() {
    var prefix = Path.Combine(Path.GetTempPath(), "TimberProfilerTest_" + Guid.NewGuid().ToString("N"));
    var pending = prefix + ".pending";
    var saved = prefix + ".csv";
    try {
      using (var spool = new FrameCsvSpool(pending, "header\n")) {
        spool.Submit("one\n");
        spool.Submit("two\n");
        spool.CompleteTo(saved);
      }
      Assert.False(File.Exists(pending));
      Assert.Equal("header\none\ntwo\n", File.ReadAllText(saved).Replace("\r\n", "\n"));
    } finally {
      if (File.Exists(saved)) File.Delete(saved);
      if (File.Exists(pending)) File.Delete(pending);
    }
  }
}
