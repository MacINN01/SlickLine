using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Every colour the arena is drawn with, plus the handful of numbers that set how heavily it is
	/// drawn. One file, so the art direction is one place.
	///
	/// The direction is **hand-inked industrial**: a grimy refinery floor drawn with a pen. Tone is
	/// quantised into flat plates keyed to the concrete slabs, shading is cross-hatch, every joint,
	/// seam, crack and contour is a wobbled ink line, and the whole thing sits on faint paper tooth.
	/// Crude oil is the one thing on screen with any shine, and even that is a few drawn glints
	/// rather than a smooth highlight.
	///
	/// Readability rules the numbers below protect, in priority order:
	///
	/// - Oil must read instantly against the floor. The floor therefore stays in a narrow mid-dark
	///   band and never drifts down toward oil's near-black. Going hand-drawn made this *easier*,
	///   not harder: oil is now a flat black shape with a bold contour, which is the most legible it
	///   has been.
	/// - The two role colours must stay distinguishable on top of oil, so both are kept clear of
	///   the ink and sheen values here.
	/// - Hazard yellow is the only saturated warm on the map besides fire, so it always reads as
	///   "structure", never decoration.
	/// </summary>
	public static class SlicklinePalette
	{
		// --- pen and paper -------------------------------------------------------------------
		/// <summary>Line colour for every contour, joint, seam, crack and hatch stroke.</summary>
		public static readonly Color Ink = new Color(0.055f, 0.050f, 0.058f);

		public static readonly Color Paper = new Color(0.800f, 0.780f, 0.720f);

		/// <summary>How much paper tooth shows through. 0 removes it.</summary>
		public const float PaperStrength = 0.15f;

		/// <summary>Flat tone steps a surface is quantised into. 1 disables quantising.</summary>
		public const int ToneSteps = 4;

		/// <summary>Overall cross-hatch density. Scales every hatch layer at once.</summary>
		public const float HatchAmount = 0.55f;

		/// <summary>Strokes across one 8-unit tile, i.e. hatch fineness.</summary>
		public const int HatchStrokes = 26;

		/// <summary>Base line width, in tile UV.</summary>
		public const float LineWidth = 0.055f;

		/// <summary>Contour width around a solid object, in world units.</summary>
		public const float OutlineUnits = 0.16f;

		public const float OutlineStrength = 0.92f;

		// --- ground -------------------------------------------------------------------------
		public static readonly Color ConcreteDark = new Color(0.222f, 0.226f, 0.230f);
		public static readonly Color ConcreteLight = new Color(0.372f, 0.372f, 0.362f);
		public static readonly Color ConcreteRust = new Color(0.470f, 0.290f, 0.180f);

		// --- structure ----------------------------------------------------------------------
		public static readonly Color SteelDark = new Color(0.248f, 0.266f, 0.300f);
		public static readonly Color SteelLight = new Color(0.470f, 0.492f, 0.532f);
		public static readonly Color SteelRust = new Color(0.470f, 0.290f, 0.180f);

		/// <summary>Lit edge along a wall's long axis. One light, from the north-west.</summary>
		public static readonly Color WallBevel = new Color(0.520f, 0.556f, 0.618f);

		/// <summary>Drop shadow under a wall or prop.</summary>
		public static readonly Color ContactShadow = new Color(0.055f, 0.060f, 0.075f);

		// --- paint --------------------------------------------------------------------------
		public static readonly Color HazardYellow = new Color(0.760f, 0.610f, 0.170f);

		// --- oil ----------------------------------------------------------------------------
		/// <summary>Thin film at the edge of a slick.</summary>
		public static readonly Color OilFill = new Color(0.085f, 0.080f, 0.090f, 0.98f);

		/// <summary>Deep pool at the middle of a slick.</summary>
		public static readonly Color OilDeep = new Color(0.030f, 0.028f, 0.034f, 1f);

		/// <summary>Drawn glints and sheen strokes on the surface of a slick.</summary>
		public static readonly Color OilSheen = new Color(0.420f, 0.470f, 0.480f);

		/// <summary>Ground a beacon has permanently scrubbed clean.</summary>
		public static readonly Color GroundSealed = new Color(0.35f, 0.85f, 0.70f, 0.30f);

		// --- light and air ------------------------------------------------------------------
		/// <summary>Sodium-vapour pools thrown across the floor. Warm, dim, uneven.</summary>
		public static readonly Color WorkLight = new Color(0.620f, 0.530f, 0.380f);

		/// <summary>Edge-of-frame falloff. Also the camera's clear colour.</summary>
		public static readonly Color Vignette = new Color(0.020f, 0.018f, 0.022f);

		// --- props --------------------------------------------------------------------------
		// Tints multiplied into the steel surface, not absolute colours. A sprite tint can only
		// darken, so anything meant to read as painted metal stays near white and leans the hue
		// rather than stating it: (0.31, 0.36, 0.30) would multiply the plate down to near-black
		// instead of making it olive.
		public static readonly Color TruckBodyTint = new Color(0.950f, 1.000f, 0.840f);
		public static readonly Color TruckZone = new Color(0.60f, 0.90f, 0.50f, 0.22f);
		public static readonly Color BeaconPlateTint = new Color(0.880f, 0.920f, 1.000f);
	}
}
