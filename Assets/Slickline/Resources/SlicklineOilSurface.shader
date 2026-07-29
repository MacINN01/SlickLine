// Oil surface for the OilField grid.
//
// OilField keeps one texel per oil cell and uploads it as a mask: R = oil, G = beacon-sealed,
// B = a per-cell random used to vary how shiny each patch is. This shader turns that blocky
// 0.5-unit grid into something that reads as liquid:
//
//   - the mask is sampled bilinear and thresholded, so cell corners round off into a puddle edge
//     instead of a staircase;
//   - two scrolling samples of a noise field beat against each other and walk a three-stop
//     thin-film palette, which is the cue that says "oil" rather than "dark puddle";
//   - a bright, tight rim is drawn where coverage crosses the threshold, for the wet meniscus.
//
// The threshold defaults below 0.5 on purpose. Rendered oil then always covers at least the cells
// the simulation considers oiled, never less, so the picture can't promise dry ground that the
// physics treats as slippery.
//
// Lives in Resources because OilField builds its material at runtime: a shader referenced only
// from a runtime-created material is not pulled into a player build, and the oil layer would come
// out untextured. Resources guarantees it ships.
Shader "Slickline/OilSurface"
{
	Properties
	{
		[PerRendererData] _MainTex ("Oil mask", 2D) = "white" {}
		_FlowTex ("Flow field", 2D) = "gray" {}

		_OilColor ("Oil - thin", Color) = (0.052, 0.048, 0.050, 0.98)
		_OilDeepColor ("Oil - deep", Color) = (0.020, 0.018, 0.022, 1)
		_FilmA ("Film stop A", Color) = (0.070, 0.185, 0.175, 1)
		_FilmB ("Film stop B", Color) = (0.285, 0.190, 0.082, 1)
		_FilmC ("Film stop C", Color) = (0.185, 0.115, 0.250, 1)
		_RimColor ("Wet rim", Color) = (0.460, 0.460, 0.540, 1)
		_SealedColor ("Sealed ground", Color) = (0.35, 0.85, 0.70, 0.30)

		_Coverage ("Coverage threshold", Range(0.05, 0.95)) = 0.35
		_EdgeSoftness ("Edge softness", Range(0.01, 0.50)) = 0.22
		_FlowScale ("Flow tiles across the field", Float) = 5.5
		_FlowSpeed ("Flow speed", Float) = 0.035
		_Sheen ("Sheen strength", Range(0, 2)) = 0.58
		_Rim ("Rim strength", Range(0, 2)) = 0.55
	}

	SubShader
	{
		Tags
		{
			"Queue" = "Transparent"
			"RenderType" = "Transparent"
			"IgnoreProjector" = "True"
			"PreviewType" = "Plane"
		}

		Cull Off
		Lighting Off
		ZWrite Off
		Blend SrcAlpha OneMinusSrcAlpha

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			struct appdata_t
			{
				float4 vertex : POSITION;
				float4 color  : COLOR;
				float2 uv     : TEXCOORD0;
			};

			struct v2f
			{
				float4 position : SV_POSITION;
				float4 color    : COLOR;
				float2 uv       : TEXCOORD0;
			};

			sampler2D _MainTex;
			sampler2D _FlowTex;

			fixed4 _OilColor;
			fixed4 _OilDeepColor;
			fixed4 _FilmA;
			fixed4 _FilmB;
			fixed4 _FilmC;
			fixed4 _RimColor;
			fixed4 _SealedColor;

			float _Coverage;
			float _EdgeSoftness;
			float _FlowScale;
			float _FlowSpeed;
			float _Sheen;
			float _Rim;

			v2f vert(appdata_t v)
			{
				v2f o;
				o.position = UnityObjectToClipPos(v.vertex);
				o.uv = v.uv;
				o.color = v.color;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				fixed4 mask = tex2D(_MainTex, i.uv);

				float low = _Coverage - _EdgeSoftness;
				float high = _Coverage + _EdgeSoftness;
				float coverage = smoothstep(low, high, mask.r);
				float sealed_ = smoothstep(low, high, mask.g);

				// Two samples at different scales and speeds. The beat between them is what makes
				// the sheen crawl instead of sliding as one rigid sheet.
				float2 flowUv = i.uv * _FlowScale;
				float t = _Time.y * _FlowSpeed;
				fixed4 f0 = tex2D(_FlowTex, flowUv + float2(t, t * 0.6));
				fixed4 f1 = tex2D(_FlowTex, flowUv * 1.9 - float2(t * 0.7, t * 0.35));

				float film = f0.r * 0.65 + f1.g * 0.55;
				float3 tint = film < 0.55
					? lerp(_FilmA.rgb, _FilmB.rgb, film / 0.55)
					: lerp(_FilmB.rgb, _FilmC.rgb, (film - 0.55) / 0.45);

				// Deeper toward the middle of a pool, so a slick has volume rather than being a
				// flat cutout.
				float3 body = lerp(_OilColor.rgb, _OilDeepColor.rgb, smoothstep(0.55, 1.0, coverage));

				// mask.b is the per-cell random, bilinear-blurred into patches: some stretches of
				// a slick catch the light and some stay matte.
				float sheen = smoothstep(0.40, 0.80, film) * (0.45 + 0.55 * f0.b)
					* (0.70 + 0.60 * mask.b) * _Sheen;
				float3 col = lerp(body, tint, saturate(sheen));

				float rim = smoothstep(0.10, 0.45, coverage) * (1.0 - smoothstep(0.45, 0.72, coverage));
				col = lerp(col, _RimColor.rgb, saturate(rim * _Rim));

				// Sealed ground sits on top: a beacon has scrubbed these cells permanently and
				// that has to read as clean whatever the oil channel says.
				col = lerp(col, _SealedColor.rgb, sealed_);

				float alpha = max(coverage * _OilColor.a, sealed_ * _SealedColor.a);
				return fixed4(col, alpha) * i.color;
			}
			ENDCG
		}
	}

	// No fallback on purpose. Sprites/Default would draw the raw mask - a bright red slick, since
	// oil coverage lives in the red channel - and hide the failure behind something that looks
	// deliberate. With no fallback the shader reports itself unsupported instead, and OilField
	// falls back to writing finished colours per cell.
	Fallback Off
}
