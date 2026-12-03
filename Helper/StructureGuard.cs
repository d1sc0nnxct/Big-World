using System.Threading.Tasks;

namespace BigWorld.Helper;

/// <summary>
/// Structures of other mods: what a step of another mod built (small areas where it changed the walls: not its terrain,
/// its ores or what it scattered all over the world) is protected in <see cref="GenVars.structures" />, which vanilla and most mods check
/// before placing theirs. A step that still changes the structures of another mod is logged.
/// </summary>
public static class StructureGuard
{
	private const int Cell = 20;
	private const int MaxCells = 15; // 300 tiles: bigger is terrain or a biome
	private const int MaxStructures = 60; // More is something scattered all over the world (ores, piles, plants)
	private const float MaxShare = 0.03f;

	private static readonly List<(Rectangle Area, string Owner)> Protected = new();
	private static readonly List<Rectangle> Added = new(); // Everything Big World protected (with the spawn area)
	private static StructureMap? Map;
	private static bool Released;

	private static readonly FieldInfo? Lock = typeof(StructureMap).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo? ProtectedList =
		typeof(StructureMap).GetField("_protectedStructures", BindingFlags.Instance | BindingFlags.NonPublic);

	/// <summary>A new world: a new map</summary>
	private static void Use(StructureMap map)
	{
		if (ReferenceEquals(Map, map))
			return;
		Map = map;
		lock (Added)
		{
			Protected.Clear();
			Added.Clear();
			Released = false;
		}
	}

	public static void Protect(Rectangle area)
	{
		Use(GenVars.structures);
		lock (Added)
		{
			if (Released)
				return;
			Map!.AddProtectedStructure(area);
			Added.Add(area);
		}
	}

	/// <summary>
	/// When the generation makes no progress: a mod may retry forever places refused only because of what Big World
	/// protected (some always try near spawn), which is then no longer protected, for the rest of the world
	/// </summary>
	public static void Release()
	{
		lock (Added)
		{
			if (Released || Map == null || !ReferenceEquals(Map, GenVars.structures) || Added.Count == 0 ||
			    Lock?.GetValue(Map) is not { } mapLock || ProtectedList?.GetValue(Map) is not List<Rectangle> list)
				return;
			lock (mapLock)
				foreach (Rectangle area in Added)
					list.Remove(area);
			Added.Clear();
			Protected.Clear();
			Released = true;
			FastStructureMap.Version++;
		}

		BigWorldMod.Instance.Logger.Info(
			"A step could not place what it wanted: the spawn area and the structures protected by Big World are no longer protected");
	}

	public static int[]? Before(GenPass pass)
	{
		if (!WorldgenSettings.Instance.ProtectStructures || GenVars.structures == null || !Other(pass))
			return null;
		Use(GenVars.structures);
		return Released ? null : Hashes();
	}

	public static void After(GenPass pass, int[]? before)
	{
		if (before == null || !ReferenceEquals(Map, GenVars.structures))
			return;
		int[] after = Hashes();
		int width = Width, height = before.Length / width;
		bool[] changed = new bool[before.Length];
		int count = 0;
		for (int i = 0; i < before.Length; i++)
			if (changed[i] = before[i] != after[i])
				count++;
		// Biomes, cleanups and other steps over the whole world: they go through everything
		if (count > before.Length * MaxShare)
			return;

		string owner = Replacer.PassOwner(pass);
		List<string> overwritten = new();
		foreach ((Rectangle area, string other) in Protected)
			if (other != owner && Any(changed, width, area) && !overwritten.Contains(other))
				overwritten.Add(other);
		if (overwritten.Count > 0)
			BigWorldMod.Instance.Logger.Warn(
				$"Step \"{pass.Name}\" of {owner} changed structures of {string.Join(", ", overwritten)}");

		List<Rectangle> structures = new();
		Stack<int> stack = new();
		for (int start = 0; start < changed.Length; start++)
		{
			if (!changed[start])
				continue;
			int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
			changed[start] = false;
			stack.Push(start);
			while (stack.TryPop(out int i))
			{
				int x = i % width, y = i / width;
				(left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
				for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, width - 1); nx++)
				for (int ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, height - 1); ny++)
					if (changed[ny * width + nx])
					{
						changed[ny * width + nx] = false;
						stack.Push(ny * width + nx);
					}
			}

			if (right - left < MaxCells && bottom - top < MaxCells)
				structures.Add(new Rectangle(left * Cell, top * Cell, (right - left + 1) * Cell, (bottom - top + 1) * Cell));
		}

		if (structures.Count is 0 or > MaxStructures)
			return;
		foreach (Rectangle area in structures)
		{
			Protect(area);
			Protected.Add((area, owner));
		}

		BigWorldMod.Instance.Logger.Info($"{structures.Count} structures of step \"{pass.Name}\" of {owner} protected");
	}

	private static bool Other(GenPass pass)
	{
		string owner = Replacer.PassOwner(pass);
		return owner != "Terraria" && owner != BigWorldMod.Instance.DisplayNameClean;
	}

	private static int Width => (Main.maxTilesX + Cell - 1) / Cell;

	private static bool Any(bool[] changed, int width, Rectangle area)
	{
		for (int x = area.Left / Cell; x < area.Right / Cell; x++)
		for (int y = area.Top / Cell; y < area.Bottom / Cell; y++)
			if (changed[y * width + x])
				return true;
		return false;
	}

	/// <summary>
	/// One hash of the walls of each cell: buildings have walls, ores and plants do not.
	/// shortcut: a step that only removes blocks of a structure (a tunnel through it) is not seen, hash blocks too if needed.
	/// </summary>
	private static int[] Hashes()
	{
		int width = Width, height = (Main.maxTilesY + Cell - 1) / Cell;
		int[] hashes = new int[width * height];
		Parallel.For(0, width, cx =>
		{
			for (int cy = 0; cy < height; cy++)
			{
				int hash = 17;
				for (int x = cx * Cell; x < Math.Min(cx * Cell + Cell, Main.maxTilesX); x++)
				for (int y = cy * Cell; y < Math.Min(cy * Cell + Cell, Main.maxTilesY); y++)
				{
					hash = unchecked(hash * 31 + Main.tile[x, y].WallType);
				}

				hashes[cy * width + cx] = hash;
			}
		});
		return hashes;
	}
}
