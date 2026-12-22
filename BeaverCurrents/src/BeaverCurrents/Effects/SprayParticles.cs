using UnityEngine;
using UnityEngine.Rendering;

namespace BeaverCurrents.Effects {
  /// <summary>
  /// The two particle systems of the waterfall spray, built in code (no assets): world space, no automatic emission
  /// (<see cref="WaterfallEffects"/> emits by hand at the falls), one soft dot texture for both.
  /// </summary>
  internal static class SprayParticles {

    // After the game's water (transparent queue): drawn before it, the water would blend over the particles.
    private const int RenderQueue = 3100;

    /// <summary>A system drawing billboards (or streaks) that fade out over their life; null when no shader is found.</summary>
    public static ParticleSystem Create(string name, Material material, int maxParticles, float gravity,
                                        float startScale, float endScale, float fadeIn,
                                        bool streaks = false) {
      var go = new GameObject(name);
      var system = go.AddComponent<ParticleSystem>();
      system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
      var main = system.main;
      main.loop = true; // keeps the system playing (emission is off; particles come from Emit)
      main.playOnAwake = false;
      main.maxParticles = maxParticles;
      main.simulationSpace = ParticleSystemSimulationSpace.World;
      main.startSpeed = 0f;
      main.duration = 1f;
      main.gravityModifier = gravity;
      var emission = system.emission;
      emission.enabled = false;
      var shape = system.shape;
      shape.enabled = false;

      var color = system.colorOverLifetime;
      color.enabled = true;
      var gradient = new Gradient();
      gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] {
                           new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn),
                           new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f),
                       });
      color.color = new ParticleSystem.MinMaxGradient(gradient);

      var size = system.sizeOverLifetime;
      size.enabled = true;
      size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, startScale, 1f, endScale));

      var renderer = go.GetComponent<ParticleSystemRenderer>();
      renderer.sharedMaterial = material;
      if (streaks) {
        // Drawn out along their motion, so droplets read as thrown water rather than floating dots.
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 1.6f;
        renderer.velocityScale = 0.07f;
      } else {
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
      }
      renderer.shadowCastingMode = ShadowCastingMode.Off;
      renderer.receiveShadows = false;
      system.Play();
      return system;
    }

    /// <summary>An alpha-blended material with a soft round dot, on a shader the game includes; null if none.</summary>
    public static Material CreateMaterial() {
      var shader = Shader.Find("Sprites/Default");
      if (shader == null) {
        shader = Shader.Find("UI/Default");
      }
      return shader == null ? null : new Material(shader) { mainTexture = SoftDot(32), renderQueue = RenderQueue };
    }

    private static Texture2D SoftDot(int size) {
      var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
          name = "BeaverCurrentsSpray", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
      };
      var pixels = new Color32[size * size];
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          var u = (x + 0.5f) / size * 2f - 1f;
          var v = (y + 0.5f) / size * 2f - 1f;
          var a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
          pixels[y * size + x] = new Color32(255, 255, 255, (byte) (255f * Mathf.Pow(a, 1.4f)));
        }
      }
      texture.SetPixels32(pixels);
      texture.Apply(false, true);
      return texture;
    }
  }
}
