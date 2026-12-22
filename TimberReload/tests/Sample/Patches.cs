namespace Sample;

/// <summary>A stand-in for a mod's patch class. Each loaded copy tags results with its own revision.</summary>
public static class Patches
{
    public static void Postfix(ref string __result) => __result += "+" + typeof(Patches).Assembly.GetName().Version.Revision;
}
