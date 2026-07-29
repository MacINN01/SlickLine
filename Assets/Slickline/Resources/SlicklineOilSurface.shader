// Oil surface for the OilField grid, drawn rather than rendered.
//
// OilField keeps one texel per oil cell and uploads it as a mask: R = oil, G = beacon-sealed,
// B = a per-cell random. This shader inks that blocky 0.5-unit grid:
//
//   - the mask is sampled bilinear and thresholded, so cell corners round off into a puddle edge
//     instead of a staircase;
//   - the fill is flat and quantised, a few steps from thin film to deep pool, the way a black
//     shape gets laid in with a brush rather than graded;
//   - a bold ink contour is drawn where coverage crosses the threshold;
//   - sheen is a handful of wavering pen strokes and a few solid glints, masked into occasional
//     patches - not a smooth highlight.
//
// Three traps worth naming, because all three were hit while arriving at this:
//
//   1. The stroke coordinate must not be built on a modulo of world position. `frac(wx / 6)` puts a
//      hard discontinuity every 6 world units and the strokes read as wire screen. Everything below
//      is driven through the repeating flow texture, which is continuous across its own wrap.
//   2. Never cross two stroke directions everywhere. Two directions at fixed spacing IS a grid
//      however hard they wobble. One direction, hard-masked into patches.
//   3. The coverage threshold sits below 0.5 on purpose, so drawn oil always covers at least the
//      cells the simulation treats as oiled and never fewer. The picture must not promise dry ground
//      that is actually slippery.
//
// Lives in Resources because OilField builds its material at runtime: a shader referenced only from
// a runtime-created material is not pulled into a player build, and the oil layer would ship
// untextured.
Shader "Slickline/OilSurface"
{
	Properties
	{
		[PerRendererData] _MainTex ("Oil mask", 2D) = "white" {}
		_FlowTex ("Flow field", 2D) = "gray" {}

		_OilColor ("Oil - thin", Color) = (0.085, 0.080, 0.090, 0.98)
		_OilDeepColor ("Oil - deep", Color) = (0.030, 0.028, 0.034, 1)
		_SheenColor ("Sheen and glints", Color) = (0.420, 0.470, 0.480, 1)
		_InkColor ("Contour ink", Color) = (0.055, 0.050, 0.058, 1)
		_SealedColor ("Sealed ground", Color) = (0.35, 0.85, 0.70, 0.30)

		_Coverage ("Coverage threshold", Range(0.05, 0.95)) = 0.35
		_EdgeSoftness ("Edge softness", Range(0.01, 0.50)) = 0.22
		_ToneSteps ("Fill tone steps", Range(2, 8)) = 3

		_WorldSize ("Field size in world units", Float) = 44
		_StrokeSpacing ("Stroke spacing (world units)", Float) = 0.95
		_StrokeWobble ("Stroke wobble (world units)", Float) = 1.8
		_FlowSpeed ("Drift speed", Float) = 0.035

		_Sheen ("Sheen strength", Range(0, 2)) = 0.55
		_Contour ("Contour strength", Range(0, 2)) = 0.92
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
			fixed4 _SheenColor;
			fixed4 _InkColor;
			fixed4 _SealedColor;

			float _Coverage;
			float _EdgeSoftness;
			float _ToneSteps;
			float _WorldSize;
			float _StrokeSpacing;
			float _StrokeWobble;
			float _FlowSpeed;
			float _Sheen;
			float _Contour;

			// Explicit smoothstep. HLSL's own is undefined when edge0 > edge1, and half the ramps
			// here are inverted on purpose.
			float ramp(float edge0, float edge1, float x)
			{
				float t = saturate((x - edge0) / (edge1 - edge0));
				return t * t * (3.0 - 2.0 * t);
			}

			float posterize(float x, float steps)
			{
				return min(1.0, floor(saturate(x) * steps) / max(1.0, steps - 1.0));
			}

			// 1 on a pen stroke, 0 between. `t` is the stroke coordinate, `weight` its half-width.
			float stroke(float t, float weight)
			{
				float f = frac(t);
				float d = min(f, 1.0 - f) * 2.0;
				return ramp(weight, weight * 0.25, d);
			}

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
				float coverage = ramp(low, high, mask.r);
				float sealed_ = ramp(low, high, mask.g);

				// World position across the field, so stroke spacing is in world units and stays
				// constant however the camera zooms.
				float2 world = (i.uv - 0.5) * _WorldSize;
				float drift = _Time.y * _FlowSpeed;

				// Flat, quantised fill: deeper toward the middle of a pool.
				float3 fill = lerp(_OilColor.rgb, _OilDeepColor.rgb,
					posterize(ramp(0.45, 1.0, coverage), _ToneSteps));

				// Sheen: one stroke direction, warped by the flow field so the lines waver, then
				// hard-masked so it appears in patches rather than covering the whole slick.
				float4 wobbleSample = tex2D(_FlowTex, world / 17.0 + drift);
				float2 warped = world + (wobbleSample.rg - 0.5) * _StrokeWobble;
				float4 varySample = tex2D(_FlowTex, world / 6.0 - drift * 0.6);
				float weight = 0.30 * (0.40 + 0.60 * varySample.r);
				float strokes = stroke((warped.x + warped.y) / max(0.05, _StrokeSpacing), weight);

				float patch = ramp(0.70, 0.90, tex2D(_FlowTex, world / 11.0 + drift * 0.8).b);
				// mask.b is the per-cell random, bilinear-blurred into patches: some stretches of a
				// slick catch the light and some stay matte.
				fill = lerp(fill, _SheenColor.rgb,
					saturate(strokes * patch * (0.70 + 0.60 * mask.b) * _Sheen));

				// A couple of solid glints on top, which is what a hand would actually put on a
				// black puddle.
				float glint = ramp(0.86, 0.96, tex2D(_FlowTex, world / 5.0 - drift * 1.3).g);
				fill = lerp(fill, _SheenColor.rgb, glint * 0.65);

				// The contour: a drawn line where the puddle edge is, not a wet highlight.
				float contour = ramp(0.22, 0.46, coverage) * (1.0 - ramp(0.46, 0.66, coverage));
				float3 col = lerp(fill, _InkColor.rgb, saturate(contour * _Contour));

				// Sealed ground sits on top: a beacon has scrubbed these cells permanently and that
				// has to read as clean whatever the oil channel says.
				col = lerp(col, _SealedColor.rgb, sealed_);

				float alpha = max(coverage * _OilColor.a, sealed_ * _SealedColor.a);
				return fixed4(col, alpha) * i.color;
			}
			ENDCG
		}
	}

	// No fallback on purpose. Sprites/Default would draw the raw mask - a bright red slick, since
	// oil coverage lives in the red channel - and hide the failure behind something that looks
	// deliberate. With no fallback the shader reports itself unsupported instead, and OilField falls
	// back to writing finished colours per cell.
	Fallback Off
}
