namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Same results as vanilla, faster, during world generation: <see cref="WorldGen.IsTileNearby" /> (traps, plants) and the
/// cave size count (<see cref="WorldGen.countTiles" />: moss, gem and spider caves, cave walls), whose lookups of already
/// counted tiles use a bit per tile instead of a dictionary. The dictionary is still filled, for whoever reads it.
/// Methods other mods hook keep the vanilla code.
/// </summary>
public static class FastScans
{
	private static readonly List<ILHook> Hooks = new();

	private static readonly FieldInfo? CountedField = typeof(WorldGen).GetField("CountedTiles",
		BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

	private static Dictionary<Point, bool> Counted = null!;
	private static ulong[] Visited = Array.Empty<ulong>();

	public static void Enable()
	{
		if (Hooks.Count > 0 || !GameVersion.OverhaulMatchesGame)
			return;
		Replace(nameof(WorldGen.IsTileNearby), nameof(IsTileNearby));
		MethodInfo? next = typeof(WorldGen).GetMethod("nextCount");
		if (next == null || ModCompatibility.ForeignHookOwners(next).Count > 0 ||
		    CountedField?.GetValue(null) is not Dictionary<Point, bool> counted)
			return;
		Counted = counted;
		Visited = new ulong[((long)Main.maxTilesX * Main.maxTilesY + 63) / 64];
		Replace("countTiles", nameof(CountTiles));
	}

	public static void Disable()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Visited = Array.Empty<ulong>();
	}

	private static void Replace(string name, string replacement)
	{
		MethodInfo? vanilla = typeof(WorldGen).GetMethod(name);
		if (vanilla != null &&
		    HookMerge.ReplaceBody(vanilla, typeof(FastScans).GetMethod(replacement)!, $"WorldGen.{name}") is { } hook)
			Hooks.Add(hook);
	}

	public static bool IsTileNearby(int x, int y, int type, int distance)
	{
		Tilemap tiles = Main.tile;
		int right = Math.Min(x + distance, Main.maxTilesX - 1), bottom = Math.Min(y + distance, Main.maxTilesY - 1);
		for (int i = Math.Max(x - distance, 0); i <= right; i++)
		for (int j = Math.Max(y - distance, 0); j <= bottom; j++)
		{
			Tile tile = tiles[i, j];
			if (tile.TileType == type && tile.HasTile)
				return true;
		}

		return false;
	}

	public static int CountTiles(int x, int y, bool jungle, bool lavaOk)
	{
		WorldGen.numTileCount = 0;
		WorldGen.shroomCount = 0;
		WorldGen.lavaCount = 0;
		WorldGen.iceCount = 0;
		WorldGen.sandCount = 0;
		WorldGen.rockCount = 0;
		Counted.Clear();
		long size = ((long)Main.maxTilesX * Main.maxTilesY + 63) / 64;
		if (Visited.Length < size) // Another mod made the world bigger
			Visited = new ulong[size];
		NextCount(x, y, jungle, lavaOk);
		foreach (Point point in Counted.Keys)
			Visited[Bit(point.X, point.Y) >> 6] = 0;
		return WorldGen.numTileCount;
	}

	private static long Bit(int x, int y)
	{
		return (long)x * Main.maxTilesY + y;
	}

	private static void NextCount(int x, int y, bool jungle, bool lavaOk)
	{
		if (WorldGen.numTileCount >= WorldGen.maxTileCount)
			return;
		if (x <= 1 || x >= Main.maxTilesX - 1 || y <= 1 || y >= Main.maxTilesY - 1)
		{
			WorldGen.numTileCount = WorldGen.maxTileCount;
			return;
		}

		long bit = Bit(x, y);
		if ((Visited[bit >> 6] & 1UL << (int)(bit & 63)) != 0)
			return;

		Tile tile = Main.tile[x, y];
		bool liquid = tile.LiquidAmount > 0;
		if (tile.WallType == 244 || (liquid && tile.LiquidType == LiquidID.Shimmer) || (!jungle && tile.WallType != 0))
		{
			WorldGen.numTileCount = WorldGen.maxTileCount;
			return;
		}

		if (!jungle && liquid && tile.LiquidType == LiquidID.Lava)
		{
			WorldGen.lavaCount++;
			if (!lavaOk)
			{
				WorldGen.numTileCount = WorldGen.maxTileCount;
				return;
			}
		}

		if (tile.HasTile)
			switch (tile.TileType)
			{
				case TileID.MushroomGrass:
					WorldGen.shroomCount++;
					break;
				case TileID.Stone:
					WorldGen.rockCount++;
					break;
				case TileID.SnowBlock:
				case TileID.IceBlock:
					WorldGen.iceCount++;
					break;
				case TileID.Sand:
				case TileID.Sandstone:
				case TileID.HardenedSand:
					WorldGen.sandCount++;
					break;
			}

		if (WorldGen.SolidTile(x, y))
			return;
		Counted.Add(new Point(x, y), true);
		Visited[bit >> 6] |= 1UL << (int)(bit & 63);
		WorldGen.numTileCount++;
		NextCount(x - 1, y, jungle, lavaOk);
		NextCount(x + 1, y, jungle, lavaOk);
		NextCount(x, y - 1, jungle, lavaOk);
		NextCount(x, y + 1, jungle, lavaOk);
	}
}
