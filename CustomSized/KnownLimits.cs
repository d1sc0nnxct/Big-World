using System.Runtime.CompilerServices;

namespace BigWorld.CustomSized;

public static class KnownLimits
{
	public const int OverhauledMinX = 1_500;
	public const int NormalMinX = 4_200;
	public const int ComfortNormalMaxX = 9_000;
	public const int NormalMaxX = 12_000;
	public const int OverhauledMinY = 500;

	private const int MapLoad = 4;

	/// <summary>Tiles allocated past the edges of big worlds, see <see cref="WorldSettings" /></summary>
	public const int EdgeMarginX = 200;
	public const int EdgeMarginY = 150;

	/// <summary>Further, positions in pixels are not precise enough</summary>
	public static int MaxX => GiantWorlds.Enabled ? 250_000 : ushort.MaxValue / Main.sectionWidth * Main.sectionWidth;

	/// <summary>The tallest world of this width, from how many tiles there can be</summary>
	public static int MaxY(int sizeX)
	{
		long tiles = GiantWorlds.Enabled ? uint.MaxValue : Array.MaxLength;
		long allocated = tiles / Math.Max(8401, sizeX + 2 * EdgeMarginX);
		int side = GiantWorlds.Enabled ? MaxX : ushort.MaxValue;
		return (int)Math.Min(side / Main.sectionHeight, allocated / Main.sectionHeight - 1) * Main.sectionHeight;
	}

	/// <summary>Memory of each tile: the game's data, the data other mods add to every tile, and the map on clients</summary>
	public static int BytesPerTile()
	{
		Delegate? resizers = (Delegate?)typeof(Main).Assembly.GetType("Terraria.TileData")
			?.GetField("OnSetLength", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
		int bytes = resizers?.GetInvocationList().Sum(resizer => SizeOf(resizer.Method.DeclaringType!.GetGenericArguments()[0])) ?? 14;
		return bytes + (Main.dedServ ? 0 : MapLoad);
	}

	public static int SizeOf(Type type)
	{
		return (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;
	}

	public static bool IsVanillaSize(int sizeX, int sizeY)
	{
		return (sizeX, sizeY) is (4200, 1200) or (6400, 1800) or (8400, 2400);
	}

	/// <summary>
	/// Memory a world of this size needs while generating and saving: the tile data, about a third more for the
	/// generation's temporary data, and the map on clients (needed to play it). Saves of worlds bigger than vanilla are
	/// streamed to the disk (<see cref="LowMemory" />), vanilla sized ones hold the file in memory a few times.
	/// </summary>
	public static long EstimatedBytes(int sizeX, int sizeY)
	{
		long tiles = (long)sizeX * sizeY;
		long bytes = tiles * BytesPerTile() * 4 / 3;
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
