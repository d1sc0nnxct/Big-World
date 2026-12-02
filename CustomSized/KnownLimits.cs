namespace BigWorld.CustomSized;

public static class KnownLimits
{
	public const int OverhauledMinX = 1_500;
	public const int NormalMinX = 4_200;
	public const int ComfortNormalMaxX = 9_000;
	public const int NormalMaxX = 12_000;
	public const int OverhauledMinY = 500;

	public const int DataLoad = 8;
	public const int MapLoad = 4;
	public const int LiquidLoad = 2;
	public const int WallLoad = 2;
	public const int TileLoad = 2;
	public const int EweLoad = DataLoad + MapLoad + LiquidLoad + WallLoad + TileLoad;

	public static bool IsVanillaSize(int sizeX, int sizeY)
	{
		return (sizeX, sizeY) is (4200, 1200) or (6400, 1800) or (8400, 2400);
	}

	public static bool WillCrashMissingEwe(int sizeX, int sizeY)
	{
		return (long)sizeX * sizeY * EweLoad > GC.GetGCMemoryInfo().TotalAvailableMemoryBytes; // long: int overflowed past ~119M tiles and disabled this check
	}

	/// <summary>
	/// Memory a world of this size needs while generating and saving: the tile data, about a third more for the
	/// generation's temporary data, and the map on clients (needed to play it). Saves of worlds bigger than vanilla are
	/// streamed to the disk (<see cref="LowMemory" />), vanilla sized ones hold the file in memory a few times.
	/// </summary>
	public static long EstimatedBytes(int sizeX, int sizeY)
	{
		long tiles = (long)sizeX * sizeY;
		long perTile = EweLoad - (Main.dedServ ? MapLoad : 0);
		long bytes = tiles * perTile + tiles * EweLoad / 3;
		if (tiles <= 8400L * 2400)
			bytes += tiles * 4;
		return bytes;
	}

	/// <summary>Physical memory not used by any program (this one included), as of the last garbage collection</summary>
	public static long FreeBytes()
	{
		GCMemoryInfo info = GC.GetGCMemoryInfo();
		return info.TotalAvailableMemoryBytes - info.MemoryLoadBytes;
	}
}
