using System.Collections.Concurrent;

namespace BigWorld.UI;

/// <summary>
/// Shows the world while it generates, like the in-game fullscreen map: dragging moves it, the mouse wheel zooms, and the
/// name of what is under the mouse is shown.
/// </summary>
public class LiveWorldViewer : UIElement
{
	private const float MaxScale = 31.2f; // Like the in-game map

	/// <summary>Pixels per tile, 0 until the first frame</summary>
	private double Scale;

	private double CenterX, CenterY;
	private Vector2? DragFrom;

	public LiveWorldViewer()
	{
		OverflowHidden = true;
		Append(new Map(this));
	}

	private double FitScale => Math.Min(GetDimensions().Width / Main.maxTilesX, GetDimensions().Height / Main.maxTilesY);

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (!GenerationScreen.Generating || Main.worldSurface <= 0 || Main.rockLayer <= 0 || GetDimensions().Width <= 0 ||
		    GetDimensions().Height <= 0)
			return;

		if (Scale == 0)
		{
			Scale = FitScale;
			CenterX = Main.maxTilesX / 2.0;
			CenterY = Main.maxTilesY / 2.0;
			MapReader.Start();
		}

		Drag();
		CalculatedStyle area = GetDimensions();
		double halfWidth = area.Width / 2 / Scale, halfHeight = area.Height / 2 / Scale;
		MapReader.Look(CenterX - halfWidth, CenterY - halfHeight, CenterX + halfWidth, CenterY + halfHeight);
		MapReader.Upload();
	}

	private void Drag()
	{
		if (DragFrom is not { } from)
			return;
		if (!Main.mouseLeft)
		{
			DragFrom = null;
			return;
		}

		Vector2 mouse = UserInterface.ActiveInstance.MousePosition;
		CenterX = Math.Clamp(CenterX - (mouse.X - from.X) / Scale, 0, Main.maxTilesX);
		CenterY = Math.Clamp(CenterY - (mouse.Y - from.Y) / Scale, 0, Main.maxTilesY);
		DragFrom = mouse;
	}

	public override void LeftMouseDown(UIMouseEvent evt)
	{
		base.LeftMouseDown(evt);
		DragFrom = evt.MousePosition;
	}

	public override void ScrollWheel(UIScrollWheelEvent evt)
	{
		base.ScrollWheel(evt);
		if (Scale > 0)
			Scale = Math.Clamp(Scale * (1 + Math.Sign(evt.ScrollWheelValue) * 0.3), FitScale * 0.6, MaxScale);
	}

	/// <summary>Separate element so that its drawing is clipped by the viewer</summary>
	private class Map : UIElement
	{
		private readonly LiveWorldViewer Viewer;

		public Map(LiveWorldViewer viewer)
		{
			Viewer = viewer;
			Width = Height = StyleDimension.Fill;
			IgnoresMouseInteraction = true;
		}

		public override void Update(GameTime gameTime)
		{
			base.Update(gameTime);
			OverrideSamplerState = Viewer.Scale >= 1 ? SamplerState.PointClamp : SamplerState.LinearClamp;
		}

		protected override void DrawSelf(SpriteBatch spriteBatch)
		{
			CalculatedStyle area = GetDimensions();
			spriteBatch.Draw(TextureAssets.MagicPixel.Value, area.ToRectangle(), new Color(10, 12, 30));
			if (Viewer.Scale == 0)
				return;
			double originX = area.X + area.Width / 2 - Viewer.CenterX * Viewer.Scale;
			double originY = area.Y + area.Height / 2 - Viewer.CenterY * Viewer.Scale;
			MapReader.Draw(spriteBatch, originX, originY, Viewer.Scale, area.ToRectangle());

			if (!Viewer.IsMouseHovering || !GenerationScreen.Generating)
				return;
			Vector2 mouse = UserInterface.ActiveInstance.MousePosition;
			int x = (int)((mouse.X - originX) / Viewer.Scale), y = (int)((mouse.Y - originY) / Viewer.Scale);
			if (MapReader.Read(x, y) is not { } tile)
				return;
			try
			{
				string name = Lang._mapLegendCache.FromTile(tile, x, y);
				if (!string.IsNullOrEmpty(name))
					UICommon.TooltipMouseText(name);
			}
			catch (Exception)
			{
				// A mod's name function that does not expect an unfinished world
			}
		}
	}
}

