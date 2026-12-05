namespace BigWorld.BetterVanillaWorldGen.DungeonStuff;

/// <summary>
/// The dungeon is a random walk of halls and rooms, with more steps on wider worlds. The walk only checks a straight
/// line ahead for dungeon walls and picks any direction when all four are taken, so on worlds wider than Large it kept
/// crossing itself into a scrambled block. Before each hall, when the walk is in a crowded area, the hall starts from
/// the least crowded of some rooms already made instead: the dungeon grows outwards like a tree, still connected.
/// Vanilla's dungeon (and other mods' copies calling its DungeonHalls) and the overhauled one both do it.
/// </summary>
public class DungeonLayout : ModSystem
{
	/// <summary>Share of dungeon wall around the walk above which it moves</summary>
	private const double Crowded = 0.45;

	/// <summary>Share of open dungeon (wall, no block) around a room above which it is not made: it only widened an
	/// opening already there into a shapeless hole</summary>
	private const double Open = 0.25;

	private const int Width = 90, Height = 60, Step = 3, Tries = 20, MinRooms = 15;

	public override void Load()
	{
		On_WorldGen.DungeonHalls += SpreadHalls;
		On_WorldGen.DungeonRoom += SkipRooms;
	}

	public override void Unload()
	{
		On_WorldGen.DungeonHalls -= SpreadHalls;
		On_WorldGen.DungeonRoom -= SkipRooms;
	}

	public static bool Wanted => Main.maxTilesX > 8400;

	private static void SpreadHalls(On_WorldGen.orig_DungeonHalls orig, int i, int j, ushort tileType, int wallType,
		bool forceX)
	{
		if (forceX && SkipSideHall(i, j, (ushort)wallType))
			return;
		if (!forceX && Wanted && GenVars.numDRooms > 0)
			(i, j) = Start(i, j, (ushort)wallType, GenVars.numDRooms, room => (GenVars.dRoomX[room], GenVars.dRoomY[room]));
		orig(i, j, tileType, wallType, forceX);
	}

	private static void SkipRooms(On_WorldGen.orig_DungeonRoom orig, int i, int j, ushort tileType, int wallType)
	{
		if (!Skip(i, j, (ushort)wallType, GenVars.numDRooms))
			orig(i, j, tileType, wallType);
	}

	/// <summary>
	/// The way up to the entrance makes side halls (each with a room at its end): along a long way up they piled into
	/// wide holes around it. Not made where the dungeon is already crowded
	/// </summary>
	public static bool SkipSideHall(int x, int y, ushort wallType) => Wanted && Density(x, y, wallType) > Crowded;

	/// <summary>A room is not made where the dungeon is already open, once there are enough for its chests and statues</summary>
	public static bool Skip(int x, int y, ushort wallType, int rooms) =>
		Wanted && rooms >= MinRooms && Density(x, y, wallType, true) > Open;

	/// <summary>
	/// Where the next hall starts: here when a direction is free and the area is not crowded, else the best of some rooms
	/// already made: one with a free direction, then the least crowded (here when none is better)
	/// </summary>
	public static (int x, int y) Start(int x, int y, ushort wallType, int rooms, Func<int, (int x, int y)> room)
	{
		double Score(int i, int j) => (FreeDirections(i, j, wallType) > 0 ? 0 : 1) + Density(i, j, wallType);
		double best = Score(x, y);
		if (best < Crowded)
			return (x, y);
		(int x, int y) start = (x, y);
		for (int i = 0; i < Tries; i++)
		{
			// Not the first rooms: the way down from the entrance, narrow so not crowded, where halls made a second shaft
			(int x, int y) candidate = room(WorldGen.genRand.Next(Math.Min(rooms / 5, rooms - 1), rooms));
			double score = Score(candidate.x, candidate.y);
			if (score < best)
			{
				best = score;
				start = candidate;
			}
		}

		return start;
	}

	/// <summary>The highest dungeon wall within 60 tiles sideways of a point, a few tiles inside the dungeon</summary>
	public static (int x, int y) Top(int x, int y, ushort wallType)
	{
		(int x, int y) top = (x, y);
		for (int i = Math.Max(x - 60, 10); i < Math.Min(x + 60, Main.maxTilesX - 10); i++)
		for (int j = 10; j < top.y; j++)
			if (Main.tile[i, j].WallType == wallType)
			{
				top = (i, j + 5);
				break;
			}

		return top;
	}

	/// <summary>Hall length vanilla checks at most (35 to 80)</summary>
	private const int Reach = 80;

	/// <summary>
	/// Directions (up, down, left, right) in which a hall from here meets no other part of the dungeon: vanilla's own
	/// check, which picks any direction when none is free, and the hall then crosses the dungeon
	/// </summary>
	private static int FreeDirections(int x, int y, ushort wallType)
	{
		int free = 0;
		foreach ((int dx, int dy) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) })
		{
			bool left = false, blocked = false;
			for (int k = 1; k <= Reach && !blocked; k++)
			{
				int i = x + dx * k, j = y + dy * k;
				if (!WorldGen.InWorld(i, j, 10))
				{
					blocked = true;
					break;
				}

				if (Main.tile[i, j].WallType != wallType)
					left = true;
				else if (left)
					blocked = true;
			}

			if (!blocked)
				free++;
		}

		return free;
	}

	/// <summary>Share of dungeon wall (without a block when open) in the area around a point, sampled</summary>
	private static double Density(int x, int y, ushort wallType, bool open = false)
	{
		int found = 0, total = 0;
		for (int i = Math.Max(x - Width / 2, 0); i < Math.Min(x + Width / 2, Main.maxTilesX); i += Step)
		for (int j = Math.Max(y - Height / 2, 0); j < Math.Min(y + Height / 2, Main.maxTilesY); j += Step)
		{
			total++;
			Tile tile = Main.tile[i, j];
			if (tile.WallType == wallType && !(open && tile.HasTile))
				found++;
		}

		return total == 0 ? 1 : (double)found / total;
	}
}
