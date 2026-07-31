namespace Slickline
{
	/// <summary>
	/// How the round is crewed: two people, or one person against a bot on either side.
	///
	/// Static for the same reason HunterLoadout is: the choice is made on the loadout screen and
	/// has to survive the scene reload a restart does, and a settings object in the scene would be
	/// wiped by exactly that reload.
	/// </summary>
	public static class MatchMode
	{
		/// <summary>True when the Slick is driven by SlickAI instead of a second player.</summary>
		public static bool SoloVsBot;

		/// <summary>True when the Hunter is driven by HunterAI instead of the first player.</summary>
		public static bool HunterIsBot;

		/// <summary>Exactly one side is a bot, so exactly one human owns the screen.</summary>
		public static bool SoloHuman => SoloVsBot != HunterIsBot;

		/// <summary>
		/// Which side the human plays when <see cref="SoloHuman"/>. The camera reads this to know
		/// who the screen belongs to; with both sides botted it is meaningless and the camera
		/// falls back to group framing, which is the right way to watch a bot round anyway.
		/// </summary>
		public static PlayerRole HumanRole => SoloVsBot ? PlayerRole.Hunter : PlayerRole.Slick;
	}
}
