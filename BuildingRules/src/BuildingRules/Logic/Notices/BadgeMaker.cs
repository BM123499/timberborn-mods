using System;
using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.Goods;
using Timberborn.StatusSystem;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// Draws the warning icons players make (<see cref="NoticeBadge"/>) in the game's status-icon style: a dark outline,
  /// a coloured ring and a light or dark centre (proportions and colours taken from the game's icons), with a good's
  /// icon or the centre of a game status icon on it. Made once per badge and kept.
  /// </summary>
  public class BadgeMaker {
    /// <summary>The status icon's size (the game's are 512; the floating icon is small).</summary>
    public const int Full = 256;
    /// <summary>Previews in the editor's picker.</summary>
    public const int Preview = 96;

    private static readonly Color32 Outline = new(66, 0, 0, 255);
    private static readonly Color32 Light = new(183, 159, 106, 255);
    private static readonly Color32 Dark = new(85, 19, 0, 255);

    private static readonly Dictionary<string, Color32> RingColours = new() {
        ["red"] = new Color32(184, 0, 6, 255),
        ["orange"] = new Color32(201, 121, 28, 255),
        ["yellow"] = new Color32(242, 181, 0, 255),
        ["green"] = new Color32(78, 150, 40, 255),
        ["blue"] = new Color32(38, 110, 190, 255),
        ["purple"] = new Color32(128, 60, 160, 255),
        ["grey"] = new Color32(125, 118, 110, 255),
    };

    /// <summary>The game's status icons: the centre disc's radius, of the icon's half size.</summary>
    private const float StatusDiscRadius = 0.62f;

    private readonly StatusSpriteLoader _statusSprites;
    private readonly IGoodService _goods;
    private readonly Dictionary<string, Sprite> _badges = new();
    private readonly Dictionary<Sprite, Texture2D> _readable = new();

    public BadgeMaker(StatusSpriteLoader statusSprites, IGoodService goods) {
      _statusSprites = statusSprites;
      _goods = goods;
    }

    public static Color32 RingColour(string ring) => RingColours.TryGetValue(ring, out var c) ? c : RingColours["red"];

    public Sprite Sprite(NoticeBadge badge, int size = Full) {
      var key = badge + "#" + size;
      if (!_badges.TryGetValue(key, out var sprite)) {
        try {
          sprite = Draw(badge, size);
        } catch (Exception e) {
          Debug.LogWarning($"[BuildingRules] Couldn't draw the icon {key}: {e.Message}");
          sprite = null;
        }
        _badges[key] = sprite;
      }
      return sprite;
    }

    // ---------------------------------------------------------------- drawing

    private Sprite Draw(NoticeBadge badge, int size) {
      var (ringWidth, outlineWidth, inner) = Proportions(badge.Shape);
      var ring = RingColour(badge.Ring);
      Color centre = badge.Centre == "dark" ? Dark : Light;
      Texture2D symbol = null;
      var statusSymbol = false;
      if (badge.Good is { } good && _goods.HasGood(good)) {
        symbol = Readable(_goods.GetGood(good).IconSmall.Value);
      } else if (badge.Status is { } status && LoadStatus(status) is { } statusSprite) {
        symbol = Readable(statusSprite);
        statusSymbol = symbol != null;
        if (statusSymbol) {
          // The game icon's own centre colour, so its symbol sits on it whatever the badge's shape.
          centre = symbol.GetPixelBilinear(0.5f, 0.5f - StatusDiscRadius * 0.47f);
          centre.a = 1f;
        }
      }
      var pixels = new Color32[size * size];
      var half = size / 2f;
      var aa = 1.5f / half;
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          var p = new Vector2((x + 0.5f - half) / half, (y + 0.5f - half) / half);
          var d = Distance(badge.Shape, p);
          if (d > aa) {
            pixels[y * size + x] = new Color32(0, 0, 0, 0);
            continue;
          }
          // From the inside out: centre, ring, outline, each edge smoothed over a pixel and a half.
          Color c = Color.Lerp(centre, ring, Smooth(d + ringWidth, aa));
          c = Color.Lerp(c, Outline, Smooth(d + outlineWidth, aa));
          if (symbol != null && d < -ringWidth + aa) {
            Color s;
            if (statusSymbol) {
              var src = p * (StatusDiscRadius / inner);
              s = src.magnitude < StatusDiscRadius
                  ? symbol.GetPixelBilinear(0.5f + src.x / 2f, 0.5f + src.y / 2f)
                  : Color.clear;
            } else {
              // A good's icon fits a square inside the centre, keeping its proportions.
              var longest = Mathf.Max(symbol.width, symbol.height);
              var src = new Vector2(p.x * longest / symbol.width, p.y * longest / symbol.height) / (inner * 0.8f);
              s = Mathf.Abs(src.x) <= 1f && Mathf.Abs(src.y) <= 1f
                  ? symbol.GetPixelBilinear(0.5f + src.x / 2f, 0.5f + src.y / 2f)
                  : Color.clear;
            }
            var a = s.a * (1f - Smooth(d + ringWidth, aa));
            c = new Color(c.r * (1f - a) + s.r * a, c.g * (1f - a) + s.g * a, c.b * (1f - a) + s.b * a, 1f);
          }
          c.a = 1f - Smooth(d, aa);
          pixels[y * size + x] = c;
        }
      }
      var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) {
          name = "BuildingRules" + badge,
          wrapMode = TextureWrapMode.Clamp,
          filterMode = FilterMode.Trilinear,
      };
      texture.SetPixels32(pixels);
      texture.Apply(true, true);
      var sprite = UnityEngine.Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
      sprite.name = texture.name;
      return sprite;
    }

    /// <summary>Per shape, of the icon's half size: outline + ring width, outline width, the centre's inscribed radius.</summary>
    private static (float Ring, float Outline, float Inner) Proportions(string shape) => shape switch {
      "square" => (0.28f, 0.07f, 0.92f - 0.28f),
      "diamond" => (0.22f, 0.065f, 0.707f - 0.22f),
      _ => (0.344f, 0.078f, 1f - 0.344f),
    };

    /// <summary>Signed distance to the shape's edge (below 0 inside), in half sizes.</summary>
    private static float Distance(string shape, Vector2 p) {
      switch (shape) {
        case "square": {
          const float halfSide = 0.92f;
          const float corner = 0.36f;
          var q = new Vector2(Mathf.Abs(p.x) - (halfSide - corner), Mathf.Abs(p.y) - (halfSide - corner));
          var outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude;
          return outside + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - corner;
        }
        case "diamond": {
          // A rounded diamond: the square above turned 45°, its corners at the icon's edges.
          var r = new Vector2((p.x + p.y) * 0.70710678f, (p.y - p.x) * 0.70710678f);
          const float halfSide = 0.707f;
          const float corner = 0.12f;
          var q = new Vector2(Mathf.Abs(r.x) - (halfSide - corner), Mathf.Abs(r.y) - (halfSide - corner));
          var outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude;
          return outside + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - corner;
        }
        default:
          return p.magnitude - 1f;
      }
    }

    /// <summary>0 well inside (d below -aa), 1 well outside.</summary>
    private static float Smooth(float d, float aa) => Mathf.SmoothStep(0f, 1f, (d + aa) / (2f * aa));

    private Sprite LoadStatus(string name) {
      try {
        return _statusSprites.LoadSprite(name);
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>
    /// A readable copy of a sprite (the game's aren't readable): drawn into a render texture and read back.
    /// </summary>
    private Texture2D Readable(Sprite sprite) {
      if (sprite == null) {
        return null;
      }
      if (_readable.TryGetValue(sprite, out var copy)) {
        return copy;
      }
      var source = sprite.texture;
      var rect = sprite.textureRect;
      var width = Mathf.Max(1, Mathf.RoundToInt(rect.width));
      var height = Mathf.Max(1, Mathf.RoundToInt(rect.height));
      var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
      var before = RenderTexture.active;
      try {
        Graphics.Blit(source, target, new Vector2(rect.width / source.width, rect.height / source.height),
            new Vector2(rect.x / source.width, rect.y / source.height));
        RenderTexture.active = target;
        copy = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        copy.Apply();
      } finally {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
      }
      _readable[sprite] = copy;
      return copy;
    }
  }
}
