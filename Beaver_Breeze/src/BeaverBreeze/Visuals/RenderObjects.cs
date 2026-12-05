using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BeaverBreeze.Visuals {
  /// <summary>Small Unity object factories shared by the overlay and the air visuals.</summary>
  internal static class RenderObjects {

    /// <summary>The first of the named shaders that exists, or null.</summary>
    public static Shader FindShader(params string[] names) {
      foreach (var name in names) {
        var shader = Shader.Find(name);
        if (shader != null) {
          return shader;
        }
      }
      return null;
    }

    /// <summary>A child object drawing mesh with material, casting and receiving no shadows.</summary>
    public static GameObject CreateMeshObject(string name, Transform parent, Mesh mesh, Material material) {
      var go = new GameObject(name);
      if (parent != null) {
        go.transform.SetParent(parent, false);
      }
      go.AddComponent<MeshFilter>().sharedMesh = mesh;
      var renderer = go.AddComponent<MeshRenderer>();
      renderer.sharedMaterial = material;
      renderer.shadowCastingMode = ShadowCastingMode.Off;
      renderer.receiveShadows = false;
      return go;
    }

    /// <summary>A clamped, bilinear RGBA texture of w x h with pixel(x, y) (y from the bottom), not readable after.</summary>
    public static Texture2D MakeTexture(string name, int w, int h, Func<int, int, Color32> pixel) {
      var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) {
          name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
      };
      var pixels = new Color32[w * h];
      for (var y = 0; y < h; y++) {
        for (var x = 0; x < w; x++) {
          pixels[y * w + x] = pixel(x, y);
        }
      }
      texture.SetPixels32(pixels);
      texture.Apply(false, true);
      return texture;
    }
  }
}
