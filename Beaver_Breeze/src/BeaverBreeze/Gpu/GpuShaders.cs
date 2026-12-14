using System;
using System.IO;
using UnityEngine;

namespace BeaverBreeze.Gpu {
  /// <summary>
  /// Loads the shaders from the mod's Shaders/ folder (asset bundles built by unity/ with the game's Unity
  /// version, one per platform): the air-flow compute shader and the air visuals' shaders. The bundle is
  /// opened once per game session and kept: a bundle cannot be loaded twice. If the compute shader is missing
  /// or unsupported, Available is false and Status says why.
  /// </summary>
  public static class GpuShaders {

    private const string BundleBaseName = "beaverbreeze_shaders";

    internal static readonly string[] Kernels = {
        "BuildFacesX", "BuildFacesY", "BuildFacesZ", "ResetFlows", "TransportX", "TransportY", "TransportZ",
        "FlowsX", "FlowsY", "FlowsZ", "UpdatePressure", "SmogStep", "ScatterSources", "ApplyPins",
    };

    /// <summary>The mod folder (set by ModStarter).</summary>
    public static string ModPath { get; set; }

    private static bool _tried;
    private static ComputeShader _airFlow;
    private static bool _bundleTried;
    private static AssetBundle _bundle;
    private static string _bundleStatus;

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
      var bundle = Bundle;
      if (bundle == null) {
        Status = _bundleStatus;
        return null;
      }
      var shader = bundle.LoadAsset<ComputeShader>("AirFlow");
      if (shader == null) {
        Status = "AirFlow compute shader not found in the shader bundle";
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

    /// <summary>The shader bundle, opened on first use (null if missing; the reason is logged).</summary>
    private static AssetBundle Bundle {
      get {
        if (_bundleTried) {
          return _bundle;
        }
        _bundleTried = true;
        var suffix = Application.platform == RuntimePlatform.OSXPlayer ? "_mac" : "_win";
        var path = Path.Combine(ModPath ?? "", "Shaders", BundleBaseName + suffix);
        try {
          if (!File.Exists(path)) {
            _bundleStatus = "shader bundle missing: " + path;
          } else {
            // Read into memory, so the file stays unlocked: a build can replace it while the game runs.
            _bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(path));
            if (_bundle == null) {
              _bundleStatus = "could not open the shader bundle (built with another Unity version?): " + path;
            }
          }
        } catch (Exception e) {
          _bundle = null;
          _bundleStatus = "failed to open the shader bundle: " + e.Message;
        }
        if (_bundle == null) {
          Debug.Log("[BeaverBreeze] " + _bundleStatus);
        }
        return _bundle;
      }
    }

    /// <summary>A render shader from the bundle (e.g. "SmogHaze"), or null if missing or unsupported.</summary>
    public static Shader RenderShader(string assetName) {
      Shader shader = null;
      try {
        shader = Bundle?.LoadAsset<Shader>(assetName);
      } catch (Exception e) {
        Debug.Log($"[BeaverBreeze] shader {assetName}: {e.Message}");
      }
      if (shader != null && !shader.isSupported) {
        Debug.Log($"[BeaverBreeze] shader {assetName} not supported on {SystemInfo.graphicsDeviceType}");
        return null;
      }
      if (shader == null) {
        Debug.Log($"[BeaverBreeze] shader {assetName} not found in the shader bundle (rebuild the bundles)");
      }
      return shader;
    }

  }
}