/// <summary>
/// Reads the whole world, every tile of it, in the colors of the in-game map, the tiles in view more often. Background
/// threads only read tiles and fill squares of pixels, the main thread turns those into textures (one pixel per tile).
/// </summary>
public static class MapReader
{
	private const int Size = 256;
	private const int EdgeMargin = 10; // Map colors look at neighbor tiles
	private const int MaxWaiting = 32;

	/// <summary>Reading threads for each update speed. At the lowest, it also rests between squares</summary>
	private static readonly int[] Threads = { 1, 1, 2, 4, 8, 16 };

	/// <summary>Time given to the textures each frame, for each update speed</summary>
	private static readonly int[] UploadMilliseconds = { 5, 5, 5, 8, 12, 25 };

	public static int Speeds => Threads.Length;

	private static int Speed => Math.Clamp(WorldgenSettings.Instance.ViewerSpeed, 1, Speeds);

	private static readonly ConcurrentBag<Color[]> FreePixels = new();
	private static readonly ConcurrentQueue<(int square, Rectangle part, Color[] pixels, int generation)> Finished = new();

	// Only touched by the main thread. Disposed when the next generation starts: the generation thread can be the one
	// closing the screen
	private static Texture2D?[] Textures = Array.Empty<Texture2D?>();

	private static int Columns, Rows;
	private static volatile int Generation;
	private static int NextInView, NextInWorld;

	/// <summary>Tiles in view: left, top, right and bottom (both excluded)</summary>
	private static volatile int[] View = { 0, 0, 0, 0 };

	public static void Start()
	{
		Stop();
		Columns = (Main.maxTilesX + Size - 1) / Size;
		Rows = (Main.maxTilesY + Size - 1) / Size;
		Textures = new Texture2D?[Columns * Rows];
		View = new[] { 0, 0, 0, 0 };
		int generation = Generation;
		for (int i = 0; i < Math.Min(Threads[^1], Environment.ProcessorCount); i++)
		{
			int index = i;
			new Thread(() => Work(index, generation))
				{ IsBackground = true, Name = "Live viewer", Priority = ThreadPriority.BelowNormal }.Start();
		}
	}

	/// <summary>On the main thread</summary>
	public static void Stop()
	{
		Generation++;
		foreach (Texture2D? texture in Textures)
			texture?.Dispose();
		Textures = Array.Empty<Texture2D?>();
		Finished.Clear();
	}

	public static void Look(double left, double top, double right, double bottom)
	{
		int x = Math.Clamp((int)left, 0, Main.maxTilesX - 1), y = Math.Clamp((int)top, 0, Main.maxTilesY - 1);
		View = new[]
		{
			x, y, Math.Clamp((int)right + 1, x + 1, Main.maxTilesX), Math.Clamp((int)bottom + 1, y + 1, Main.maxTilesY)
		};
	}

	private static void Work(int index, int generation)
	{
		Stopwatch stopwatch = new();
		bool inView = false;
		while (generation == Generation && GenerationScreen.Generating)
		{
			int speed = Speed;
			int[] view = View;
			int firstColumn = view[0] / Size, firstRow = view[1] / Size;
			int columns = (view[2] + Size - 1) / Size - firstColumn;
			int count = columns * ((view[3] + Size - 1) / Size - firstRow);
			if (index >= Threads[speed - 1] || count == 0 || Finished.Count >= MaxWaiting)
			{
				Thread.Sleep(10);
				continue;
			}

			stopwatch.Restart();
			inView = !inView; // In turn with the rest of the world
			int column, row;
			if (inView)
			{
				int place = (int)((uint)Interlocked.Increment(ref NextInView) % (uint)count);
				column = firstColumn + place % columns;
				row = firstRow + place / columns;
			}
			else
			{
				int place = (int)((uint)Interlocked.Increment(ref NextInWorld) % (uint)(Columns * Rows));
				column = place % Columns;
				row = place / Columns;
			}

			int square = row * Columns + column;
			Texture2D?[] textures = Textures;
			if (square >= textures.Length)
				return;
			// Zoomed in, the few tiles in view are read without the rest of their squares
			Rectangle part = new(0, 0, Size, Size);
			if (inView && textures[square] != null)
				part = Rectangle.Intersect(part,
					new Rectangle(view[0] - column * Size, view[1] - row * Size, view[2] - view[0], view[3] - view[1]));
			if (!FreePixels.TryTake(out Color[]? pixels))
				pixels = new Color[Size * Size];
			for (int x = 0; x < part.Width; x++) // Tiles are stored by columns
			{
				if (generation != Generation || !GenerationScreen.Generating)
					return;
				for (int y = 0; y < part.Height; y++)
				{
					MapTile? tile = Read(column * Size + part.X + x, row * Size + part.Y + y, false);
					MapTile value = tile.GetValueOrDefault();
					pixels[y * part.Width + x] = tile == null ? Color.Transparent : MapHelper.GetMapTileXnaColor(ref value);
				}
			}

			Finished.Enqueue((square, part, pixels, generation));
			if (speed == 1)
				Thread.Sleep((int)(stopwatch.ElapsedMilliseconds * 3 + 1));
		}
	}

