using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terraria.DataStructures;
using Terraria.WorldBuilding;

namespace BigWorld.Editor;

/// <summary>XNA's own hash of a point is X ^ Y: in a dense area most are the same, and sets of them were very slow</summary>
public class PointHash : IEqualityComparer<Point>
{
	public static readonly PointHash Use = new();

	public bool Equals(Point a, Point b) => a.X == b.X && a.Y == b.Y;
	public int GetHashCode(Point point) => unchecked(point.X * 65537 + point.Y);
}

/// <summary>Everything done in the editor, to undo and redo it. An entry holds the other version of what it changed</summary>
public static class History
{
	private const int Kept = 100;

	/// <summary>Of all steps together (20 bytes each)</summary>
	private const long KeptTiles = 40_000_000;

	public abstract class Entry
	{
		public virtual long Size => 0;

		/// <summary>Exchanges the world's version with the kept one: undoes, then redoes</summary>
		public abstract void Swap();
	}

	private static readonly List<Entry> Done = new(), Undone = new();
	private static Stroke? Current;

	public static int UndoSteps => Done.Count;
	public static int RedoSteps => Undone.Count;

	public static void Clear()
	{
		Done.Clear();
		Undone.Clear();
		Current = null;
	}

	public static void Push(Entry entry)
	{
		Done.Add(entry);
		Undone.Clear();
		Trim();
	}

	private static void Trim()
	{
		long tiles = Done.Sum(entry => entry.Size);
		while (Done.Count > 1 && (Done.Count > Kept || tiles > KeptTiles))
		{
			tiles -= Done[0].Size;
			Done.RemoveAt(0);
		}
	}

	private static Stroke? Stroking()
	{
		if (WorldEditor.Simulating)
			return null; // The whole simulation is one entry
		if (Current == null)
			Push(Current = new Stroke());
		return Current;
	}

	/// <summary>Before a tile changes</summary>
	public static void Record(int x, int y)
	{
		if (!WorldGen.InWorld(x, y))
			return;
		EditorMap.Touch(x, y);
		EditorNet.Changed(x, y);
		if (Stroking() is not { } stroke)
			return;
		if (stroke.Patches.Count == 0 || stroke.Patches[^1] is not Cells cells)
			stroke.Patches.Add(cells = new Cells());
		cells.Tiles.TryAdd(new Point(x, y), TileCopy.Of(x, y));
	}

