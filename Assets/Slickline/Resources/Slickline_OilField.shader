// Oil layer shader. The OilField still stores one byte per cell and uploads one texture;
// this shader turns that blocky mask into a liquid-looking surface at draw time:
//
//  - the texture is sampled with bilinear filtering, and the alpha channel is re-thresholded
//    with a smoothstep, which rounds the stair-stepped cell edges into smooth blobs
//    (the standard metaball trick: blur then threshold);
//  - the sample position is perturbed by world-space value noise, so edges wobble organically
//    instead of following the grid, and the noise scrolls slowly so the slick looks alive;
//  - a second, larger noise octave adds a faint moving sheen on top of the oil so it reads
//    as wet rather than as flat paint. The sheen is masked to the oil itself - scorched and
//    sealed ground stay matte.
//
// Cell semantics ride on stored alpha: oil ~0.92, thick oil ~0.97, scorched ~0.75, sealed
// ~0.18, dry 0. The shader reconstructs one "surface present" mask that covers oil and scorch
// (they share an edge and should meet smoothly), and a separate low band for sealed ground.
//
// Written as a plain unlit CG shader on purpose: it carries no LightMode tag, so URP's 2D
// renderer draws it through SRPDefaultUnlit - the same path as Sprites/Default, which the
// gameplay layer already deliberately uses (unlit, full brightness on top of the lit
// environment; see the lighting notes in SlicklineSceneBuilder).
//
// Loaded via Resources.Load in OilField, which is why this file lives in a Resources folder -
// nothing references it at build time, and shaders only found by name get stripped otherwise.
Shader "Slickline/OilField"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _EdgeSoftness ("Edge Softness", Range(0.02, 0.45)) = 0.14
        _NoiseScale ("Distortion Noise Scale", Float) = 0.9
        _DistortTexels ("Distortion (texels)", Float) = 1.5
        _WobbleSpeed ("Wobble Speed", Float) = 0.3

        _SheenColor ("Sheen Color", Color) = (0.55, 0.45, 0.9, 1)
        _SheenStrength ("Sheen Strength", Range(0, 1)) = 0.16
        _SheenScale ("Sheen Noise Scale", Float) = 0.16
        _SheenSpeed ("Sheen Speed", Float) = 0.06
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            fixed4 _Color;

            float _EdgeSoftness;
            float _NoiseScale;
            float _DistortTexels;
            float _WobbleSpeed;

            fixed4 _SheenColor;
            float _SheenStrength;
            float _SheenScale;
            float _SheenSpeed;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 worldPos : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xy;
                return o;
            }

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            // Plain 2D value noise; two octaves are enough for an edge wobble.
            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);

                float a = hash(i);
                float b = hash(i + float2(1, 0));
                float c = hash(i + float2(0, 1));
                float d = hash(i + float2(1, 1));

                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Two independent noise channels drive x and y displacement so the edge
                // wobbles in both axes rather than shearing diagonally.
                float2 np = i.worldPos * _NoiseScale;
                float t = _Time.y * _WobbleSpeed;
                float nx = vnoise(np + float2(t, 0.0));
                float ny = vnoise(np * 1.7 + float2(31.4, -t * 0.8));
                float2 offset = (float2(nx, ny) - 0.5) * _DistortTexels * _MainTex_TexelSize.xy;

                fixed4 tex = tex2D(_MainTex, i.uv + offset);
                float a = tex.a;

                // Bilinear filtering blends edge texels toward transparent black, which
                // premultiplies the colour; divide it back out so the smoothed edge keeps
                // the full cell colour instead of fading to grey.
                float3 baseColor = tex.rgb / max(a, 0.02);

                // Surface body: oil (~0.92), thick oil (~0.97) and scorch (~0.75) all sit above
                // this band, so they share one smooth outline and their mutual borders blend.
                float surfaceMask = smoothstep(0.38 - _EdgeSoftness, 0.38 + _EdgeSoftness, a);

                // Sealed ground: stored alpha ~0.18 - its own low band, same smooth edges.
                float sealedMask = smoothstep(0.08, 0.15, a);

                // Wet sheen only where the surface is actually oil (alpha near the oil band);
                // scorched and sealed ground stay matte.
                float oilOnly = smoothstep(0.85, 0.91, a);
                float sheen = vnoise(i.worldPos * _SheenScale + float2(_Time.y * _SheenSpeed, -_Time.y * _SheenSpeed * 0.6));
                sheen = smoothstep(0.55, 0.8, sheen);
                baseColor += _SheenColor.rgb * (sheen * _SheenStrength) * oilOnly;

                // Opacity follows the stored alpha (scorch is more translucent than oil), with
                // the smoothed masks deciding where the surface exists at all.
                float alpha = max(surfaceMask * a, sealedMask * min(a, 0.20));
                alpha *= i.color.a;

                fixed4 output;
                output.rgb = baseColor * i.color.rgb * alpha;
                output.a = alpha;
                return output;
            }
            ENDCG
        }
    }

    Fallback "Sprites/Default"
}
