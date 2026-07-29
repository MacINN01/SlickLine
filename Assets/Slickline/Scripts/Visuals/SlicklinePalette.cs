using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Every colour the arena is built from, in one file.
	///
	/// The art direction is "working refinery at night": damp concrete, riveted steel, hazard
	/// paint, sodium light, and crude oil as the one thing on screen with any shine to it. Because
	/// the surfaces are generated rather than painted, retuning that direction means editing the
	/// constants here - not hunting tints spread across a scene builder, three props and a HUD.
	///
	/// Readability rules that the numbers below are chosen to protect, in priority order:
	///
	/// - Oil must read instantly against the floor. The floor therefore stays in a narrow mid-dark
	///   band (mean luminance ~0.26) and never drifts down toward the oil's near-black.
	/// - The two role colours must stay distinguishable on top of oil, so both are kept well
	///   clear of the film tints below.
	/// - Hazard yellow is the only saturated warm on the map besides fire, so it always reads as
	///   "structure", never as decoration.
	/// </summary>
	public static class SlicklinePalette
	{
		// --- ground -------------------------------------------------------------------------
		public static readonly Color AsphaltDark = new Color(0.196f, 0.204f, 0.222f);
		public static readonly Color AsphaltLight = new Color(0.310f, 0.322f, 0.348f);
		public static readonly Color AsphaltGrit = new Color(0.360f, 0.372f, 0.400f);
		public static readonly Color AsphaltStain = new Color(0.148f, 0.140f, 0.140f);
		public static readonly Color AsphaltRust = new Color(0.300f, 0.196f, 0.138f);
		public static readonly Color AsphaltJoint = new Color(0.128f, 0.134f, 0.148f);

		// --- structure ----------------------------------------------------------------------
		public static readonly Color SteelDark = new Color(0.172f, 0.188f, 0.220f);
		public static readonly Color SteelLight = new Color(0.368f, 0.394f, 0.446f);
		public static readonly Color SteelRust = new Color(0.318f, 0.202f, 0.132f);
		public static readonly Color SteelRustDeep = new Color(0.186f, 0.116f, 0.080f);
		public static readonly Color SteelSeam = new Color(0.098f, 0.106f, 0.126f);
		public static readonly Color RivetHighlight = new Color(0.520f, 0.548f, 0.600f);
		public static readonly Color RivetShadow = new Color(0.118f, 0.126f, 0.146f);

		/// <summary>Top bevel on a wall, so a flat bar reads as something with height.</summary>
		public static readonly Color WallBevel = new Color(0.520f, 0.556f, 0.618f);

		/// <summary>Contact shadow along the bottom edge of a wall.</summary>
		public static readonly Color WallContactShadow = new Color(0.055f, 0.060f, 0.075f);

		// --- paint --------------------------------------------------------------------------
		public static readonly Color HazardYellow = new Color(0.680f, 0.545f, 0.130f);
		public static readonly Color HazardDark = new Color(0.135f, 0.135f, 0.145f);
		public static readonly Color PaintWorn = new Color(0.220f, 0.220f, 0.230f);
		public static readonly Color PaintGrime = new Color(0.100f, 0.100f, 0.110f);

		// --- oil ----------------------------------------------------------------------------
		/// <summary>Thin film at the edge of a slick.</summary>
		public static readonly Color OilThin = new Color(0.052f, 0.048f, 0.050f, 0.98f);

		/// <summary>Deep pool at the middle of a slick.</summary>
		public static readonly Color OilDeep = new Color(0.020f, 0.018f, 0.022f, 0.98f);

		// Thin-film interference, walked in this order. Weighted toward teal and bronze on
		// purpose: an even walk that spends equal time in violet turns the whole slick mauve,
		// which reads as spilled ink rather than crude.
		public static readonly Color OilFilmTeal = new Color(0.070f, 0.185f, 0.175f);
		public static readonly Color OilFilmBronze = new Color(0.285f, 0.190f, 0.082f);
		public static readonly Color OilFilmViolet = new Color(0.185f, 0.115f, 0.250f);

		/// <summary>Wet meniscus right at the edge of a slick. The single strongest liquid cue.</summary>
		public static readonly Color OilRim = new Color(0.460f, 0.460f, 0.540f);

		/// <summary>Ground a beacon has permanently scrubbed clean.</summary>
		public static readonly Color GroundSealed = new Color(0.35f, 0.85f, 0.70f, 0.30f);

		// --- light and air ------------------------------------------------------------------
		/// <summary>Sodium-vapour pools thrown across the floor. Warm, dim, uneven.</summary>
		public static readonly Color WorkLight = new Color(0.520f, 0.420f, 0.280f);

		/// <summary>Standing damp and airborne soot, layered over the whole arena.</summary>
		public static readonly Color ArenaGrime = new Color(0.070f, 0.075f, 0.090f);

		/// <summary>Edge-of-frame falloff. Also the camera's clear colour.</summary>
		public static readonly Color Vignette = new Color(0.022f, 0.026f, 0.036f);

		// --- props --------------------------------------------------------------------------
		// These are *tints* multiplied into the steel surface, not absolute colours. A sprite tint
		// can only darken, so anything meant to read as painted metal has to stay near white and
		// lean the hue rather than state it: (0.31, 0.36, 0.30) would multiply the plate down to
		// near-black instead of making it olive.
		// Kept close to white: the tint only leans the plate olive, and dropping it much lower
		// multiplies the truck down into a dark smudge the same value as the floor.
		public static readonly Color TruckBodyTint = new Color(0.950f, 1.000f, 0.840f);
		public static readonly Color TruckZone = new Color(0.60f, 0.90f, 0.50f, 0.22f);

		public static readonly Color BeaconPlateTint = new Color(0.880f, 0.920f, 1.000f);
	}
}
