using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BeaverBreeze.Editor {
  /// <summary>
  /// Builds the compute shaders into one asset bundle per platform, written to ../mod/Shaders/
  /// (deployed with the mod by `dotnet build`). Command line:
  ///   Unity.exe -batchmode -quit -projectPath unity -executeMethod BeaverBreeze.Editor.BuildShaderBundles.Build -logFile -
  /// Also in the editor menu: Beaver Breeze > Build shader bundles.
  /// </summary>
  public static class BuildShaderBundles {

    private const string BundleBaseName = "beaverbreeze_shaders";
    private static readonly string[] Assets = {
        "Assets/BeaverBreeze/AirFlow.compute", "Assets/BeaverBreeze/SmogHaze.shader",
        "Assets/BeaverBreeze/AirParticle.shader",
    };

    [MenuItem("Beaver Breeze/Build shader bundles")]
    public static void Build() {
      var output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "mod", "Shaders"));
      Directory.CreateDirectory(output);

      // Compile for every graphics API a player might use: the game runs Direct3D 11 by default,
      // but players can force Direct3D 12 or Vulkan; Macs use Metal.
      PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
      PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
                                     new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12,
                                             GraphicsDeviceType.Vulkan });
      PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);
      PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });

      BuildFor(BuildTarget.StandaloneWindows64, "_win", output);
      BuildFor(BuildTarget.StandaloneOSX, "_mac", output);
      Debug.Log("[BeaverBreeze] Shader bundles written to " + output);
    }

    private static void BuildFor(BuildTarget target, string suffix, string output) {
      var name = BundleBaseName + suffix;
      var temp = Path.Combine(Path.GetTempPath(), "BeaverBreezeBundles", target.ToString());
      if (Directory.Exists(temp)) {
        Directory.Delete(temp, true);
      }
      Directory.CreateDirectory(temp);
      var build = new AssetBundleBuild { assetBundleName = name, assetNames = Assets };
      var manifest = BuildPipeline.BuildAssetBundles(temp, new[] { build },
                                                     BuildAssetBundleOptions.ChunkBasedCompression, target);
      if (manifest == null) {
        throw new Exception("Asset bundle build failed for " + target);
      }
      File.Copy(Path.Combine(temp, name), Path.Combine(output, name), true);
      Debug.Log($"[BeaverBreeze] Built {name} ({new FileInfo(Path.Combine(output, name)).Length} bytes)");
    }

  }
}
