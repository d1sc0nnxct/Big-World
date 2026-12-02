namespace BigWorld.CustomSized;

/// <summary>
/// Vanilla generates more of some things the wider the world is, but keeps them in arrays of fixed sizes, without checking
/// them: it crashed on big worlds when those passes are kept vanilla (overhaul off, or a mod that hooks them).
/// </summary>
public static class VanillaArrays
{
	public static void MakeRoom()
	{
		// MakeDungeon makes up to maxTilesX / 45 rooms or pairs of halls, and more on the way up to the surface
		int rooms = Main.maxTilesX / 40 + Main.maxTilesY / 10;
		Grow(ref GenVars.dRoomX, rooms);
		Grow(ref GenVars.dRoomY, rooms);
		Grow(ref GenVars.dRoomSize, rooms);
		Grow(ref GenVars.dRoomTreasure, rooms);
		Grow(ref GenVars.dRoomL, rooms);
		Grow(ref GenVars.dRoomR, rooms);
		Grow(ref GenVars.dRoomT, rooms);
		Grow(ref GenVars.dRoomB, rooms);
		// Both ends of each hall, and two per room
		int doors = rooms * 6;
		Grow(ref GenVars.DDoorX, doors);
		Grow(ref GenVars.DDoorY, doors);
		Grow(ref GenVars.DDoorPos, doors);
		Grow(ref GenVars.dungeonPlatformX, doors);
		Grow(ref GenVars.dungeonPlatformY, doors);

		// maxTilesX * 0.0008 islands, and the sky lakes
		int islands = Main.maxTilesX / 1000 + 30;
		Grow(ref GenVars.floatingIslandHouseX, islands);
		Grow(ref GenVars.floatingIslandHouseY, islands);
		Grow(ref GenVars.floatingIslandStyle, islands);
		Grow(ref GenVars.skyLake, islands);

		// Up to maxTilesX * 11 / 4200
		int chests = Main.maxTilesX / 300 + 100;
		Grow(ref GenVars.JChestX, chests);
		Grow(ref GenVars.JChestY, chests);

		// Up to 9 per crimson, of which there are maxTilesX * 0.00045, twice that in remix worlds
		if (typeof(WorldGen).GetField("heartPos", BindingFlags.Static | BindingFlags.NonPublic) is { } field &&
		    field.GetValue(null) is Point[] hearts)
		{
			Grow(ref hearts, Main.maxTilesX / 100 + 100);
			field.SetValue(null, hearts);
		}
	}

	private static void Grow<T>(ref T[] array, int size)
	{
		if (array.Length < size)
			Array.Resize(ref array, size);
	}
}
