using System.Runtime.CompilerServices;

namespace BigWorld.Helper;

/// <summary>
/// <see cref="StructureMap.CanPlace(Rectangle, bool[], int)" /> compares the area with every protected structure of the
/// world: thousands on huge worlds, for each of the thousands of places a step tries (most of Remnants' "Microdungeons" on a
/// 32000 wide world). The same check, with the structures sorted in a grid of the world: only those near the area.
/// </summary>
public class FastStructureMap : ModSystem
{
	private const int Cell = 128;

	private static readonly FieldInfo? Lock = typeof(StructureMap).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic);
	private static readonly FieldInfo? Protected =
		typeof(StructureMap).GetField("_protectedStructures", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly ConditionalWeakTable<StructureMap, Grid> Grids = new();

	/// <summary>Changed when protected structures are removed (<see cref="StructureGuard.Release" />): the grid is made again</summary>
	public static int Version;

	private Hook? Hook;

	private class Grid
	{
		public readonly Dictionary<int, List<Rectangle>> Cells = new();
		public int Count, Version, Columns;
	}

	private delegate bool CanPlaceDelegate(StructureMap self, Rectangle area, bool[] validTiles, int padding);

	public override void Load()
	{
		MethodInfo? canPlace = typeof(StructureMap).GetMethod(nameof(StructureMap.CanPlace),
			new[] { typeof(Rectangle), typeof(bool[]), typeof(int) });
		if (canPlace != null && Lock != null && Protected != null)
			Hook = new Hook(canPlace, CanPlace);
	}

	public override void Unload()
	{
		Hook?.Dispose();
		Hook = null;
	}

	private static bool CanPlace(CanPlaceDelegate orig, StructureMap self, Rectangle area, bool[] validTiles, int padding)
	{
		if (Lock!.GetValue(self) is not { } mapLock || Protected!.GetValue(self) is not List<Rectangle> list)
			return orig(self, area, validTiles, padding);
		lock (mapLock)
		{
			if (area.X < 0 || area.Y < 0 || area.X + area.Width > Main.maxTilesX - 1 || area.Y + area.Height > Main.maxTilesY - 1)
				return false;
			Rectangle padded = new(area.X - padding, area.Y - padding, area.Width + padding * 2, area.Height + padding * 2);
			Grid grid = Update(self, list);
			// Cells of the area, clamped to the world like the structures in the grid
			int left = Math.Clamp(padded.X, 0, Main.maxTilesX - 1) / Cell, right = Math.Clamp(padded.Right - 1, 0, Main.maxTilesX - 1) / Cell;
			int top = Math.Clamp(padded.Y, 0, Main.maxTilesY - 1) / Cell, bottom = Math.Clamp(padded.Bottom - 1, 0, Main.maxTilesY - 1) / Cell;
			for (int cx = left; cx <= right; cx++)
			for (int cy = top; cy <= bottom; cy++)
				if (grid.Cells.TryGetValue(cy * grid.Columns + cx, out List<Rectangle>? near))
					foreach (Rectangle structure in near)
						if (padded.Intersects(structure))
							return false;

			for (int x = padded.X; x < padded.X + padded.Width; x++)
			for (int y = padded.Y; y < padded.Y + padded.Height; y++)
			{
				Tile tile = Main.tile[x, y];
				if (tile.HasTile && !validTiles[tile.TileType])
					return false;
			}

			return true;
		}
	}

	/// <summary>The structures added since the last check go in the grid (all of them again after a removal)</summary>
	private static Grid Update(StructureMap map, List<Rectangle> list)
	{
		Grid grid = Grids.GetValue(map, _ => new Grid());
		int columns = Main.maxTilesX / Cell + 1;
		if (grid.Version != Version || grid.Count > list.Count || grid.Columns != columns)
		{
			grid.Cells.Clear();
			grid.Count = 0;
			grid.Version = Version;
			grid.Columns = columns;
		}

		for (; grid.Count < list.Count; grid.Count++)
		{
			Rectangle structure = list[grid.Count];
			if (structure.Width <= 0 || structure.Height <= 0)
				continue; // Intersects nothing
			// Cells it covers, clamped to the world (a structure outside of it only meets areas outside of it, refused above)
			int left = Math.Clamp(structure.X, 0, Main.maxTilesX - 1) / Cell, right = Math.Clamp(structure.Right - 1, 0, Main.maxTilesX - 1) / Cell;
			int top = Math.Clamp(structure.Y, 0, Main.maxTilesY - 1) / Cell, bottom = Math.Clamp(structure.Bottom - 1, 0, Main.maxTilesY - 1) / Cell;
			for (int cx = left; cx <= right; cx++)
			for (int cy = top; cy <= bottom; cy++)
			{
				if (!grid.Cells.TryGetValue(cy * columns + cx, out List<Rectangle>? cell))
					grid.Cells[cy * columns + cx] = cell = new List<Rectangle>();
				cell.Add(structure);
			}
		}

		return grid;
	}
}
