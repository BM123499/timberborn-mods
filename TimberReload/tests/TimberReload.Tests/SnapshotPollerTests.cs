using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using TimberReload.Core;
using Xunit;

public class SnapshotPollerTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(5);

    private static IReadOnlyDictionary<string, string> Snap(string hash) =>
        new Dictionary<string, string> { ["Mod.dll"] = hash };

    private static T WaitFor<T>(Func<(bool ok, T value)> probe)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            var (ok, value) = probe();
            if (ok)
            {
                return value;
            }

            Thread.Sleep(2);
        }

        throw new TimeoutException();
    }

    [Fact]
    public void TryTake_GivesTheNewestSnapshotOnce()
    {
        using var poller = new SnapshotPoller(new[] { "a" }, Fast, _ => Snap("one"));

        var first = WaitFor(() => (poller.TryTake("a", out var s), s));

        Assert.Equal("one", first["Mod.dll"]);
    }

    [Fact]
    public void TryTake_IsEmptyUntilAFreshPollArrives()
    {
        var gate = new SemaphoreSlim(0);
        var polls = 0;
        using var poller = new SnapshotPoller(new[] { "a" }, Fast, _ =>
        {
            gate.Wait();
            return Snap("n" + ++polls);
        });

        Assert.False(poller.TryTake("a", out _));
        gate.Release();
        var first = WaitFor(() => (poller.TryTake("a", out var s), s));
        Assert.Equal("n1", first["Mod.dll"]);
        Assert.False(poller.TryTake("a", out _));
        gate.Release();
        var second = WaitFor(() => (poller.TryTake("a", out var s), s));
        Assert.Equal("n2", second["Mod.dll"]);
    }

    [Fact]
    public void TryTake_PassesOnAnUnreadableFolderAsNull()
    {
        using var poller = new SnapshotPoller(new[] { "a" }, Fast, _ => null);

        var snapshot = WaitFor(() => (poller.TryTake("a", out var s), s));

        Assert.Null(snapshot);
    }

    [Fact]
    public void ABrokenPoll_DoesNotEndThePolling()
    {
        var calls = 0;
        using var poller = new SnapshotPoller(new[] { "a" }, Fast, _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new InvalidOperationException("boom");
            }

            return Snap("ok");
        });

        var snapshot = WaitFor(() => (poller.TryTake("a", out var s), s));

        Assert.Equal("ok", snapshot["Mod.dll"]);
    }

    [Fact]
    public void EachFolderIsPolledOnItsOwn()
    {
        using var poller = new SnapshotPoller(new[] { "a", "b" }, Fast, folder => Snap(folder));

        var a = WaitFor(() => (poller.TryTake("a", out var s), s));
        var b = WaitFor(() => (poller.TryTake("b", out var s), s));

        Assert.Equal("a", a["Mod.dll"]);
        Assert.Equal("b", b["Mod.dll"]);
    }

    [Fact]
    public void Dispose_StopsThePolling()
    {
        var calls = 0;
        var poller = new SnapshotPoller(new[] { "a" }, Fast, _ =>
        {
            Interlocked.Increment(ref calls);
            return Snap("x");
        });
        WaitFor(() => (poller.TryTake("a", out var s), s));

        poller.Dispose();
        var after = Volatile.Read(ref calls);
        Thread.Sleep(50);

        Assert.Equal(after, Volatile.Read(ref calls));
    }
}
