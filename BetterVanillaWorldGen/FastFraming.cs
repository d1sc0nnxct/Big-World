namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Framing (which picture of a block or wall is drawn) took a quarter of world generation, and is thrown away: the world
/// file only stores the frames of furniture and the like, terrain and walls are framed again when the world is loaded.
/// <para />
/// During generation, the square framing done after every placed tile or wall does for terrain only what lasts: the
/// random draws (a seed still gives the same world), clearing the shape and paint of empty tiles, waking up liquids, and
/// other mods' GlobalTile.TileFrame. Anything else (furniture, plants, vines, modded tiles and walls) is framed by
/// vanilla.
/// </summary>
public static class FastFraming
{
	private static readonly List<ILHook> Hooks = new();
	private static bool[] Plain = Array.Empty<bool>();

	public static void Enable()
	{
		if (Hooks.Count > 0 || !GameVersion.OverhaulMatchesGame)
			return;

		MethodInfo? tileFrame = typeof(WorldGen).GetMethod(nameof(WorldGen.TileFrame));
		MethodInfo? wallFrame = typeof(Framing).GetMethod(nameof(Framing.WallFrame));
		if (tileFrame != null && ModCompatibility.ForeignHookOwners(tileFrame).Count == 0)
		{
			// Furniture, plants, vines and self framed blocks have lasting effects when framed. 49 and 80 have their own checks
			Plain = new bool[TileLoader.TileCount];
			for (int type = 0; type < TileID.Count; type++)
				Plain[type] = !Main.tileFrameImportant[type] && !TileID.Sets.IsVine[type] &&
				              type is not (>= 255 and <= 268 or 385 or >= 446 and <= 448 or 49 or 80);
			Replace(typeof(DesertBiome), nameof(CleanupArea));
		}

		if (wallFrame != null && ModCompatibility.ForeignHookOwners(wallFrame).Count == 0 && !ModContent
			    .GetContent<GlobalWall>().Any(wall => wall.GetType().GetMethod(nameof(GlobalWall.WallFrame))!.DeclaringType != typeof(GlobalWall)))
			Replace(typeof(WorldGen), nameof(WorldGen.SquareWallFrame));
	}

	public static void Disable()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	private static void Replace(Type type, string name)
	{
		MethodInfo? vanilla = type.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		if (vanilla != null && HookMerge.ReplaceBody(vanilla, typeof(FastFraming).GetMethod(name)!, $"{type.Name}.{name}") is { } hook)
			Hooks.Add(hook);
	}

	/// <summary>
	/// The underground desert frames all of its tiles five times each: the last time, done by the tile at their right, is
	/// what stays. For terrain, the first four only draw their random number.
	/// </summary>
	public static void CleanupArea(Rectangle area)
	{
		int right = Math.Min(area.Right + 20, Main.maxTilesX - 1);
		int top = Math.Max(area.Top - 20, 1), bottom = Math.Min(area.Bottom + 20, Main.maxTilesY - 1);
		for (int i = Math.Max(area.Left - 20, 1); i < right; i++)
		for (int j = top; j < bottom; j++)
		{
			WorldGen.SquareWallFrame(i, j);
			bool lastColumn = i + 1 >= right;
			Frame(i, j, lastColumn);
			Frame(i + 1, j, lastColumn);
			Frame(i - 1, j, true);
			Frame(i, j + 1, lastColumn || j + 1 >= bottom);
			Frame(i, j - 1, lastColumn || j - 1 < top);
		}
	}

	/// <summary>WorldGen.TileFrame(i, j, true), or only its lasting effects for terrain that is framed again later</summary>
	private static void Frame(int i, int j, bool last)
	{
		if (i <= 5 || j <= 5 || i >= Main.maxTilesX - 5 || j >= Main.maxTilesY - 5)
			return;
		Tile tile = Main.tile[i, j];
		if (last || tile.LiquidAmount > 0 || !WorldGen.noTileActions || (tile.HasTile && !Plain[tile.TileType]))
		{
			WorldGen.TileFrame(i, j, true);
			return;
		}

		if (!tile.HasTile)
		{
			tile.IsHalfBlock = false;
			tile.ClearBlockPaintAndCoating();
			tile.Slope = SlopeType.Solid;
			return;
		}

		bool resetFrame = true, noBreak = false;
		if (TileLoader.TileFrame(i, j, tile.TileType, ref resetFrame, ref noBreak) && resetFrame)
			WorldGen.genRand.Next(0, 3);
	}

	public static void SquareWallFrame(int i, int j, bool resetFrame)
	{
		for (int x = i - 1; x <= i + 1; x++)
		for (int y = j - 1; y <= j + 1; y++)
		{
			if (x <= 0 || y <= 0 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1)
				continue;
			Tile tile = Main.tile[x, y];
			if (tile.WallType >= WallID.Count)
			{
				Framing.WallFrame(x, y, resetFrame && x == i && y == j);
			}
			else if (tile.WallType == 0)
			{
				tile.WallColor = PaintID.None;
				tile.ClearWallPaintAndCoating();
			}
			else if (resetFrame && x == i && y == j && Main.wallLargeFrames[tile.WallType] == 0)
			{
				WorldGen.genRand.Next(0, 3);
				if (tile.WallType == 21)
					WorldGen.genRand.Next(2);
			}
		}
	}
}
