namespace AdvancedWorldGen.BetterVanillaWorldGen.Interface;

public partial class VanillaInterface
{
	/// <summary>
	/// Sky islands placed so far. They are stored in vanilla's GenVars arrays (floatingIslandHouseX/Y, skyLake,
	/// floatingIslandStyle, numIslandHouses), which is where vanilla passes and other mods (Starlight River,
	/// Calamity...) look for them. They used to live only in a private list, so other mods saw no islands at all.
	/// </summary>
	public IEnumerable<FloatingIslandInfo> FloatingIslandInfos
	{
		get
		{
			int count = Math.Min(GenVars.numIslandHouses, GenVars.floatingIslandHouseX.Length);
			for (int i = 0; i < count; i++)
				yield return new FloatingIslandInfo
				{
					X = GenVars.floatingIslandHouseX[i],
					Y = GenVars.floatingIslandHouseY[i],
					IsLake = GenVars.skyLake[i],
					Style = GenVars.floatingIslandStyle[i]
				};
		}
	}

	/// <summary>Records an island the vanilla way, growing the vanilla arrays (30 entries) when big worlds need more.</summary>
	public static void AddFloatingIsland(FloatingIslandInfo island)
	{
		int index = GenVars.numIslandHouses;
		if (index >= GenVars.floatingIslandHouseX.Length)
		{
			int newSize = Math.Max(index + 1, GenVars.floatingIslandHouseX.Length * 2);
			Array.Resize(ref GenVars.floatingIslandHouseX, newSize);
			Array.Resize(ref GenVars.floatingIslandHouseY, newSize);
			Array.Resize(ref GenVars.floatingIslandStyle, newSize);
			Array.Resize(ref GenVars.skyLake, newSize);
		}

		GenVars.floatingIslandHouseX[index] = island.X;
		GenVars.floatingIslandHouseY[index] = island.Y;
		GenVars.floatingIslandStyle[index] = island.Style;
		GenVars.skyLake[index] = island.IsLake;
		GenVars.numIslandHouses = index + 1;
	}
}
