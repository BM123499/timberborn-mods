using System;
using System.IO;
using System.Reflection;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class HotMethodCacheTests {
  [Fact]
  public void SavesExactMethodsAndClearAllowsRechecking() {
    var folder = Path.Combine(Path.GetTempPath(), "TimberProfilerTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(folder, "hot-methods.txt");
    var hot = typeof(HotMethodCacheTests).GetMethod(nameof(HotMethod), BindingFlags.NonPublic | BindingFlags.Instance);
    var other = typeof(HotMethodCacheTests).GetMethod(nameof(OtherMethod), BindingFlags.NonPublic | BindingFlags.Instance);
    try {
      var cache = new HotMethodCache(path);
      Assert.True(cache.Add(hot));
      Assert.False(cache.Add(hot));
      cache.Save();

      var reloaded = new HotMethodCache(path);
      reloaded.Load();
      Assert.True(reloaded.Contains(hot));
      Assert.False(reloaded.Contains(other));
      reloaded.Clear();
      Assert.False(File.Exists(path));

      var afterReset = new HotMethodCache(path);
      afterReset.Load();
      Assert.False(afterReset.Contains(hot));
    } finally {
      if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }
  }

  private void HotMethod() { }
  private void OtherMethod() { }
}
