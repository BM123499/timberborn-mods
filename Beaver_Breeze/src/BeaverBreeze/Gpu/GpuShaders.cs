using System;
using System.IO;
using UnityEngine;

namespace BeaverBreeze.Gpu {
  /// <summary>
  /// Loads the compute shaders from the mod's Shaders/ folder (asset bundles built by unity/ with the
  /// game's Unity version, one per platform). Loaded once per game session and kept: a bundle cannot be
  /// loaded twice. If anything is missing or unsupported, Available is false and Status says why.
  /// </summary>
  public static class GpuShaders {

    private const string BundleBaseName = "beaverbreeze_shaders";

    internal static readonly string[] Kernels = {
        "BuildFacesX", "BuildFacesY", "BuildFacesZ", "ResetFlows", "TransportX", "TransportY", "TransportZ",
        "FlowsX", "FlowsY", "FlowsZ", "UpdatePressure", "SmogStep", "ScatterSources",
    };

    /// <summary>The mod folder (set by ModStarter).</summary>
    public static string ModPath { get; set; }

    private static bool _tried;
    private static ComputeShader _airFlow;

    public static string Status { get; private set; } = "not loaded yet";

    public static bool Available => AirFlow != null;

    public static ComputeShader AirFlow {
      get {
        if (!_tried) {
          _tried = true;
          try {
            _airFlow = Load();
          } catch (Exception e) {
            _airFlow = null;
            Status = "failed to load: " + e.Message;
          }
          Debug.Log("[BeaverBreeze] GPU air flow: " + Status);
        }
        return _airFlow;
      }
    }

    private static ComputeShader Load() {
      if (!SystemInfo.supportsComputeShaders) {
        Status = $"not supported by the graphics device ({SystemInfo.graphicsDeviceType})";
        return null;
      }
      if (!SystemInfo.supportsAsyncGPUReadback) {
        Status = $"no asynchronous GPU readback on this device ({SystemInfo.graphicsDeviceType})";
        return null;
      }
      var suffix = Application.platform == RuntimePlatform.OSXPlayer ? "_mac" : "_win";
      var path = Path.Combine(ModPath ?? "", "Shaders", BundleBaseName + suffix);
      if (!File.Exists(path)) {
        Status = "shader bundle missing: " + path;
        return null;
      }
      var bundle = AssetBundle.LoadFromFile(path);
      if (bundle == null) {
        Status = "could not open the shader bundle (built with another Unity version?): " + path;
        return null;
      }
      var shader = bundle.LoadAsset<ComputeShader>("AirFlow");
      if (shader == null) {
        Status = "AirFlow compute shader not found in " + path;
        return null;
      }
      foreach (var kernel in Kernels) {
        if (!shader.HasKernel(kernel)) {
          Status = $"kernel {kernel} missing (stale shader bundle?)";
          return null;
        }
        if (!shader.IsSupported(shader.FindKernel(kernel))) {
          Status = $"kernel {kernel} not supported on {SystemInfo.graphicsDeviceType}";
          return null;
        }
      }
      Status = $"ready on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})";
      return shader;
    }

  }
}
