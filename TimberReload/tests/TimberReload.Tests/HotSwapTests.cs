using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TimberReload.Core;
using Xunit;

public class HotSwapTests
{
    private static int _builds;

    // Each test gets its own assembly name; builds of one test share it, as two builds of a mod do.
    private static Func<string, Assembly> Mod()
    {
        var name = "Hot" + Interlocked.Increment(ref _builds);
        return source =>
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(name,
                new[] { CSharpSyntaxTree.ParseText("using System; using System.Collections.Generic; " + source) },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: OptimizationLevel.Release));
            var bytes = new MemoryStream();
            var result = compilation.Emit(bytes);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics));
            return Assembly.Load(bytes.ToArray());
        };
    }

    private static int Swap(Assembly running, Assembly next) => HotSwap.Apply(new[] { (running, next) });

    // By reflection, so the test's own code is never compiled against (or inlines) the method.
    private static object Call(Assembly mod, string type, string method, object instance = null) =>
        mod.GetType(type).GetMethod(method).Invoke(instance, null);

    [Fact]
    public void ANewBodyRuns_AndStaticAndInstanceStateStay()
    {
        var build = Mod();
        const string source = "public class C { public static int Total; public int Own; "
            + "public int Step() { Total += 1; Own += 1; return Total * 100 + Own; } }";
        var running = build(source);
        var instance = Activator.CreateInstance(running.GetType("C"));
        Assert.Equal(101, Call(running, "C", "Step", instance));

        var next = build(source.Replace("* 100", "* 1000"));
        Assert.Equal(1, HotSwap.Check(new[] { (running, next) }));
        Assert.Equal(1, running.GetType("C").GetField("Total").GetValue(null));

        var replaced = Swap(running, next);

        Assert.Equal(1, replaced);
        Assert.Equal(2002, Call(running, "C", "Step", instance));
    }

    [Fact]
    public void TheModsOwnTypes_AreTheRunningOnes()
    {
        var build = Mod();
        const string types = "public class Box { public int Value = 7; public static Box Last; } "
            + "public struct Pair { public int A; public int B; } ";
        var running = build(types + "public class C { public static object Run() { return null; } }");
        var next = build(types + "public class C { public static object Run() { "
            + "var list = new List<Box>(); list.Add(new Box()); var pair = new Pair { A = 1, B = 2 }; "
            + "object o = list[0]; Box.Last = (Box)o; "
            + "return o is Box && typeof(Box) == o.GetType() && pair.A + pair.B == 3 ? list[0] : null; } }");

        Swap(running, next);
        var made = Call(running, "C", "Run");

        Assert.Same(running.GetType("Box"), made.GetType());
        Assert.Same(made, running.GetType("Box").GetField("Last").GetValue(null));
    }

    [Fact]
    public void LoopsSwitchesAndCatches_Survive()
    {
        var build = Mod();
        var running = build("public class C { public static int Run() { return 0; } }");
        var next = build("public class Bad : Exception {} " + "public class C { public static int Run() { return 0; } }");
        Assert.Throws<HotSwapRefusedException>(() => Swap(running, next));

        const string body = "public class Bad : Exception {} public class C { public static int Run() {{BODY}} }";
        running = build(body.Replace("{BODY}", "{ return 0; }"));
        next = build(body.Replace("{BODY}", "{ var total = 0; for (var i = 0; i < 6; i++) { switch (i) { "
            + "case 0: total += 1; break; case 1: total += 2; break; case 2: total += 4; break; "
            + "case 3: total += 8; break; default: total += 16; break; } } "
            + "try { throw new Bad(); } catch (Bad) { total += 1000; } finally { total += 10000; } return total; }"));

        Swap(running, next);

        Assert.Equal(11047, Call(running, "C", "Run"));
    }

    [Fact]
    public void ALambdaEditedInPlace_IsReplaced()
    {
        var build = Mod();
        const string source = "public class C { public static int Run(){ var k = 2; Func<int, int> f = x => x * k; "
            + "return f(10); } }";
        var running = build(source);
        Assert.Equal(20, Call(running, "C", "Run"));

        Swap(running, build(source.Replace("x * k", "x + k")));

        Assert.Equal(12, Call(running, "C", "Run"));
    }

    [Fact]
    public void ALaterBuild_ReplacesTheEarlierOne_AndGoingBackWorks()
    {
        var build = Mod();
        const string source = "public class C { public static int Run() { return 1; } }";
        var running = build(source);

        Swap(running, build(source.Replace("1", "2")));
        Swap(running, build(source.Replace("1", "3")));
        Assert.Equal(3, Call(running, "C", "Run"));

        Assert.Equal(1, Swap(running, build(source)));
        Assert.Equal(1, Call(running, "C", "Run"));
    }

    [Fact]
    public void AnUnchangedOpenGenericWithGenericLocals_DoesNotBlockOtherEdits()
    {
        var build = Mod();
        const string source = "public class C { public static T Identity<T>(T value) { "
            + "var list = new List<T>(); try { list.Add(value); return list[0]; } catch (Exception) { return value; } } "
            + "public static string Run() { return VALUE; } }";
        var running = build(source.Replace("VALUE", "null"));
        var next = build(source.Replace("VALUE", "Identity(\"updated\")"));

        Assert.Equal(1, Swap(running, next));
        Assert.Equal("updated", Call(running, "C", "Run"));
    }

    [Fact]
    public void ChangingWhatAnOpenGenericCalls_IsRefused()
    {
        var build = Mod();
        const string source = "public class C { public static T First<T>(T value) => value; "
            + "public static T Second<T>(T value) => default; "
            + "public static T Run<T>(T value) => First(value); }";
        var running = build(source);

        var refusal = Assert.Throws<HotSwapRefusedException>(() =>
            Swap(running, build(source.Replace("=> First(value)", "=> Second(value)"))));

        Assert.Contains("generic code changed: C.Run", refusal.Message);
    }

    [Fact]
    public void AForeignTranspilerPreventsTheWholeSwap()
    {
        var build = Mod();
        const string source = "public class C { public static int A() => 1; public static int B() => 1; }";
        var running = build(source);
        var target = running.GetType("C").GetMethod("B");
        var harmony = new Harmony("TimberReload.Tests.foreign");
        harmony.Patch(target, transpiler: new HarmonyMethod(typeof(HotSwapTests), nameof(ChangeConstant)));
        try
        {
            Assert.Equal(7, Call(running, "C", "B"));

            var next = build(source.Replace("1", "2"));
            var refusal = Assert.Throws<HotSwapRefusedException>(() => HotSwap.Check(new[] { (running, next) }));
            Assert.Throws<HotSwapRefusedException>(() => Swap(running, next));

            Assert.Contains("C.B", refusal.Message);
            Assert.Contains(harmony.Id, refusal.Message);
            Assert.Equal(1, Call(running, "C", "A"));
            Assert.Equal(7, Call(running, "C", "B"));
        }
        finally
        {
            harmony.Unpatch(target, HarmonyPatchType.Transpiler, harmony.Id);
        }
    }

    private static System.Collections.Generic.IEnumerable<CodeInstruction> ChangeConstant(
        System.Collections.Generic.IEnumerable<CodeInstruction> instructions) =>
        instructions.Select(instruction => instruction.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_1
            ? new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_I4_7)
            : instruction);

    [Theory]
    [InlineData("public class C { public int Added; public static int Run() { return 2; } }", "Added")]
    [InlineData("public class C { public static int Run() { return 2; } public void More() {} }", "More")]
    [InlineData("[Obsolete] public class C { public static int Run() { return 2; } }", "Obsolete")]
    public void ADifferentShape_IsRefused_AndNothingChanges(string source, string named)
    {
        var build = Mod();
        var running = build("public class C { public static int Run() { return 1; } }");

        var refusal = Assert.Throws<HotSwapRefusedException>(() => Swap(running, build(source)));

        Assert.Contains(named, refusal.Message);
        Assert.Equal(1, Call(running, "C", "Run"));
    }

    [Theory]
    [InlineData("public class C { public static int X; static C() { X = 1; } }", "X = 1", "X = 2")]
    [InlineData("public class C { public static int X<T>() { return 1; } }", "return 1", "return 2")]
    [InlineData("public class C<T> { public static int X() { return 1; } }", "return 1", "return 2")]
    public void WhatCannotBeSwapped_IsRefused(string source, string before, string after)
    {
        var build = Mod();
        var running = build(source);

        Assert.Throws<HotSwapRefusedException>(() => Swap(running, build(source.Replace(before, after))));
    }

    [Fact]
    public void ARefusalInOneAssembly_LeavesTheOthersAlone()
    {
        var first = Mod();
        var second = Mod();
        var one = first("public class C { public static int Run() { return 1; } }");
        var two = second("public class C { public static int Run() { return 1; } }");

        Assert.Throws<HotSwapRefusedException>(() => HotSwap.Apply(new[]
        {
            (one, first("public class C { public static int Run() { return 2; } }")),
            (two, second("public class D {}"))
        }));

        Assert.Equal(1, Call(one, "C", "Run"));
    }
}