	public static void Upload()
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		while (stopwatch.Elapsed.TotalMilliseconds < UploadMilliseconds[Speed - 1] &&
		       Finished.TryDequeue(out (int square, Rectangle part, Color[] pixels, int generation) done))
		{
			if (done.generation == Generation && done.square < Textures.Length)
			{
				Texture2D texture = Textures[done.square] ??= new Texture2D(Main.graphics.GraphicsDevice, Size, Size);
				texture.SetData(0, done.part, done.pixels, 0, done.part.Width * done.part.Height);
			}

			FreePixels.Add(done.pixels);
		}
	}

	public static void Draw(SpriteBatch spriteBatch, double originX, double originY, double scale, Rectangle area)
	{
		for (int square = 0; square < Textures.Length; square++)
		{
			if (Textures[square] is not { IsDisposed: false } texture)
				continue;
			int column = square % Columns, row = square / Columns;
			// Rounded edges: squares next to each other share them, no gap
			int left = (int)Math.Round(originX + column * Size * scale);
			int top = (int)Math.Round(originY + row * Size * scale);
			int right = (int)Math.Round(originX + (column + 1) * Size * scale);
			int bottom = (int)Math.Round(originY + (row + 1) * Size * scale);
			Rectangle target = new(left, top, right - left, bottom - top);
			if (target.Intersects(area))
				spriteBatch.Draw(texture, target, Color.White);
		}
	}

	/// <param name="modCode">Mods choose between the colors of their tiles with code of their own, for the main thread</param>
	public static MapTile? Read(int x, int y, bool modCode = true)
	{
		if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY)
			return null;
		x = Math.Clamp(x, EdgeMargin, Main.maxTilesX - EdgeMargin - 1);
		y = Math.Clamp(y, EdgeMargin, Main.maxTilesY - EdgeMargin - 1);
		try
		{
			Tile tile = Main.tile[x, y];
			if (!modCode && tile.HasTile && tile.TileType >= TileID.Count && MapHelper.tileLookup[tile.TileType] is > 0 and var color)
				return MapTile.Create(color, byte.MaxValue, tile.TileColor);
			if (!modCode && !tile.HasTile && tile.LiquidAmount <= 32 && tile.WallType >= WallID.Count &&
			    MapHelper.wallLookup[tile.WallType] is > 0 and var wallColor)
				return MapTile.Create(wallColor, byte.MaxValue, tile.WallColor);
			return MapHelper.CreateMapTile(x, y, byte.MaxValue);
		}
		catch (Exception)
		{
			try
			{
				// A frame the map does not expect, or the generation thread was halfway through changing this tile
				Tile tile = Main.tile[x, y];
				return MapTile.Create(tile.HasTile ? MapHelper.tileLookup[tile.TileType] : MapHelper.wallLookup[tile.WallType],
					byte.MaxValue, 0);
			}
			catch (Exception)
			{
				return null; // Abort takes the tiles away. Uncaught on a background thread, it would close the game
			}
		}
	}

	public static void Unload()
	{
		Generation++;
		Main.QueueMainThreadAction(Stop);
	}
}
