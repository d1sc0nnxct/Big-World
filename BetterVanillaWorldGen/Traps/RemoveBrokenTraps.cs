namespace BigWorld.BetterVanillaWorldGen.Traps;

/// <summary>
/// Vanilla's "Remove Broken Traps": every wire that does not link a trap to a trigger is removed with what it links.
/// Vanilla kept every wire already seen in a list it searched for each wire tile, which grows with the square of the
/// wires (7 minutes on a 32000x12000 world with many mods). The same, with sets for what is only searched: same world.
/// </summary>
public class RemoveBrokenTraps : ControlledWorldGenPass
{
	public RemoveBrokenTraps(float weight) : base("Remove Broken Traps", weight)
	{
	}

	protected override void ApplyPass()
	{
		if (WorldGen.noTrapsWorldGen && !WorldGen.tenthAnniversaryWorldGen && !WorldGen.notTheBees)
			return;
		Progress.Message = Lang.gen[82].Value;
		HashSet<Point> seen = new();
		const int border = 50;
		for (int x = border; x < Main.maxTilesX - border; x++)
		{
			Progress.Set((double)(x - border) / (Main.maxTilesX - border * 2));
			for (int y = 50; y < Main.maxTilesY - 50; y++)
				if (Main.tile[x, y].RedWire && !seen.Contains(new Point(x, y)))
					Clear(new Point(x, y), seen);
		}
	}

	/// <summary>WorldGen.ClearBrokenTraps: same visiting order and duplicates (they decide what is killed twice)</summary>
	private static void Clear(Point start, HashSet<Point> seen)
	{
		List<Point> current = new(), next = new() { start };
		List<Point> linked = new();
		HashSet<Point> linkedSet = new();
		bool trap = false, trigger = false;
		while (next.Count > 0)
		{
			(current, next) = (next, current);
			next.Clear();
			foreach (Point point in current)
			{
				if (!WorldGen.InWorld(point.X, point.Y, 5))
					continue;
				Tile tile = Main.tile[point.X, point.Y];
				if (!tile.RedWire)
					continue;
				seen.Add(point);
				linked.Add(point);
				linkedSet.Add(point);
				trap |= WorldGen.IsItATrap(tile);
				trigger |= WorldGen.IsItATrigger(tile);
				if (trap && trigger)
					return;
				foreach (Point neighbour in new[]
				         {
					         new Point(point.X - 1, point.Y), new Point(point.X + 1, point.Y), new Point(point.X, point.Y - 1),
					         new Point(point.X, point.Y + 1)
				         })
					if (!linkedSet.Contains(neighbour))
						next.Add(neighbour);
			}
		}

		foreach (Point point in linked)
		{
			Tile tile = Main.tile[point.X, point.Y];
			tile.RedWire = false;
			if (WorldGen.IsItATrap(tile))
			{
				if (tile.HasActuator)
					tile.HasActuator = false;
				else if (tile.TileType != TileID.Statues)
					WorldGen.KillTile(point.X, point.Y);
			}
			else if (WorldGen.IsItATrigger(tile))
			{
				if (tile.TileType == TileID.MinecartTrack)
					tile.TileFrameX = 1;
				else
					WorldGen.KillTile(point.X, point.Y);
			}
		}
	}
}