	/// <summary>Before all of an area changes</summary>
	public static void Record(Rectangle area)
	{
		area = Rectangle.Intersect(area, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
		if (area.IsEmpty)
			return;
		EditorMap.Touch(area);
		EditorNet.Changed(area);
		Stroking()?.Patches.Add(new Whole { Tiles = new TileArea(area) });
	}

	/// <summary>Before chests, signs, tile entities or NPCs change</summary>
	public static void RecordObjects()
	{
		EditorNet.ObjectsChange();
		if (Stroking() is { } stroke)
			stroke.Before ??= new WorldObjects();
	}

	public static void EndStroke()
	{
		if (Current == null)
			return;
		if (Current.Before != null)
			Current.After = new WorldObjects();
		Current = null;
		Trim();
	}

	public static void Undo() => Move(Done, Undone);
	public static void Redo() => Move(Undone, Done);

	private static void Move(List<Entry> from, List<Entry> to)
	{
		if (WorldEditor.Busy || WorldEditor.Simulating)
			return;
		EndStroke();
		if (from.Count == 0)
			return;
		Entry entry = from[^1];
		from.RemoveAt(from.Count - 1);
		entry.Swap();
		to.Add(entry);
		Main.refreshMap = true;
	}

	/// <summary>The tiles a part of a stroke changed, as they were before it</summary>
	private abstract class Patch
	{
		public abstract long Size { get; }
		public abstract void Swap();
		public abstract ICollection<Point> Edge { get; }
	}

	private class Cells : Patch
	{
		public readonly Dictionary<Point, TileCopy> Tiles = new(PointHash.Use);
		public override long Size => Tiles.Count * 3; // With the dictionary
		public override ICollection<Point> Edge => Tiles.Keys;

		public override void Swap()
		{
			foreach (Point point in Tiles.Keys.ToArray())
			{
				TileCopy now = TileCopy.Of(point.X, point.Y);
				Tiles[point].To(point.X, point.Y);
				Tiles[point] = now;
				EditorMap.Touch(point.X, point.Y);
				EditorNet.Changed(point.X, point.Y);
			}
		}
	}

	private class Whole : Patch
	{
		public TileArea Tiles = null!;
		public override long Size => Tiles.Tiles.Length;
		public override ICollection<Point> Edge => EditorTools.Border(Tiles.Area).ToList();

		public override void Swap()
		{
			TileArea now = new(Tiles.Area);
			Tiles.To(Tiles.Area.Location);
			Tiles = now;
			EditorMap.Touch(Tiles.Area);
			EditorNet.Changed(Tiles.Area);
		}
	}

	private class Stroke : Entry
	{
		public readonly List<Patch> Patches = new();
		public WorldObjects? Before, After;
		private bool Undone;

		public override long Size => Patches.Sum(patch => patch.Size);

		public override void Swap()
		{
			// The last one first, then when it is done again the first one first
			Patches.Reverse();
			foreach (Patch patch in Patches)
				patch.Swap();
			if (Before != null && After != null)
			{
				EditorNet.ObjectsChange();
				if (Undone)
					After.Restore(Before);
				else
					Before.Restore(After);
			}

			Undone = !Undone;
			foreach (Patch patch in Patches)
				WorldEditor.Frame(patch.Edge);
		}
	}
}

/// <summary>The vanilla data of a tile (other mods' own tile data is not kept)</summary>
public record struct TileCopy(TileTypeData Type, WallTypeData Wall, LiquidData Liquid, TileWallWireStateData State, TileWallBrightnessInvisibilityData Look)
{
	public static TileCopy Of(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return new TileCopy(tile.Get<TileTypeData>(), tile.Get<WallTypeData>(), tile.Get<LiquidData>(), tile.Get<TileWallWireStateData>(),
			tile.Get<TileWallBrightnessInvisibilityData>());
	}

	public readonly void To(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		tile.Get<TileTypeData>() = Type;
		tile.Get<WallTypeData>() = Wall;
		tile.Get<LiquidData>() = Liquid;
		tile.Get<TileWallWireStateData>() = State;
		tile.Get<TileWallBrightnessInvisibilityData>() = Look;
	}
}

/// <summary>A copy of the tiles of an area, by columns. It does not change: undo steps and copied tiles can share it</summary>
public class TileArea
{
	public readonly Rectangle Area;
	public readonly TileCopy[] Tiles;

	public TileArea(Rectangle area, TileCopy[]? tiles = null)
	{
		Area = area;
		Tiles = tiles ?? new TileCopy[area.Width * area.Height];
		if (tiles == null)
			Columns(area.Width, area.Height, x =>
			{
				for (int y = 0; y < area.Height; y++)
					Tiles[x * area.Height + y] = TileCopy.Of(area.X + x, area.Y + y);
			});
	}

	public ref TileCopy this[int x, int y] => ref Tiles[x * Area.Height + y];

	/// <summary>Writes it in the world, as much of it as is inside</summary>
	public void To(Point at)
	{
		Columns(Area.Width, Area.Height, x =>
		{
			if (at.X + x < 0 || at.X + x >= Main.maxTilesX)
				return;
			for (int y = Math.Max(0, -at.Y); y < Math.Min(Area.Height, Main.maxTilesY - at.Y); y++)
				Tiles[x * Area.Height + y].To(at.X + x, at.Y + y);
		});
	}

