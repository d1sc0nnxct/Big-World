namespace AdvancedWorldGen.Helper;

/// <summary>
/// The overhauled world generation re-implements Terraria 1.4.4 passes. Terraria 1.4.5 rewrote large parts of world
/// generation, so on any other game version the overhaul steps aside and vanilla passes run instead.
/// See PORTING-1.4.5.md for what has to be revisited when porting.
/// </summary>
public static class GameVersion
{
	public const string OverhaulTarget = "1.4.4";

	public static bool OverhaulMatchesGame => Main.versionNumber.TrimStart('v').StartsWith(OverhaulTarget);

	private static bool Warned;

	/// <summary>True when the overhauled generation is enabled and can run on this game version.</summary>
	public static bool OverhaulActive
	{
		get
		{
			if (!WorldgenSettings.Instance.FasterWorldgen)
				return false;
			if (OverhaulMatchesGame)
				return true;
			if (!Warned)
			{
				AdvancedWorldGenMod.Instance.Logger.Warn(
					$"Overhauled worldgen targets Terraria {OverhaulTarget} but this is {Main.versionNumber}: using vanilla passes");
				Warned = true;
			}

			return false;
		}
	}
}
