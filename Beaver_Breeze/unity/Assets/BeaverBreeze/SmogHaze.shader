// Smog haze: horizontal transparent sheets (one or two per level) that sample the smog field as a 3D texture.
// The texture holds the log-mapped concentration (0 = clean, 1 = as thick as over badwater), the previous
// field is blended in over the 0.5 s step so the haze never pops, and a slow noise moving with the wind
// breaks it into wisps. Unlit, so it works under the game's URP (unity_ObjectToWorld / unity_MatrixVP).
Shader "BeaverBreeze/SmogHaze" {
  Properties {
    _Smog ("Smog (current)", 3D) = "black" {}
    _SmogPrev ("Smog (previous)", 3D) = "black" {}
  }
  SubShader {
    Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
    Pass {
      Blend SrcAlpha OneMinusSrcAlpha
      ZWrite Off
      Cull Off
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #pragma target 3.0
      #include "UnityCG.cginc"

      sampler3D _Smog;
      sampler3D _SmogPrev;
      float _Blend;          // 0 = previous field, 1 = current
      float4 _GridExtent;    // world x size, world z size, base height (world y), height span
      float4 _Wind;          // world xz drift of the noise (tiles / s), w = time
      float _SheetAlpha;     // opacity of one sheet at full density
      float4 _ThinColor;
      float4 _DenseColor;

      struct v2f {
        float4 pos : SV_POSITION;
        float3 world : TEXCOORD0;
      };

      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1.0));
        return o;
      }

      float Hash(float2 p) {
        p = frac(p * float2(123.34, 456.21));
        p += dot(p, p + 45.32);
        return frac(p.x * p.y);
      }

      float Noise(float2 p) {
        float2 i = floor(p);
        float2 f = frac(p);
        float2 u = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x),
                    lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
      }

      fixed4 frag(v2f i) : SV_Target {
        float3 uvw = float3(i.world.x / _GridExtent.x, i.world.z / _GridExtent.y,
                            (i.world.y - _GridExtent.z) / _GridExtent.w);
        float t = lerp(tex3D(_SmogPrev, uvw).r, tex3D(_Smog, uvw).r, _Blend);
        if (t <= 0.002) {
          discard;
        }
        float2 p = (i.world.xz - _Wind.xy * _Wind.w) * 0.22 + i.world.y * 0.71;
        float n = Noise(p) * 0.65 + Noise(p * 2.3 + 17.0) * 0.35;
        float wisps = lerp(0.45, 1.35, n);
        float a = saturate(smoothstep(0.0, 0.25, t) * lerp(0.35, 1.0, t) * wisps) * _SheetAlpha;
        float3 c = lerp(_ThinColor.rgb, _DenseColor.rgb, saturate(t));
        return fixed4(c, a);
      }
      ENDCG
    }
  }
}