	/// <summary>Tiles are stored by columns: several at once when there are many</summary>
	public static void Columns(int width, int height, Action<int> column)
	{
		if ((long)width * height > 50_000)
			Parallel.For(0, width, column);
		else
			for (int x = 0; x < width; x++)
				column(x);
	}
}

/// <summary>What is in the world besides tiles: chests, signs, tile entities, NPCs, the time, the dungeon's and spawn's places</summary>
public class WorldObjects
{
	private record NPCCopy(int Type, Vector2 Position, int Life, float[] AI, int HomeX, int HomeY, bool Homeless, string Name, int Variation, int Direction);

	/// <summary>Not copies (slow with many mods): whatever changes a chest first puts a copy of it in the world</summary>
	private readonly Chest?[] Chests = (Chest?[])Main.chest.Clone();
	private readonly Sign?[] Signs = Main.sign.Select(sign => sign == null ? null : new Sign { x = sign.x, y = sign.y, text = sign.text }).ToArray();
	private readonly Dictionary<int, TileEntity> Entities = new(TileEntity.ByID);
	private readonly NPCCopy?[] NPCs = Main.npc.Take(Main.maxNPCs).Select(npc => !npc.active ? null : new NPCCopy(npc.netID, npc.position, npc.life,
		(float[])npc.ai.Clone(), npc.homeTileX, npc.homeTileY, npc.homeless, npc.townNPC ? npc.GivenName : "", npc.townNpcVariationIndex, npc.direction)).ToArray();
	private readonly int NextEntity = TileEntity.TileEntitiesNextID;
	private readonly (int, int, int, int) Places = (Main.dungeonX, Main.dungeonY, Main.spawnTileX, Main.spawnTileY);
	private readonly (double, bool, int, bool, float) Time = (Main.time, Main.dayTime, Main.moonPhase, Main.raining, Main.maxRaining);

	private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

	public static Chest? CopyChest(Chest? chest)
	{
		if (chest == null)
			return null;
		Chest copy = (Chest)Clone.Invoke(chest, null)!;
		copy.item = chest.item.Select(item => item?.Clone()).ToArray()!;
		return copy;
	}

	/// <summary>The same items: they are only changed in a copy</summary>
	public static Chest MoveChest(Chest chest, int x, int y)
	{
		Chest copy = (Chest)Clone.Invoke(chest, null)!;
		(copy.x, copy.y) = (x, y);
		return copy;
	}

	/// <summary>The chests kept so far are no longer those of the world, which can change</summary>
	public static void Detach()
	{
		for (int i = 0; i < Main.chest.Length; i++)
			Main.chest[i] = CopyChest(Main.chest[i]);
	}

	/// <summary>Only what is different in another one: others can have changed the rest since</summary>
	public void Restore(WorldObjects now)
	{
		foreach (bool add in new[] { false, true })
		{
			for (int i = 0; i < Chests.Length; i++)
				if (Chests[i] != now.Chests[i])
					Put(Main.chest, i, add ? Chests[i] : null, add ? null : now.Chests[i], (a, b) => a.x == b.x && a.y == b.y);
			for (int i = 0; i < Signs.Length; i++)
				if (Signs[i]?.text != now.Signs[i]?.text || Signs[i]?.x != now.Signs[i]?.x || Signs[i]?.y != now.Signs[i]?.y)
					Put(Main.sign, i, add ? Signs[i] : null, add ? null : now.Signs[i], (a, b) => a.x == b.x && a.y == b.y);
		}

		// By place: online, the server gives them their IDs
		foreach ((int id, TileEntity entity) in now.Entities)
			if (Entities.GetValueOrDefault(id) != entity && TileEntity.ByPosition.Remove(entity.Position, out TileEntity? there))
				TileEntity.ByID.Remove(there.ID);

		foreach ((int id, TileEntity entity) in Entities)
			if (now.Entities.GetValueOrDefault(id) != entity)
			{
				if (TileEntity.ByPosition.Remove(entity.Position, out TileEntity? there))
					TileEntity.ByID.Remove(there.ID);
				if (TileEntity.ByID.ContainsKey(entity.ID))
					entity.ID = TileEntity.AssignNewID();
				TileEntity.ByID[entity.ID] = entity;
				TileEntity.ByPosition[entity.Position] = entity;
			}

		if (Main.netMode != NetmodeID.SinglePlayer)
			return; // The server's
		for (int i = 0; i < NPCs.Length; i++)
			if (NPCs[i]?.Type != now.NPCs[i]?.Type || NPCs[i]?.Position != now.NPCs[i]?.Position)
				Restore(i, NPCs[i]);
	}

