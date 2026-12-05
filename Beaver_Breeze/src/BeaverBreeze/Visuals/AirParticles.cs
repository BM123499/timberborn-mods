using BeaverBreeze.Gpu;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Builds the air visuals' particle systems in code (no assets): world-space, no automatic emission (the
  /// visuals emit by hand where the air says so), fading in and out over each particle's life. Textures are
  /// generated here too.
  /// </summary>
  internal static class AirParticles {

    private static Shader _shader;
    private static bool _shaderTried;

    /// <summary>The mod's particle shader, else a built-in alpha-blended one found by name.</summary>
    private static Shader ParticleShader {
      get {
        if (!_shaderTried) {
          _shaderTried = true;
          _shader = GpuShaders.RenderShader("AirParticle")
                    ?? RenderObjects.FindShader("Sprites/Default", "Universal Render Pipeline/Particles/Unlit",
                                                "UI/Default");
          Debug.Log("[BeaverBreeze] Air visuals particle shader: " + (_shader != null ? _shader.name : "none"));
        }
        return _shader;
      }
    }

    public static ParticleSystem Create(string name, Transform parent, Texture2D texture, int maxParticles,
                                        bool stretched, Vector2 sizeOverLife, float fadeIn = 0.15f,
                                        float fadeOut = 0.3f, int sheetTiles = 1, float trail = 0f) {
      var shader = ParticleShader;
      if (shader == null) {
        return null;
      }
      var go = new GameObject(name);
      go.transform.SetParent(parent, false);
      var ps = go.AddComponent<ParticleSystem>();
      ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
      var main = ps.main;
      main.loop = true;  // keeps the system playing (emission is off; particles come from Emit)
      main.playOnAwake = false;
      main.maxParticles = maxParticles;
      main.simulationSpace = ParticleSystemSimulationSpace.World;
      main.startSpeed = 0f;
      main.duration = 1f;
      var emission = ps.emission;
      emission.enabled = false;
      var shape = ps.shape;
      shape.enabled = false;

      var color = ps.colorOverLifetime;
      color.enabled = true;
      var gradient = new Gradient();
      gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] {
                           new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn),
                           new GradientAlphaKey(1f, 1f - fadeOut), new GradientAlphaKey(0f, 1f),
                       });
      color.color = new ParticleSystem.MinMaxGradient(gradient);

      var size = ps.sizeOverLifetime;
      size.enabled = true;
      size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, sizeOverLife.x, 1f, sizeOverLife.y));

      if (sheetTiles > 1) {
        var sheet = ps.textureSheetAnimation;
        sheet.enabled = true;
        sheet.numTilesX = sheetTiles;
        sheet.numTilesY = 1;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, sheetTiles - 0.01f);
        sheet.cycleCount = 1;
      }

      var renderer = go.GetComponent<ParticleSystemRenderer>();
      renderer.material = new Material(shader) { mainTexture = texture, renderQueue = 3002 };
      if (trail > 0f) {
        // A ribbon behind each particle along the path it actually took (curves around hills and walls),
        // tapering and fading toward its tail. Trail lifetime is a fraction of the particle's lifetime.
        var trails = ps.trails;
        trails.enabled = true;
        trails.mode = ParticleSystemTrailMode.PerParticle;
        trails.ratio = 1f;
        trails.lifetime = new ParticleSystem.MinMaxCurve(trail);
        trails.minVertexDistance = 0.25f;
        trails.worldSpace = true;
        trails.dieWithParticles = true;
        trails.inheritParticleColor = true;
        trails.sizeAffectsWidth = true;
        trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
        trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                     new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        trails.colorOverTrail = new ParticleSystem.MinMaxGradient(fade);
        renderer.trailMaterial = new Material(shader) { mainTexture = SoftLine(), renderQueue = 3002 };
      }
      renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      renderer.receiveShadows = false;
      if (stretched) {
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.22f;
        renderer.lengthScale = 2.5f;
      } else {
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
      }
      ps.Play();
      return ps;
    }

    /// <summary>Destroys what Create made besides the object: the materials and the trail texture.</summary>
    public static void Destroy(ParticleSystem ps) {
      if (ps == null) {
        return;
      }
      var renderer = ps.GetComponent<ParticleSystemRenderer>();
      Object.Destroy(renderer.sharedMaterial);
      if (renderer.trailMaterial != null) {
        Object.Destroy(renderer.trailMaterial.mainTexture);
        Object.Destroy(renderer.trailMaterial);
      }
    }

    /// <summary>Copies the live particles into buffer (grown as needed); returns how many.</summary>
    public static int ReadParticles(ParticleSystem ps, ref ParticleSystem.Particle[] buffer) {
      var count = ps.particleCount;
      if (count == 0) {
        return 0;
      }
      if (buffer.Length < count) {
        buffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(count)];
      }
      return ps.GetParticles(buffer, count);
    }

    /// <summary>Soft round dot (streaks are stretched dots, so any stretch axis convention works).</summary>
    public static Texture2D SoftDot(int size = 32) =>
        Make(size, size, (u, v) => {
          var r = Mathf.Clamp01(Mathf.Sqrt(u * u + v * v));
          return Mathf.Pow(1f - r, 2f);
        });

    /// <summary>Soft line for trails: fades across its width (v), solid along it (u).</summary>
    public static Texture2D SoftLine(int size = 32) =>
        Make(size, size, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(v)), 1.5f));

    /// <summary>Cloudy puff: soft disc with a few lumps.</summary>
    public static Texture2D Puff(int size = 64) =>
        Make(size, size, (u, v) => {
          var r = Mathf.Sqrt(u * u + v * v);
          var a = Mathf.Atan2(v, u);
          var lumpy = r * (1f + 0.18f * Mathf.Sin(a * 5f) + 0.1f * Mathf.Sin(a * 9f + 1.3f));
          var noise = Mathf.PerlinNoise(u * 3.1f + 7f, v * 3.1f + 3f);
          return Mathf.Clamp01(Mathf.Pow(Mathf.Clamp01(1f - lumpy), 1.4f) * (0.7f + 0.5f * noise));
        });

    /// <summary>Two tiles side by side: a leaf (pointed ellipse with a midrib) and a dust mote.</summary>
    public static Texture2D LeafAndDust(int tile = 32) =>
        RenderObjects.MakeTexture("BeaverBreezeLeafDust", tile * 2, tile, (x, y) => {
          var u = (x % tile + 0.5f) / tile * 2f - 1f;
          var v = (y + 0.5f) / tile * 2f - 1f;
          float alpha;
          var shade = 1f;
          if (x < tile) {
            // Leaf: narrows to points at both ends along u.
            var half = 0.42f * (1f - u * u);
            alpha = Mathf.Clamp01((half - Mathf.Abs(v)) * tile * 0.5f);
            if (Mathf.Abs(v) < 0.04f && Mathf.Abs(u) < 0.8f) {
              shade = 0.7f;  // midrib
            }
          } else {
            var r = Mathf.Sqrt(u * u + v * v);
            alpha = Mathf.Pow(Mathf.Clamp01(1f - r * 1.6f), 1.5f);
          }
          var c = (byte) (255 * shade);
          return new Color32(c, c, c, (byte) (255 * alpha));
        });

    /// <summary>White texture with alpha(u, v), u and v from -1 to 1 across it.</summary>
    private static Texture2D Make(int w, int h, System.Func<float, float, float> alpha) =>
        RenderObjects.MakeTexture("BeaverBreezeParticle", w, h, (x, y) => {
          var u = (x + 0.5f) / w * 2f - 1f;
          var v = (y + 0.5f) / h * 2f - 1f;
          return new Color32(255, 255, 255, (byte) (255 * Mathf.Clamp01(alpha(u, v))));
        });

  }
}
