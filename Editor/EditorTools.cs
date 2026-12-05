using Terraria.DataStructures;
using Terraria.ObjectData;

namespace BigWorld.Editor;

/// <summary>What the mouse does on the world: shapes, painting, objects, NPCs, the selection</summary>
public static class EditorTools
{
	public enum Layer { Blocks, Walls, Liquids, NPCs }

	public enum Shape { Square, Round, Diamond, Spray, Line, Rectangle, Ellipse, Fill, Select }

	/// <summary>More tiles at once would take too much memory to undo</summary>
	private const int Most = 2_000_000, MostSelected = 12_000_000;

	public static Layer Current;
	public static Shape Form;
	public static bool Erase, Filled = true;
	public static int Size = 3, Facing = 1;
	public static int TileType = TileID.Stone, TileStyle, WallType = WallID.Stone, LiquidType, NPCType = NPCID.BlueSlime;

	private static bool Drags => Form is Shape.Line or Shape.Rectangle or Shape.Ellipse;
	private static bool PlacesObject => Current == Layer.Blocks && !Erase && Main.tileFrameImportant[TileType] && Form != Shape.Select;

	// Started with the left button, null when it is up
	private static Point? From;
	private static Point Last;

	public static Rectangle? Selection;
	public static EditorClip? Clipboard, Floating;
	private static Point Grab; // Where the floating tiles are held

	public static void Reset()
	{
		From = null;
		Selection = null;
		Floating = null;
	}

	/// <summary>Each frame the mouse is on the world</summary>
	public static void Mouse(Point mouse, Vector2 world, bool press, bool held)
	{
		if (press)
		{
			From = Last = mouse;
			Press(mouse, world);
		}
		else if (From is { } from)
		{
			if (held)
				Hold(mouse);
			else
				Release(from, mouse);
		}

		if (!held)
			EndStroke();
	}

	public static void EndStroke()
	{
		From = null;
		History.EndStroke();
	}

	private static void Press(Point mouse, Vector2 world)
	{
		if (Floating != null)
		{
			Stamp(mouse);
			From = null;
			return;
		}

		if (Form == Shape.Select)
		{
			if (Selection is not { } selected || !selected.Contains(mouse))
			{
				Selection = null;
				return;
			}

			// Moves it
			if (!Fits(selected))
				return;
			Grab = new Point(mouse.X - selected.X, mouse.Y - selected.Y);
			Floating = EditorClip.Take(selected, true);
			Clear(selected);
			Selection = null;
			return;
		}

		if (Current == Layer.NPCs)
		{
			PlaceNPC(world);
			From = null;
		}
		else if (!Erase && WorldGen.InWorld(mouse.X, mouse.Y) && OpenContainer(mouse))
		{
			From = null;
		}
		else if (PlacesObject)
		{
			PlaceObject(mouse);
			From = null;
		}
		else if (Form == Shape.Fill)
		{
			Paint(Flood(mouse));
			From = null;
		}
		else if (!Drags)
		{
			Paint(Brush(mouse));
		}
	}

	private static void Hold(Point mouse)
	{
		if (Form != Shape.Select && !Drags && (mouse != Last || Form == Shape.Spray))
			Paint(Between(Last, mouse, Size / 12).SelectMany(Brush).ToHashSet(PointHash.Use));
		Last = mouse;
	}

	private static void Release(Point from, Point mouse)
	{
		if (Floating != null)
			Stamp(mouse);
		else if (Form == Shape.Select)
			Selection = from == mouse ? null : Rectangle.Intersect(Area(from, mouse), new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
		else if (Drags)
			Paint(Dragged(from, mouse));
	}

	#region Shapes

	private static Rectangle Area(Point a, Point b) =>
		new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);

	private static IEnumerable<Point> Brush(Point at)
	{
		int low = -(Size - 1) / 2, high = Size / 2;
		double center = (low + high) / 2.0, radius = Size / 2.0;
		for (int x = low; x <= high; x++)
		for (int y = low; y <= high; y++)
		{
			double dx = Math.Abs(x - center), dy = Math.Abs(y - center);
			if (Form switch
			    {
				    Shape.Round => dx * dx + dy * dy <= radius * radius,
				    Shape.Diamond => dx + dy <= radius,
				    Shape.Spray => dx * dx + dy * dy <= radius * radius && Main.rand.NextBool(12),
				    _ => true
			    })
				yield return new Point(at.X + x, at.Y + y);
		}
	}

