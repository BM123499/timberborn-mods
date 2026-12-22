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
  /// icon or the centre of a game status icon on it. A good's icon is light lines on nothing, hard to read on the
  /// floating badge: it is cut to what is visible and drawn large, with a dark outline on the light centre. Made once
  /// per badge and kept.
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
    /// <summary>A status icon's centre is drawn this much larger (its symbol has room around it).</summary>
    private const float StatusZoom = 1.18f;

    private readonly StatusSpriteLoader _statusSprites;
    private readonly IGoodService _goods;
    private readonly Dictionary<string, Sprite> _badges = new();
    private readonly Dictionary<Sprite, Texture2D> _readable = new();
    private readonly Dictionary<Texture2D, RectInt> _visible = new();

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
      Color[] picture = null;
      float[] halo = null;
      if (symbol != null && !statusSymbol) {
        picture = Picture(symbol, size, inner * (badge.Shape == "diamond" ? 0.92f : 0.9f));
        // The light picture stands out on the dark centre by itself.
        if (badge.Centre != "dark") {
          halo = Spread(picture, size, Mathf.Max(1, Mathf.RoundToInt(size * 0.015f)));
        }
      }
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
            var inside = 1f - Smooth(d + ringWidth, aa);
            var over = Color.clear;
            if (statusSymbol) {
              var src = p * (StatusDiscRadius / (inner * StatusZoom));
              if (src.magnitude < StatusDiscRadius) {
                over = symbol.GetPixelBilinear(0.5f + src.x / 2f, 0.5f + src.y / 2f);
              }
            } else {
              if (halo != null) {
                c = Color.Lerp(c, Dark, halo[y * size + x] * inside);
              }
              over = picture[y * size + x];
            }
            c = Color.Lerp(c, new Color(over.r, over.g, over.b, 1f), over.a * inside);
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

    /// <summary>
    /// A good's icon on a badge-sized square: its visible part, keeping its proportions, reaching
    /// <paramref name="extent"/> half sizes from the middle.
    /// </summary>
    private Color[] Picture(Texture2D symbol, int size, float extent) {
      var box = Visible(symbol);
      var longest = Mathf.Max(box.width, box.height);
      var half = size / 2f;
      var picture = new Color[size * size];
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          // From the middle of the badge, in the icon's pixels.
          var dx = (x + 0.5f - half) / half / extent * longest / 2f;
          var dy = (y + 0.5f - half) / half / extent * longest / 2f;
          if (Mathf.Abs(dx) <= box.width / 2f && Mathf.Abs(dy) <= box.height / 2f) {
            picture[y * size + x] = symbol.GetPixelBilinear((box.x + box.width / 2f + dx) / symbol.width,
                (box.y + box.height / 2f + dy) / symbol.height);
          }
        }
      }
      return picture;
    }

    /// <summary>The part of an icon that isn't see-through (the game's have wide empty margins).</summary>
    private RectInt Visible(Texture2D symbol) {
      if (_visible.TryGetValue(symbol, out var box)) {
        return box;
      }
      var pixels = symbol.GetPixels32();
      int left = symbol.width, bottom = symbol.height, right = -1, top = -1;
      for (var i = 0; i < pixels.Length; i++) {
        if (pixels[i].a > 25) {
          int x = i % symbol.width, y = i / symbol.width;
          left = Mathf.Min(left, x);
          right = Mathf.Max(right, x);
          bottom = Mathf.Min(bottom, y);
          top = Mathf.Max(top, y);
        }
      }
      box = right < 0 ? new RectInt(0, 0, symbol.width, symbol.height)
          : new RectInt(left, bottom, right - left + 1, top - bottom + 1);
      _visible[symbol] = box;
      return box;
    }

    /// <summary>Each pixel's strongest alpha within <paramref name="radius"/> of it: the shape, grown.</summary>
    private static float[] Spread(Color[] picture, int size, int radius) {
      var spread = new float[picture.Length];
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          var alpha = picture[y * size + x].a;
          if (alpha <= 0f) {
            continue;
          }
          for (var j = Mathf.Max(-radius, -y); j <= radius && y + j < size; j++) {
            for (var i = Mathf.Max(-radius, -x); i <= radius && x + i < size; i++) {
              if (i * i + j * j <= radius * radius + radius) {
                var at = (y + j) * size + x + i;
                spread[at] = Mathf.Max(spread[at], alpha);
              }
            }
          }
        }
      }
      return spread;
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
