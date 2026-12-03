namespace BigWorld.Helper;

/// <summary>"Keep structures and biomes away from spawn" and "Flatter spawn area", right after the terrain is made</summary>
public static class SpawnArea
{
	/// <summary>Half the width kept free around spawn: 210 tiles on Large worlds</summary>
	public static int Distance => Math.Max(150, Main.maxTilesX / 40);

	private static Rectangle? Kept;
	private static StructureMap? KeptIn;

	private static readonly FieldInfo? Lock = typeof(StructureMap).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo? Protected =
		typeof(StructureMap).GetField("_protectedStructures", BindingFlags.Instance | BindingFlags.NonPublic);

	/// <summary>
	/// When the generation makes no progress: a mod may retry forever a place that is only refused because of the spawn
	/// area, which is then no longer kept free
	/// </summary>
	public static void Release()
	{
		if (Kept is not { } area || KeptIn is not { } map || !ReferenceEquals(map, GenVars.structures) ||
		    Lock?.GetValue(map) is not { } mapLock || Protected?.GetValue(map) is not List<Rectangle> list)
			return;
		lock (mapLock)
			list.Remove(area);
		Kept = null;
		BigWorldMod.Instance.Logger.Info("A step could not place what it wanted: the area around spawn is no longer kept free");
	}

	public static void AfterTerrain(GenPass pass)
	{
		if (pass.Name != "Terrain" || WorldGen.remixWorldGen)
			return;
		if (WorldgenSettings.Instance.FlatterSpawn)
			Flatten();
		if (WorldgenSettings.Instance.FartherFromSpawn && GenVars.structures != null)
		{
			// Vanilla and most mods check it before placing a structure or a biome (desert, micro biomes...). From the
			// highest ground only: some mods place things in the sky near spawn and retry forever (Remnants' Sky Gardens)
			int center = Main.maxTilesX / 2, top = (int)Main.worldSurface;
			for (int x = center - Distance; x < center + Distance; x++)
			for (int y = 0; y < top; y++)
				if (Main.tile[x, y].HasTile)
				{
					top = y;
					break;
				}

			top = Math.Max(top - 15, 0);
			Rectangle area = new(center - Distance, top, 2 * Distance, (int)Main.rockLayer - top);
			GenVars.structures.AddProtectedStructure(area);
			(Kept, KeptIn) = (area, GenVars.structures);
		}
	}

	/// <summary>The surface around spawn goes to its middle height, then back to the terrain around it</summary>
	private static void Flatten()
	{
		int center = Main.maxTilesX / 2, flat = Math.Max(100, Main.maxTilesX / 40), left = center - 2 * flat;
		int[] surface = new int[4 * flat + 1];
		for (int i = 0; i < surface.Length; i++)
		{
			int x = left + i, y = 0;
			while (y < Main.worldSurface && !(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]))
				y++;
			surface[i] = y;
		}

		int[] middle = surface[flat..(3 * flat + 1)];
		Array.Sort(middle);
		int target = middle[middle.Length / 2];
		for (int i = 0; i < surface.Length; i++)
		{
			int x = left + i, y = surface[i];
			if (y >= Main.worldSurface)
				continue;
			// 1 in the middle half, then smoothly down to 0 at the edges
			float far = Math.Clamp((Math.Abs(x - center) - flat) / (float)flat, 0f, 1f);
			float weight = 1 - far * far * (3 - 2 * far);
			int height = (int)Math.Round(y + (target - y) * weight);
			for (int j = y; j < height; j++) // A hill: cut down
			{
				Main.tile[x, j].ClearEverything();
			}

			ushort type = Main.tile[x, y].TileType;
			for (int j = height; j < y; j++) // A hole: filled with what the surface is made of
			{
				Main.tile[x, j].ClearEverything();
				Main.tile[x, j].ResetToType(type);
			}
		}
	}
}