	/// <param name="gap">Tiles from one to the next: large brushes do not need them all</param>
	private static IEnumerable<Point> Between(Point a, Point b, int gap)
	{
		int steps = Math.Max(1, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)) / Math.Max(1, gap));
		for (int i = 0; i <= steps; i++)
			yield return new Point(a.X + (int)Math.Round((b.X - a.X) * (double)i / steps), a.Y + (int)Math.Round((b.Y - a.Y) * (double)i / steps));
	}

	private static IEnumerable<Point> Dragged(Point from, Point to)
	{
		if (Form == Shape.Line)
			return Between(from, to, Size / 12).SelectMany(Brush).Distinct(PointHash.Use);
		Rectangle area = Area(from, to);
		if ((long)area.Width * area.Height > Most)
		{
			Main.NewText(EditorUI.Text("TooBig"), Color.OrangeRed);
			return Array.Empty<Point>();
		}

		bool Inside(int x, int y, int margin)
		{
			if (x < area.Left + margin || x >= area.Right - margin || y < area.Top + margin || y >= area.Bottom - margin)
				return false;
			if (Form == Shape.Rectangle)
				return true;
			double rx = area.Width / 2.0 - margin, ry = area.Height / 2.0 - margin;
			double dx = (x + 0.5 - area.X - area.Width / 2.0) / rx, dy = (y + 0.5 - area.Y - area.Height / 2.0) / ry;
			return dx * dx + dy * dy <= 1;
		}

		return Cells(area).Where(cell => Inside(cell.X, cell.Y, 0) && (Filled || !Inside(cell.X, cell.Y, Size)));
	}

	private static IEnumerable<Point> Cells(Rectangle area)
	{
		for (int x = area.Left; x < area.Right; x++)
		for (int y = area.Top; y < area.Bottom; y++)
			yield return new Point(x, y);
	}

	/// <summary>The connected tiles like the one clicked</summary>
	private static IEnumerable<Point> Flood(Point start)
	{
		if (!WorldGen.InWorld(start.X, start.Y, 1))
			return Array.Empty<Point>();

		(int, int, int) Kind(Point at)
		{
			Tile tile = Main.tile[at.X, at.Y];
			int block = tile.HasTile ? tile.TileType : -1;
			return Current switch
			{
				Layer.Walls => (tile.WallType, 0, 0),
				Layer.Liquids => (tile.HasTile && Main.tileSolid[tile.TileType] ? 1 : 0, tile.LiquidAmount > 0 ? tile.LiquidType + 1 : 0, 0),
				_ => (block, block < 0 ? tile.WallType : 0, 0)
			};
		}

		var wanted = Kind(start);
		HashSet<Point> found = new(PointHash.Use) { start };
		Queue<Point> next = new(found);
		while (next.TryDequeue(out Point at))
			foreach (Point near in new[] { new Point(at.X - 1, at.Y), new Point(at.X + 1, at.Y), new Point(at.X, at.Y - 1), new Point(at.X, at.Y + 1) })
			{
				if (!WorldGen.InWorld(near.X, near.Y, 1) || found.Contains(near) || Kind(near) != wanted)
					continue;
				found.Add(near);
				next.Enqueue(near);
				if (found.Count <= Most / 4)
					continue;
				Main.NewText(EditorUI.Text("TooBig"), Color.OrangeRed);
				return Array.Empty<Point>();
			}

		return found;
	}

	#endregion

	#region Painting

	private static void Paint(IEnumerable<Point> cells)
	{
		List<Point> changed = new();
		foreach (Point at in cells)
		{
			if (!WorldGen.InWorld(at.X, at.Y, 1))
				continue;
			Tile tile = Main.tile[at.X, at.Y];
			bool thing = tile.HasTile && Main.tileFrameImportant[tile.TileType];
			if (!Erase && Current == Layer.Blocks && thing ||
			    !Erase && Current == Layer.Liquids && tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
				continue;
			History.Record(at.X, at.Y);
			changed.Add(at);
			switch (Current)
			{
				case Layer.Blocks when Erase && thing:
					RemoveObject(at.X, at.Y);
					break;
				case Layer.Blocks when Erase:
					tile.HasTile = false;
					break;
				case Layer.Blocks:
					tile.HasTile = true;
					tile.TileType = (ushort)TileType;
					tile.Slope = SlopeType.Solid;
					tile.IsHalfBlock = false;
					tile.TileFrameX = tile.TileFrameY = 0;
					break;
				case Layer.Walls:
					tile.WallType = Erase ? (ushort)0 : (ushort)WallType;
					break;
				case Layer.Liquids:
					tile.LiquidAmount = Erase ? (byte)0 : byte.MaxValue;
					if (!Erase)
						tile.LiquidType = LiquidType;
					break;
			}
		}

		Frame(changed);
	}

	/// <summary>Tiles and their neighbors take the shape that fits. Nothing breaks or drops</summary>
	public static void Frame(ICollection<Point> cells)
	{
		if (cells.Count == 0)
			return;
		if (cells.Count > 50_000)
		{
			int left = cells.Min(p => p.X), top = cells.Min(p => p.Y);
			foreach (Point at in Cells(new Rectangle(left - 1, top - 1, cells.Max(p => p.X) - left + 3, cells.Max(p => p.Y) - top + 3)))
				FrameOne(at);
			return;
		}

		HashSet<Point> around = new(PointHash.Use);
		foreach (Point cell in cells)
			for (int x = -1; x <= 1; x++)
			for (int y = -1; y <= 1; y++)
				around.Add(new Point(cell.X + x, cell.Y + y));
		foreach (Point at in around)
			FrameOne(at);
	}

	private static void FrameOne(Point at)
	{
		if (!WorldGen.InWorld(at.X, at.Y, 2))
			return;
		if (!Main.tile[at.X, at.Y].HasTile || !Main.tileFrameImportant[Main.tile[at.X, at.Y].TileType])
			WorldGen.TileFrame(at.X, at.Y, false, true);
		Framing.WallFrame(at.X, at.Y);
	}

	/// <summary>The tiles of the object at a tile (that tile alone when it has no known size)</summary>
	public static Rectangle ObjectArea(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		if (!tile.HasTile || !Main.tileFrameImportant[tile.TileType] || TileObjectData.GetTileData(tile) is not { } data)
			return new Rectangle(x, y, 1, 1);
		Point16 corner = TileObjectData.TopLeft(x, y);
		if (corner == Point16.NegativeOne)
			return new Rectangle(x, y, 1, 1);
		return new Rectangle(WideWorldPoints.Fix(corner.X), WideWorldPoints.Fix(corner.Y), data.Width, data.Height);
	}

	/// <summary>Whole, with what is in it</summary>
	private static void RemoveObject(int x, int y)
	{
		Rectangle area = ObjectArea(x, y);
		int type = Main.tile[x, y].TileType;
		RemoveContents(area);
		foreach (Point at in Cells(area))
		{
			if (!WorldGen.InWorld(at.X, at.Y) || Main.tile[at.X, at.Y].TileType != type)
				continue;
			History.Record(at.X, at.Y);
			Tile tile = Main.tile[at.X, at.Y];
			tile.HasTile = false;
		}
	}

	/// <summary>The chests, signs and tile entities of an area</summary>
	public static void RemoveContents(Rectangle area)
	{
		for (int i = 0; i < Main.chest.Length; i++)
			if (Main.chest[i] is { } chest && area.Contains(chest.x, chest.y))
			{
				History.RecordObjects();
				Main.chest[i] = null;
			}

		for (int i = 0; i < Main.sign.Length; i++)
			if (Main.sign[i] is { } sign && area.Contains(sign.x, sign.y))
			{
				History.RecordObjects();
				Main.sign[i] = null;
			}

		foreach (TileEntity entity in TileEntity.ByID.Values.Where(entity => area.Contains(WideWorldPoints.Fix(entity.Position.X), WideWorldPoints.Fix(entity.Position.Y))).ToList())
		{
			History.RecordObjects();
			TileEntity.ByID.Remove(entity.ID);
			TileEntity.ByPosition.Remove(entity.Position);
		}
	}

	private static void PlaceObject(Point at)
	{
		if (!WorldGen.InWorld(at.X, at.Y, 10))
			return;
		History.RecordObjects(); // A chest or a tile entity can come with it
		foreach (Point near in Cells(new Rectangle(at.X - 10, at.Y - 10, 21, 21)))
			History.Record(near.X, near.Y);
		// Online too, its chest or tile entity is made here: what changed is sent
		int mode = Main.netMode;
		Main.netMode = NetmodeID.SinglePlayer;
		try
		{
			if (TileObjectData.GetTileData(TileType, TileStyle) != null)
			{
				if (TileObject.CanPlace(at.X, at.Y, TileType, TileStyle, Facing, out TileObject placed) && TileObject.Place(placed))
					TileObjectData.CallPostPlacementPlayerHook(at.X, at.Y, TileType, TileStyle, Facing, placed.alternate, placed);
				else
					Main.NewText(EditorUI.Text("NoRoom"), Color.OrangeRed);
			}
			else
			{
				WorldGen.PlaceTile(at.X, at.Y, TileType, true, true, -1, TileStyle);
			}
		}
		finally
		{
			Main.netMode = mode;
		}

		History.EndStroke();
	}

	private static void PlaceNPC(Vector2 world)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			EditorNet.PlaceNPC(world, Erase, NPCType, Facing); // The server's, not undone
			return;
		}

		History.RecordObjects();
		if (Erase)
		{
			foreach (NPC npc in Main.npc)
				if (npc.active && npc.Hitbox.Contains(world.ToPoint()))
					npc.active = false;
		}
		else
		{
			int index = NPC.NewNPC(new EntitySource_WorldGen(), (int)world.X, (int)world.Y, NPCType);
			if (index < Main.maxNPCs)
				Main.npc[index].direction = Main.npc[index].spriteDirection = Facing;
		}

		History.EndStroke();
	}

	private static bool OpenContainer(Point at)
	{
		Tile tile = Main.tile[at.X, at.Y];
		if (!tile.HasTile || !Main.tileContainer[tile.TileType])
			return false;
		Rectangle area = ObjectArea(at.X, at.Y);
		int chest = Chest.FindChest(area.X, area.Y);
		if (chest < 0)
			return false;
		WorldEditor.UI?.OpenChest(chest);
		return true;
	}

	/// <summary>Takes the block under the mouse, else the liquid, else the wall</summary>
	public static void Pick(Point at)
	{
		if (!WorldGen.InWorld(at.X, at.Y))
			return;
		Tile tile = Main.tile[at.X, at.Y];
		Erase = false;
		if (tile.HasTile)
		{
			TileType = tile.TileType;
			TileStyle = Main.tileFrameImportant[tile.TileType] ? Math.Max(0, TileObjectData.GetTileStyle(tile)) : 0;
			Current = Layer.Blocks;
		}
		else if (tile.LiquidAmount > 0)
		{
			LiquidType = tile.LiquidType;
			Current = Layer.Liquids;
		}
		else if (tile.WallType > 0)
		{
			WallType = tile.WallType;
			Current = Layer.Walls;
		}
	}

	#endregion

	#region Selection

	private static void Stamp(Point mouse)
	{
		Point at = new(mouse.X - Grab.X, mouse.Y - Grab.Y);
		Floating!.Put(at);
		Selection = new Rectangle(at.X, at.Y, Floating.Width, Floating.Height);
		Form = Shape.Select;
		Floating = null;
		History.EndStroke();
	}

	private static void Clear(Rectangle area)
	{
		// Objects that are partly outside
		foreach (Point at in Border(area))
			if (WorldGen.InWorld(at.X, at.Y) && Main.tile[at.X, at.Y] is { HasTile: true } tile && Main.tileFrameImportant[tile.TileType] && !area.Contains(ObjectArea(at.X, at.Y)))
				RemoveObject(at.X, at.Y);
		RemoveContents(area);
		History.Record(area);
		TileArea.Columns(area.Width, area.Height, x =>
		{
			for (int y = area.Top; y < area.Bottom; y++)
				if (WorldGen.InWorld(area.X + x, y))
					Main.tile[area.X + x, y].ClearEverything();
		});
		Frame(Border(area).ToList());
	}

	public static IEnumerable<Point> Border(Rectangle area)
	{
		for (int x = area.Left; x < area.Right; x++)
			for (int y = area.Top; y < area.Bottom; y += x == area.Left || x == area.Right - 1 ? 1 : Math.Max(1, area.Height - 1))
				yield return new Point(x, y);
	}

	private static bool Fits(Rectangle area)
	{
		if ((long)area.Width * area.Height <= MostSelected)
			return true;
		Main.NewText(EditorUI.Text("TooBig"), Color.OrangeRed);
		return false;
	}

	public static void SelectAll()
	{
		Form = Shape.Select;
		Selection = new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY);
	}

	/// <summary>Also drops what is being pasted</summary>
	public static void Deselect()
	{
		Selection = null;
		Floating = null;
		History.EndStroke();
	}

	public static void Copy()
	{
		if (Selection is { } area && Fits(area))
			Clipboard = EditorClip.Take(area, true);
	}

	public static void Cut()
	{
		Copy();
		Delete();
	}

	public static void Delete()
	{
		if (Selection is not { } area || !Fits(area))
			return;
		Clear(area);
		History.EndStroke();
	}

	/// <summary>It follows the mouse until a click</summary>
	public static void Paste()
	{
		if (Clipboard == null)
			return;
		Floating = Clipboard;
		Grab = new Point(Floating.Width / 2, Floating.Height / 2);
	}

	/// <summary>With the current block, wall or liquid</summary>
	public static void FillSelection()
	{
		if (Selection is not { } area || PlacesObject)
			return;
		if ((long)area.Width * area.Height > Most)
		{
			Main.NewText(EditorUI.Text("TooBig"), Color.OrangeRed);
			return;
		}

		Paint(Cells(area));
		History.EndStroke();
	}

	public static void Flip(bool vertical)
	{
		if (Floating != null)
		{
			Floating = Floating.Flip(vertical);
			return;
		}

		if (Selection is not { } area || !Fits(area))
			return;
		EditorClip clip = EditorClip.Take(area, false).Flip(vertical);
		clip.Put(area.Location);
		History.EndStroke();
	}

	public static void Nudge(int x, int y)
	{
		if (Selection is not { } area || !Fits(area))
			return;
		EditorClip clip = EditorClip.Take(area, false);
		Clear(area);
		area.Offset(x, y);
		clip.Put(area.Location);
		Selection = area;
		History.EndStroke();
	}

	#endregion

	/// <summary>The selection, and what a click would change</summary>
	public static void Draw(SpriteBatch spriteBatch, Point mouse, Vector2 world, bool mouseOnWorld)
	{
		if (Selection is { } selected)
			Outline(spriteBatch, selected, Color.Gold);
		if (Form == Shape.Select && Floating == null && From is { } corner)
			Outline(spriteBatch, Area(corner, mouse), Color.Gold);
		if (!mouseOnWorld)
			return;
		if (Floating != null)
		{
			Rectangle area = new(mouse.X - Grab.X, mouse.Y - Grab.Y, Floating.Width, Floating.Height);
			Floating.Draw(spriteBatch, area);
			Outline(spriteBatch, area, Color.Gold);
			return;
		}

		if (Form == Shape.Select)
			return;
		Rectangle brush = new(mouse.X - (Size - 1) / 2, mouse.Y - (Size - 1) / 2, Size, Size);
		spriteBatch.End();
		Matrix view = WorldEditor.View(out Vector2 position);
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null, view);
		Rectangle? outline = null;
		if (Current == Layer.NPCs)
		{
			if (!Erase)
				EditorSprites.NPC(spriteBatch, NPCType, null, world - position, Facing, Color.White * 0.6f);
		}
		else if (PlacesObject && TileObjectData.GetTileData(TileType, TileStyle) is { } data)
		{
			Main.instance.LoadTiles(TileType);
			bool free = WorldGen.InWorld(mouse.X, mouse.Y, 10) && TileObject.CanPlace(mouse.X, mouse.Y, TileType, TileStyle, Facing, out _, true);
			if (TileObject.objectPreview.Active)
			{
				// Its place has 16 bits: past column or row 32767 it is moved to where it wraps to
				Point16 place = TileObject.objectPreview.Coordinates;
				Vector2 wrapped = new(place.X - mouse.X - (short)(place.X - mouse.X), place.Y - mouse.Y - (short)(place.Y - mouse.Y));
				TileObject.DrawPreview(spriteBatch, TileObject.objectPreview, position + wrapped * 16);
			}

			TileObject.objectPreview.Reset();
			Rectangle area = new(mouse.X - data.Origin.X, mouse.Y - data.Origin.Y, data.Width, data.Height);
			Shade(spriteBatch, area, position, (free ? Color.LightGreen : Color.Red) * 0.2f);
		}
		else if (PlacesObject || Form == Shape.Fill)
		{
			Ghosts(spriteBatch, new[] { mouse }, position);
		}
		else if (Drags && From is { } from)
		{
			Rectangle area = Area(from, mouse);
			if ((long)area.Width * area.Height <= 20_000 || Form == Shape.Line && Size < 10)
				Ghosts(spriteBatch, Dragged(from, mouse), position);
			else
				outline = area;
		}
		else if (Size > 80 || Form == Shape.Spray)
		{
			outline = brush;
		}
		else
		{
			Ghosts(spriteBatch, Brush(mouse), position);
		}

		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
		if (outline is { } line)
			Outline(spriteBatch, line, Erase ? Color.Red : Color.White);
	}

	private static void Shade(SpriteBatch spriteBatch, Rectangle tiles, Vector2 position, Color color)
	{
		spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Vector2(tiles.X, tiles.Y) * 16 - position, new Rectangle(0, 0, 1, 1), color, 0, Vector2.Zero,
			new Vector2(tiles.Width, tiles.Height) * 16, SpriteEffects.None, 0);
	}

	/// <summary>What would be there, half visible</summary>
	private static void Ghosts(SpriteBatch spriteBatch, IEnumerable<Point> cells, Vector2 position)
	{
		TileCopy block = default;
		block.Type = new TileTypeData { Type = (ushort)TileType };
		block.State = new TileWallWireStateData { HasTile = true, TileFrameX = (short)(PlacesObject ? 0 : 18), TileFrameY = (short)(PlacesObject ? 0 : 18) };
		foreach (Point cell in cells)
		{
			Vector2 at = cell.ToVector2() * 16 - position;
			if (Erase)
				Shade(spriteBatch, new Rectangle(cell.X, cell.Y, 1, 1), position, Color.Red * 0.3f);
			else if (Current == Layer.Blocks)
				EditorSprites.Block(spriteBatch, block, at, Color.White * 0.65f);
			else if (Current == Layer.Walls)
				EditorSprites.Wall(spriteBatch, WallType, 36, 36, at, Color.White * 0.65f);
			else
				EditorSprites.Liquid(spriteBatch, LiquidType, 255, at, 0.5f);
		}
	}

	private static void Outline(SpriteBatch spriteBatch, Rectangle area, Color color)
	{
		Rectangle screen = WorldEditor.ToScreen(area);
		Texture2D pixel = TextureAssets.MagicPixel.Value;
		spriteBatch.Draw(pixel, new Rectangle(screen.X, screen.Y, screen.Width, 2), color);
		spriteBatch.Draw(pixel, new Rectangle(screen.X, screen.Bottom - 2, screen.Width, 2), color);
		spriteBatch.Draw(pixel, new Rectangle(screen.X, screen.Y, 2, screen.Height), color);
		spriteBatch.Draw(pixel, new Rectangle(screen.Right - 2, screen.Y, 2, screen.Height), color);
	}
}