	/// <summary>Takes one out of the world, or puts one in it where there is room</summary>
	private static void Put<T>(T?[] all, int index, T? added, T? removed, Func<T, T, bool> same) where T : class
	{
		if (removed != null)
		{
			int old = Array.FindIndex(all, other => other != null && same(other, removed));
			if (old >= 0)
				all[old] = null;
		}

		if (added == null)
			return;
		if (all[index] != null)
			index = Array.IndexOf(all, null);
		if (index >= 0)
			all[index] = added;
	}

	public void Restore()
	{
		for (int i = 0; i < Math.Min(Chests.Length, Main.chest.Length); i++)
			Main.chest[i] = Chests[i];
		Array.Copy(Signs, Main.sign, Math.Min(Signs.Length, Main.sign.Length));
		TileEntity.ByID.Clear();
		TileEntity.ByPosition.Clear();
		foreach ((int id, TileEntity entity) in Entities)
		{
			TileEntity.ByID[id] = entity;
			TileEntity.ByPosition[entity.Position] = entity;
		}

		TileEntity.TileEntitiesNextID = NextEntity;
		for (int i = 0; i < NPCs.Length; i++)
			Restore(i, NPCs[i]);
		(Main.dungeonX, Main.dungeonY, Main.spawnTileX, Main.spawnTileY) = Places;
		(Main.time, Main.dayTime, Main.moonPhase, Main.raining, Main.maxRaining) = Time;
	}

	private static void Restore(int index, NPCCopy? copy)
	{
		NPC now = Main.npc[index];
		if (copy == null)
		{
			now.active = false;
			return;
		}

		if (now.active && now.netID == copy.Type && now.position == copy.Position)
			return;
		NPC npc = Main.npc[index] = new NPC { whoAmI = index };
		npc.SetDefaults(copy.Type);
		npc.active = true;
		npc.position = copy.Position;
		npc.life = copy.Life;
		copy.AI.CopyTo(npc.ai, 0);
		(npc.homeTileX, npc.homeTileY, npc.homeless) = (copy.HomeX, copy.HomeY, copy.Homeless);
		npc.townNpcVariationIndex = copy.Variation;
		npc.direction = npc.spriteDirection = copy.Direction;
		if (copy.Name.Length > 0)
			npc.GivenName = copy.Name;
	}
}

/// <summary>
/// The whole world before something that can change all of it (a generation step, a simulation, playing). Afterwards only
/// what changed is kept.
/// </summary>
public class WorldEntry : History.Entry
{
	private readonly GenPass? Pass;
	private readonly List<IChanges> Tiles = new();
	private WorldObjects Objects = new();
	private bool Undone;

	private interface IChanges
	{
		/// <summary>Marks what changed and what is around it</summary>
		void Mark(BitArray tiles);
		void Keep();
		void Swap();
	}

	private class Changes<T> : IChanges where T : unmanaged, ITileData
	{
		private T[] Copy = (T[])Main.tile.GetData<T>().Clone();
		private int[] Indices = Array.Empty<int>();

		private IEnumerable<int> Changed()
		{
			const int chunk = 4096;
			T[] now = Main.tile.GetData<T>();
			for (int start = 0; start < Copy.Length; start += chunk)
			{
				int count = Math.Min(chunk, Copy.Length - start);
				if (Same(now, start, count))
					continue;
				for (int i = start; i < start + count; i++)
					if (!Same(now, i, 1))
						yield return i;
			}
		}

