// Slickline - retro horror post pass.
//
// One fullscreen pass that makes the depot look like it is coming out of a 2001 console rather
// than out of Unity 6. Everything here is a framebuffer artefact, not a lighting change: the mood
// still comes from the Light2D rig, this pass only degrades the picture on the way to the screen.
//
// Order matters and is deliberate. The picture is first snapped to a low pixel grid, then graded,
// then the cheap-video artefacts (aberration, interlace, grain, vignette) are added *on that grid*
// so they are the same size as the pixels instead of finer than them - the single thing that
// separates "PS2" from "modern game with a filter on it". The colour quantisation runs last,
// because on the real hardware it was the framebuffer itself: a 16 bit buffer with an ordered
// dither, so gradients broke into visible steps no matter what drew them.
//
// Grading happens in display space (the pass sits before URP's linear->sRGB output conversion), or
// the 5 bit quantisation would put nearly all of its steps in the darks and none in the midtones.
Shader "Slickline/RetroHorrorFX"
{
	Properties
	{
		[Header(Master)]
		_Amount ("Effect Amount", Range(0, 1)) = 1

		[Header(Resolution)]
		// 448 is the PS2's NTSC field height. The horizontal count is derived from the aspect.
		_PixelHeight ("Vertical Resolution", Float) = 448

		[Header(Grade)]
		_Saturation ("Saturation", Range(0, 2)) = 0.88
		// Pivots around _ContrastPivot, not 0.5. A night scene lives almost entirely below 0.5, so
		// pivoting there is not a contrast change, it is a fade to black.
		_Contrast ("Contrast", Range(0.5, 2)) = 1.05
		_ContrastPivot ("Contrast Pivot", Range(0.05, 0.9)) = 0.18
		_Crush ("Black Crush", Range(0, 0.3)) = 0.012
		// Kept near white on purpose: these multiply the image, so a saturated tint is a brightness
		// cut wearing a colour's clothes. The arena is already lit cold, and a heavier shadow tint
		// on top of that stops reading as night and starts reading as a blue filter.
		_ShadowTint ("Shadow Tint", Color) = (0.93, 0.98, 1.05, 1)
		_HighlightTint ("Highlight Tint", Color) = (1.06, 0.99, 0.88, 1)
		// How strongly an already-colourful pixel is protected from the grade. The arena's gameplay
		// reads - beacon rings, oil, the Slick, hit flashes - are deliberately the only saturated
		// things on screen, so guarding chroma degrades the depot without dulling the objectives.
		_ColourGuard ("Colour Guard", Range(0, 6)) = 2.6

		// Every value in this block defaults OFF, and that is deliberate, not laziness.
		//
		// These are the high-frequency, *animated* artefacts: grain re-randomises every pixel many
		// times a second, interlace beats against the display grid, aberration fringes every edge.
		// None of them show up in a screenshot the way they show up in a moving frame, so they were
		// tuned by eye on stills and repeatedly shipped too strong - the user's word was that it was
		// "killing my eyes" (2026-07-30), twice, after two separate knobs had been guessed at.
		//
		// The look does not need them. The pixel grid, the 5-bit colour and the grade carry the
		// period read on their own, and all three are static: they do not flicker, crawl or beat.
		// Turn these up only in small steps, only while the camera is actually moving, and only if
		// the person looking at the screen asks for it.
		[Header(Animated artefacts default off)]
		_Aberration ("Chromatic Aberration (px)", Range(0, 4)) = 0
		_Interlace ("Interlace", Range(0, 0.5)) = 0
		_Grain ("Grain", Range(0, 0.3)) = 0
		_GrainRate ("Grain Rate (hz)", Float) = 16
		_Vignette ("Vignette", Range(0, 1)) = 0.2
		_VignetteStart ("Vignette Start", Range(0, 1)) = 0.5

		[Header(Framebuffer)]
		// 31 = 5 bits per channel = the PS2's 16 bit framebuffer.
		_ColorLevels ("Colour Levels", Float) = 31
		_Dither ("Dither", Range(0, 1)) = 1
	}

	SubShader
	{
		Tags { "RenderPipeline" = "UniversalPipeline" }
		ZWrite Off
		ZTest Always
		Cull Off

		Pass
		{
			Name "RetroHorrorFX"

			HLSLPROGRAM
			#pragma vertex Vert
			#pragma fragment Frag
			#pragma target 3.0
			// Without this the editor compiles the variant asynchronously and the pass silently
			// draws nothing at all while it waits - which looks exactly like a broken pass.
			#pragma editor_sync_compilation

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
			// Core, not universal: URP 17 no longer ships its own Blit.hlsl. Including the old
			// universal path fails the whole shader, and a failed fullscreen shader does not draw
			// magenta the way a failed surface shader does - it draws nothing, which reads exactly
			// like a renderer feature that never ran.
			#include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

			CBUFFER_START(UnityPerMaterial)
				float _Amount;
				float _PixelHeight;
				float _Saturation;
				float _Contrast;
				float _ContrastPivot;
				float _Crush;
				float4 _ShadowTint;
				float4 _HighlightTint;
				float _ColourGuard;
				float _Aberration;
				float _Interlace;
				float _Grain;
				float _GrainRate;
				float _Vignette;
				float _VignetteStart;
				float _ColorLevels;
				float _Dither;
			CBUFFER_END

			// Ordered 2x2 Bayer, recursed once for the 4x4 the hardware used.
			float Bayer2(float2 a)
			{
				a = floor(a);
				return frac(dot(a, float2(0.5, a.y * 0.75)));
			}

			float Bayer4(float2 a)
			{
				return Bayer2(a * 0.5) * 0.25 + Bayer2(a);
			}

			float Hash21(float2 p)
			{
				p = frac(p * float2(123.34, 456.21));
				p += dot(p, p + 45.32);
				return frac(p.x * p.y);
			}

			// Sample on the low resolution grid. Coordinates are whole grid cells in, so every read
			// lands on a cell centre and nothing can smear back into sub-pixel detail.
			float3 SampleCell(float2 cell, float2 grid)
			{
				float2 uv = (cell + 0.5) / grid;
				return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, _BlitMipLevel).rgb;
			}

			half4 Frag(Varyings input) : SV_Target
			{
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

				float2 uv = input.texcoord;
				float3 clean = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, _BlitMipLevel).rgb;

				float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
				float2 grid = float2(max(floor(_PixelHeight * aspect), 16.0), max(_PixelHeight, 16.0));
				float2 cell = floor(uv * grid);

				// Distance from the centre, normalised so the corner is 1 whatever the aspect. Doing
				// this in raw aspect-scaled units puts the sides of a 2.7:1 window past any sane
				// vignette end point, and the whole frame edge goes black.
				float2 fromCentre = (uv - 0.5) * float2(aspect, 1.0);
				float radius = length(fromCentre) / (0.5 * length(float2(aspect, 1.0)));

				// Composite-video colour bleed: the channels are pulled apart radially, but only ever
				// by whole cells, so the artefact stays on the pixel grid.
				float2 split = round(normalize(fromCentre + 1e-6) * radius * _Aberration);

				float3 col = SampleCell(cell, grid);
				col.r = SampleCell(cell + split, grid).r;
				col.b = SampleCell(cell - split, grid).b;

				// Grade in display space so the quantisation steps land where the eye is.
				col = LinearToSRGB(max(col, 0.0));

				float luma = dot(col, float3(0.2126, 0.7152, 0.0722));

				// How far this pixel already is from grey. Concrete, asphalt and lamp spill sit near
				// zero and take the full grade; a beacon ring sits high and is left alone.
				float chroma = max(col.r, max(col.g, col.b)) - min(col.r, min(col.g, col.b));
				float graded = 1.0 - saturate(chroma * _ColourGuard);

				col = lerp(luma.xxx, col, lerp(1.0, _Saturation, graded));
				// Tint the ends apart instead of the whole image: sodium lamps stay warm while the
				// dark two thirds of the frame go cold and slightly green-blue.
				float3 tint = lerp(_ShadowTint.rgb, _HighlightTint.rgb, saturate(luma * 1.6));
				col *= lerp(float3(1.0, 1.0, 1.0), tint, graded);
				col = (col - _ContrastPivot) * _Contrast + _ContrastPivot;
				col = saturate((col - _Crush) / max(1.0 - _Crush, 1e-4));

				// Interlace: every other field line sits darker, the way an interlaced signal reads
				// on a progressive display.
				col *= 1.0 - _Interlace * step(0.5, frac(cell.y * 0.5));

				// Grain updates on its own slow clock - per frame noise on a 448 line grid crawls.
				float noise = Hash21(cell + floor(_Time.y * _GrainRate) * 37.13);
				col += (noise - 0.5) * _Grain;

				col *= 1.0 - _Vignette * smoothstep(_VignetteStart, 1.0, radius);

				// The framebuffer itself, last.
				float levels = max(_ColorLevels, 1.0);
				float bayer = (Bayer4(cell) - 0.5) * _Dither;
				col = floor(saturate(col) * levels + 0.5 + bayer) / levels;

				col = SRGBToLinear(saturate(col));

				return half4(lerp(clean, col, saturate(_Amount)), 1.0);
			}
			ENDHLSL
		}
	}

	Fallback Off
}