/// <summary>A copied part of the world, with its chests, signs and tile entities</summary>
public class EditorClip
{
	private readonly TileArea Tiles;
	private readonly List<(Point at, Chest chest)> Chests = new();
	private readonly List<(Point at, string text)> Signs = new();
	private readonly List<(Point at, byte[] data)> Entities = new();

	/// <summary>Made from the world, with leaves and everything mods draw: some tiles wider on each side</summary>
	private Texture2D? Picture;

	/// <summary>Pictures made, until no kept clip shows them</summary>
	private static readonly List<Texture2D> Made = new();
	private SpriteEffects Flipped;

	public int Width => Tiles.Area.Width;
	public int Height => Tiles.Area.Height;

	private EditorClip(TileArea tiles) => Tiles = tiles;

	/// <param name="picture">To show it while it moves</param>
	public static EditorClip Take(Rectangle area, bool picture)
	{
		area = Rectangle.Intersect(area, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
		EditorClip clip = new(new TileArea(area));
		foreach (Chest? chest in Main.chest)
			if (chest != null && area.Contains(chest.x, chest.y))
				clip.Chests.Add((new Point(chest.x - area.X, chest.y - area.Y), chest));
		foreach (Sign? sign in Main.sign)
			if (sign != null && area.Contains(sign.x, sign.y))
				clip.Signs.Add((new Point(sign.x - area.X, sign.y - area.Y), sign.text));
		foreach (TileEntity entity in TileEntity.ByID.Values)
		{
			Point at = new(WideWorldPoints.Fix(entity.Position.X) - area.X, WideWorldPoints.Fix(entity.Position.Y) - area.Y);
			if (at.X < 0 || at.Y < 0 || at.X >= area.Width || at.Y >= area.Height)
				continue;
			using MemoryStream stream = new();
			using BinaryWriter writer = new(stream);
			TileEntity.Write(writer, entity);
			clip.Entities.Add((at, stream.ToArray()));
		}

		if (picture)
			clip.Paint();
		return clip;
	}

	public void Put(Point at)
	{
		Rectangle area = new(at.X, at.Y, Width, Height);
		EditorTools.RemoveContents(area);
		History.Record(area);
		Tiles.To(at);
		if (Chests.Count + Signs.Count + Entities.Count > 0)
			History.RecordObjects();
		foreach ((Point place, Chest chest) in Chests)
		{
			int index = Array.IndexOf(Main.chest, null);
			if (index < 0)
				break;
			Main.chest[index] = WorldObjects.MoveChest(chest, at.X + place.X, at.Y + place.Y);
		}

		foreach ((Point place, string text) in Signs)
		{
			int index = Array.IndexOf(Main.sign, null);
			if (index < 0)
				break;
			Main.sign[index] = new Sign { x = at.X + place.X, y = at.Y + place.Y, text = text };
		}

		foreach ((Point place, byte[] data) in Entities)
			try
			{
				TileEntity entity = TileEntity.Read(new BinaryReader(new MemoryStream(data)));
				entity.ID = TileEntity.AssignNewID();
				entity.Position = new Point16(at.X + place.X, at.Y + place.Y);
				TileEntity.ByID[entity.ID] = entity;
				TileEntity.ByPosition[entity.Position] = entity;
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Warn("Editor: a tile entity was not pasted", exception);
			}

		EditorTools.Frame(EditorTools.Border(area).ToList());
	}

	/// <summary>The tiles of the object a tile is a part of, from that tile</summary>
	private static Rectangle Whole(in TileCopy tile)
	{
		if (!tile.State.HasTile || !Main.tileFrameImportant[tile.Type.Type])
			return new Rectangle(0, 0, 1, 1);
		// The game only finds it from a tile of the world: the corner is never seen
		TileCopy corner = TileCopy.Of(0, 0);
		tile.To(0, 0);
		TileObjectData? data = TileObjectData.GetTileData(Main.tile[0, 0]);
		corner.To(0, 0);
		if (data == null)
			return new Rectangle(0, 0, 1, 1);
		int column = tile.State.TileFrameX % data.CoordinateFullWidth / (data.CoordinateWidth + data.CoordinatePadding), row = 0;
		for (int left = tile.State.TileFrameY % data.CoordinateFullHeight; row < data.Height - 1 && left >= data.CoordinateHeights[row] + data.CoordinatePadding; row++)
			left -= data.CoordinateHeights[row] + data.CoordinatePadding;
		return new Rectangle(-column, -row, data.Width, data.Height);
	}

	public EditorClip Flip(bool vertical)
	{
		EditorClip flipped = new(new TileArea(Tiles.Area, new TileCopy[Tiles.Tiles.Length]))
		{
			Picture = Picture, Margin = Margin, Flipped = Flipped ^ (vertical ? SpriteEffects.FlipVertically : SpriteEffects.FlipHorizontally)
		};

		// An object keeps its own tiles in order: its place is mirrored, not its picture
		Point Mirror(int x, int y)
		{
			Rectangle whole = Whole(Tiles[x, y]);
			return vertical ? new Point(x, Height - (y + whole.Y) - whole.Height - whole.Y) : new Point(Width - (x + whole.X) - whole.Width - whole.X, y);
		}

		for (int x = 0; x < Width; x++)
		for (int y = 0; y < Height; y++)
		{
			TileCopy tile = Tiles[x, y];
			Point to = Mirror(x, y);
			if (to.X < 0 || to.Y < 0 || to.X >= Width || to.Y >= Height)
				continue;
			TileWallWireStateData state = tile.State;
			state.Slope = (state.Slope, vertical) switch
			{
				(SlopeType.SlopeDownLeft, false) => SlopeType.SlopeDownRight,
				(SlopeType.SlopeDownRight, false) => SlopeType.SlopeDownLeft,
				(SlopeType.SlopeUpLeft, false) => SlopeType.SlopeUpRight,
				(SlopeType.SlopeUpRight, false) => SlopeType.SlopeUpLeft,
				(SlopeType.SlopeDownLeft, true) => SlopeType.SlopeUpLeft,
				(SlopeType.SlopeDownRight, true) => SlopeType.SlopeUpRight,
				(SlopeType.SlopeUpLeft, true) => SlopeType.SlopeDownLeft,
				(SlopeType.SlopeUpRight, true) => SlopeType.SlopeDownRight,
				_ => state.Slope
			};
			flipped.Tiles[to.X, to.Y] = tile with { State = state };
		}

		flipped.Chests.AddRange(Chests.Select(chest => (Mirror(chest.at.X, chest.at.Y), chest.chest)));
		flipped.Signs.AddRange(Signs.Select(sign => (Mirror(sign.at.X, sign.at.Y), sign.text)));
		flipped.Entities.AddRange(Entities.Select(entity => (Mirror(entity.at.X, entity.at.Y), entity.data)));
		return flipped;
	}

	#region Picture

	/// <summary>Tiles around it on its picture: the leaves of trees reach out</summary>
	private int Margin;

	public void Draw(SpriteBatch spriteBatch, Rectangle area)
	{
		if (Picture == null)
			return;
		area.Inflate(Margin, Margin);
		spriteBatch.Draw(Picture, WorldEditor.ToScreen(area), null, Color.White * 0.8f, 0, Vector2.Zero, Flipped, 0);
	}

	/// <summary>When the game is not drawing</summary>
	private void Paint()
	{
		// The pictures of clips no longer kept are freed now: left to the collector, they filled the video memory
		Made.RemoveAll(picture =>
		{
			if (picture == EditorTools.Clipboard?.Picture || picture == EditorTools.Floating?.Picture)
				return false;
			picture.Dispose();
			return true;
		});

		GraphicsDevice device = Main.instance.GraphicsDevice;
		Rectangle area = Tiles.Area;
		// A thin strip would need a texture larger than the graphics card allows
		if ((long)area.Width * area.Height <= 40_000 && Math.Max(area.Width, area.Height) <= 1000)
		{
			// What is around it is hidden for a moment
			Rectangle near = area;
			near.Inflate(24, 24);
			TileArea around = new(Rectangle.Intersect(near, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY)));
			for (int x = around.Area.Left; x < around.Area.Right; x++)
			for (int y = around.Area.Top; y < around.Area.Bottom; y++)
				if (!area.Contains(x, y))
				{
					Tile tile = Main.tile[x, y];
					tile.HasTile = false;
					tile.WallType = 0;
					tile.LiquidAmount = 0;
				}

			Margin = 6;
			area.Inflate(Margin, Margin);
			int pixels = Math.Clamp(2048 / Math.Max(area.Width, area.Height), 2, 16);
			RenderTarget2D target = new(device, area.Width * pixels, area.Height * pixels, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
			device.SetRenderTarget(target);
			device.Clear(Color.Transparent);
			for (int x = area.Left; x < area.Right; x += EditorSprites.Part)
			for (int y = area.Top; y < area.Bottom; y += EditorSprites.Part)
			{
				Rectangle part = Rectangle.Intersect(area, new Rectangle(x, y, EditorSprites.Part, EditorSprites.Part));
				EditorSprites.Draw(Main.spriteBatch, target, new Rectangle((x - area.X) * pixels, (y - area.Y) * pixels, part.Width * pixels, part.Height * pixels), part, false);
			}

			around.To(around.Area.Location);
			EditorMap.Touch(around.Area); // Its colors can have been read meanwhile
			device.SetRenderTarget(null);
			Made.Add(Picture = target);
			return;
		}

		// Too large to draw at once: its colors from far
		int step = (Math.Max(Width, Height) + 2047) / 2048, width = (Width + step - 1) / step, height = (Height + step - 1) / step;
		Color[] colors = new Color[width * height];
		TileArea.Columns(width, height, x =>
		{
			for (int y = 0; y < height; y++)
				if (Tiles[x * step, y * step] is var tile && (tile.State.HasTile || tile.Wall.Type > 0 || tile.Liquid.Amount > 32))
					colors[y * width + x] = EditorBackdrop.Seen(area.X + x * step, area.Y + y * step);
		});
		Made.Add(Picture = new Texture2D(device, width, height));
		Picture.SetData(colors);
	}

	#endregion
}
