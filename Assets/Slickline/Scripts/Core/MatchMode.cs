namespace Slickline
{
	/// <summary>
	/// How the round is crewed: two people, or one person against the bot.
	///
	/// Static for the same reason HunterLoadout is: the choice is made on the loadout screen and
	/// has to survive the scene reload a restart does, and a settings object in the scene would be
	/// wiped by exactly that reload.
	/// </summary>
	public static class MatchMode
	{
		/// <summary>True when the Slick is driven by SlickAI instead of a second player.</summary>
		public static bool SoloVsBot;

		/// <summary>
		/// Which side the human plays in solo. Only the Hunter for now - it is the role with the
		/// mouse, the loadout picks, and the win condition that needs a brain. The field exists so
		/// the camera and a future Hunter bot never have to guess who the screen belongs to.
		/// </summary>
		public static PlayerRole HumanRole = PlayerRole.Hunter;
	}
}