		private bool Same(T[] now, int start, int count) =>
			MemoryMarshal.AsBytes(Copy.AsSpan(start, count)).SequenceEqual(MemoryMarshal.AsBytes(now.AsSpan(start, count)));

		public void Mark(BitArray tiles)
		{
			int height = Column; // Tiles are stored by column
			foreach (int i in Changed())
				for (int x = -height; x <= height; x += height)
				for (int y = -1; y <= 1; y++)
					if (i + x + y >= 0 && i + x + y < tiles.Length)
						tiles[i + x + y] = true;
		}

		public void Keep()
		{
			Indices = Changed().ToArray();
			Copy = Indices.Select(i => Copy[i]).ToArray();
			Touch();
		}

		private void Touch()
		{
			int height = Column;
			Point last = default;
			foreach (int i in Indices)
			{
				Point block = new(i / height / 16, i % height / 16);
				if (block != last)
					EditorMap.Touch(i / height, i % height);
				last = block;
			}
		}

		public void Swap()
		{
			T[] now = Main.tile.GetData<T>();
			for (int i = 0; i < Indices.Length; i++)
				(now[Indices[i]], Copy[i]) = (Copy[i], now[Indices[i]]);
			Touch();
		}
	}

	/// <summary>Tiles of a column (the tilemap's own height is wrong in giant worlds)</summary>
	private static int Column => (int)(Unsafe.ByteOffset(ref Main.tile[0, 0].Get<TileTypeData>(), ref Main.tile[1, 0].Get<TileTypeData>()) / Unsafe.SizeOf<TileTypeData>());

	private WorldEntry(GenPass? pass)
	{
		Pass = pass;
		WorldObjects.Detach();
		Tiles.Add(new Changes<TileTypeData>());
		Tiles.Add(new Changes<WallTypeData>());
		Tiles.Add(new Changes<LiquidData>());
		Tiles.Add(new Changes<TileWallWireStateData>());
		Tiles.Add(new Changes<TileWallBrightnessInvisibilityData>());
	}

	/// <summary>Null when the world is too big to copy in the memory left: what follows then can't be undone</summary>
	public static WorldEntry? Before(GenPass? pass = null)
	{
		long tiles = (long)Main.maxTilesX * Main.maxTilesY;
		GCMemoryInfo memory = GC.GetGCMemoryInfo();
		if (Main.tile.GetData<TileTypeData>().LongLength < tiles || // Giant worlds can keep their tiles in files
		    memory.TotalAvailableMemoryBytes - GC.GetTotalMemory(false) < tiles * 32)
		{
			WorldObjects.Detach();
			return null;
		}

		return new WorldEntry(pass);
	}

	/// <summary>Keeps only what changed</summary>
	/// <param name="frame">Frames it first: a generation step does not</param>
	public void After(bool frame)
	{
		if (frame)
		{
			int height = Column;
			BitArray tiles = new(Main.tile.GetData<TileTypeData>().Length);
			foreach (IChanges changes in Tiles)
				changes.Mark(tiles);
			for (int i = 0; i < tiles.Length; i++)
			{
				if (!tiles[i] || !WorldGen.InWorld(i / height, i % height, 2))
					continue;
				WorldGen.TileFrame(i / height, i % height);
				Framing.WallFrame(i / height, i % height);
			}
		}

		foreach (IChanges changes in Tiles)
			changes.Keep();
	}

	public override void Swap()
	{
		foreach (IChanges changes in Tiles)
			changes.Swap();
		WorldObjects now = new();
		Objects.Restore();
		Objects = now;
		foreach (Projectile projectile in Main.projectile)
			projectile.active = false;
		Undone = !Undone;
		if (Pass != null)
			WorldEditor.CountApplied(Pass, Undone ? -1 : 1);
	}
}
