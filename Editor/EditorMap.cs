using System.Collections.Concurrent;

namespace BigWorld.Editor;

/// <summary>
/// The world seen from farther than the game can draw it. From near, squares of it are drawn by the game's own code, at 16, 8,
/// 4, 2 and 1 pixels a tile. From farther they have the average colors of 1, 2, 4... tiles for a pixel, read by background
/// threads. All are kept until their tiles change (or the memory for them is full), and shown until nearer ones are made.
/// </summary>
public static class EditorMap
{
	private const int Size = 256, DrawnSize = 512;

	/// <summary>Of video memory</summary>
	private const long KeptBytes = 512L << 20;

	/// <summary>The drawn levels</summary>
	private const int Far = 0, Near = -4;

	/// <summary>A pixel is 2^level tiles: -4 is 16 pixels a tile</summary>
	private record struct Square(bool Drawn, int Level, int X, int Y)
	{
		public int Tiles => Drawn ? DrawnSize >> -Level : Size << Level;
		public Rectangle Area => new(X * Tiles, Y * Tiles, Tiles, Tiles);
		public long Bytes => Drawn ? DrawnSize * DrawnSize * 4 : Size * Size * 4;
	}

	private class Picture
	{
		public Texture2D Texture = null!;
		public long Used, Made;
		public bool Changed;

		/// <summary>Large squares are drawn in several times</summary>
		public int Part;
	}

	// Only on the main thread
	private static readonly Dictionary<Square, Picture> Pictures = new();

	private static readonly ConcurrentQueue<(Square square, uint[] pixels, long started, int session)> Read = new();
	private static readonly ConcurrentDictionary<Square, bool> Reading = new();
	private static readonly ConcurrentBag<uint[]> Free = new();
	private static volatile Square[] Wanted = Array.Empty<Square>();
	private static volatile int Session;

	public static void Start()
	{
		Stop();
		EditorBackdrop.Start();
		int session = Session;
		for (int i = 0; i < Math.Clamp(Environment.ProcessorCount / 4, 1, 4); i++)
			new Thread(() => Work(session)) { IsBackground = true, Name = "Editor map", Priority = ThreadPriority.BelowNormal }.Start();
	}

	/// <summary>On the main thread</summary>
	public static void Stop()
	{
		Session++;
		Wanted = Array.Empty<Square>();
		foreach (Picture picture in Pictures.Values)
			picture.Texture.Dispose();
		Pictures.Clear();
		Reading.Clear();
		EditorSprites.Unload();
		Section = null;
	}

	/// <summary>The level with the whole world in a few squares</summary>
	private static int Whole
	{
		get
		{
			int whole = 0;
			while (Size << whole < Math.Max(Main.maxTilesX / 4, Main.maxTilesY / 2))
				whole++;
			return whole;
		}
	}

	#region Changes

	private const int Block = 32;

	/// <summary>Blocks of tiles that changed, also from the thread of a generation step</summary>
	private static readonly HashSet<Point> Touched = new(PointHash.Use);

	private static readonly List<Rectangle> TouchedAreas = new();
	private static long LastTouch;

	/// <summary>A tile changed: what shows it is made again</summary>
	public static void Touch(int x, int y)
	{
		lock (Touched)
			Touched.Add(new Point(x / Block, y / Block));
	}

	public static void Touch(Rectangle area)
	{
		lock (Touched)
			TouchedAreas.Add(area);
	}

	public static void TouchAll() => Touch(new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));

	private static void Change()
	{
		lock (Touched)
		{
			if (Touched.Count + TouchedAreas.Count == 0)
				return;
			LastTouch = Environment.TickCount64;
			TouchedAreas.AddRange(Touched.Select(block => new Rectangle(block.X * Block, block.Y * Block, Block, Block)));
			int whole = Whole;
			foreach (Rectangle area in TouchedAreas)
			{
				EditorBackdrop.Forget(area);
				// The leaves of a tree reach out of its tiles
				Rectangle seen = new(area.X - 4, area.Y - 10, area.Width + 8, area.Height + 14);
				if (area.Width > Size || area.Height > Size)
				{
					foreach ((Square square, Picture picture) in Pictures)
						picture.Changed |= square.Area.Intersects(seen);
					continue;
				}

				for (int level = Near; level <= Far; level++)
					Mark(true, level, seen);
				for (int level = 0; level <= whole; level++)
					Mark(false, level, seen);
			}

			Touched.Clear();
			TouchedAreas.Clear();
		}
	}

	private static void Mark(bool drawn, int level, Rectangle seen)
	{
		int tiles = new Square(drawn, level, 0, 0).Tiles;
		for (int x = Math.Max(0, seen.Left) / tiles; x <= seen.Right / tiles; x++)
		for (int y = Math.Max(0, seen.Top) / tiles; y <= seen.Bottom / tiles; y++)
			if (Pictures.TryGetValue(new Square(drawn, level, x, y), out Picture? picture))
				picture.Changed = true;
	}

	private static bool Old(Picture picture) => picture.Changed || (WorldEditor.Busy || WorldEditor.Simulating) && Environment.TickCount64 - picture.Made > 700;

	#endregion

	#region Colors

	private static void Work(int session)
	{
		while (session == Session)
		{
			Square square = default;
			bool found = false;
			foreach (Square wanted in Wanted)
				if (Reading.TryAdd(wanted, true))
				{
					(square, found) = (wanted, true);
					break;
				}

			if (!found)
			{
				Thread.Sleep(5);
				continue;
			}

			long started = Environment.TickCount64;
			uint[] pixels = Free.TryTake(out uint[]? buffer) ? buffer : new uint[Size * Size];
			try
			{
				Colors(square, pixels);
			}
			catch (Exception exception)
			{
				// The world is going away: uncaught on a background thread, it would close the game
				BigWorldMod.Instance.Logger.Debug($"Editor map: {exception.Message}");
				Array.Clear(pixels);
			}

			Read.Enqueue((square, pixels, started, session));
		}
	}

	private static void Colors(Square square, uint[] pixels)
	{
		// At most 16 tiles for a pixel
		int step = 1 << square.Level, samples = Math.Min(step, 4), gap = step / samples;
		List<(int, int, Color)> leaves = new();
		for (int x = 0; x < Size; x++)
		for (int y = 0; y < Size; y++)
		{
			int left = (square.X * Size + x) * step + gap / 2, top = (square.Y * Size + y) * step + gap / 2, red = 0, green = 0, blue = 0, count = 0;
			for (int i = left; i < left + samples * gap; i += gap)
			for (int j = top; j < top + samples * gap; j += gap)
			{
				if (i >= Main.maxTilesX || j >= Main.maxTilesY)
					continue;
				// Biome backgrounds only near, from where zooming in reaches the drawn levels
				Color color = EditorBackdrop.Seen(i, j, square.Level <= 1);
				(red, green, blue, count) = (red + color.R, green + color.G, blue + color.B, count + 1);
				if (gap == 1 && EditorBackdrop.Leaf(i, j) is { A: > 0 } leaf)
					leaves.Add((x, y, leaf));
			}

			pixels[y * Size + x] = count == 0 ? 0 : new Color(red / count, green / count, blue / count).PackedValue;
		}

		// 5 tiles wide and high
		foreach ((int x, int y, Color leaf) in leaves)
			for (int i = Math.Max(0, x - 2 / step); i <= Math.Min(Size - 1, x + 2 / step); i++)
			for (int j = Math.Max(0, y - 4 / step); j <= y; j++)
				pixels[j * Size + i] = leaf.PackedValue;
	}

	private static void Upload()
	{
		for (int i = 0; i < 6 && Read.TryDequeue(out (Square square, uint[] pixels, long started, int session) read); i++)
		{
			if (read.session == Session)
			{
				if (!Pictures.TryGetValue(read.square, out Picture? picture))
					Pictures[read.square] = picture = new Picture { Texture = new Texture2D(Main.instance.GraphicsDevice, Size, Size) };
				picture.Texture.SetData(read.pixels);
				(picture.Made, picture.Changed) = (read.started, read.started <= LastTouch);
				Reading.TryRemove(read.square, out _);
			}

			Free.Add(read.pixels);
		}
	}

	#endregion

	#region Drawn squares

	/// <summary>Squares of a level in view, the nearest to the middle first</summary>
	private static List<Square> InView(bool drawn, int level, Vector2 center, float scale, int width, int height)
	{
		int tiles = new Square(drawn, level, 0, 0).Tiles;
		Vector2 middle = center / 16, half = new Vector2(width, height) / 2 / scale;
		List<Square> squares = new();
		for (int x = Math.Max(0, (int)((middle.X - half.X) / tiles)); x <= Math.Min(Main.maxTilesX - 1, middle.X + half.X) / tiles; x++)
		for (int y = Math.Max(0, (int)((middle.Y - half.Y) / tiles)); y <= Math.Min(Main.maxTilesY - 1, middle.Y + half.Y) / tiles; y++)
			squares.Add(new Square(drawn, level, x, y));
		return squares.OrderBy(square => Vector2.DistanceSquared(square.Area.Center(), middle)).ToList();
	}

	/// <summary>The level drawn with the pictures of the tiles, if it is near enough</summary>
	private static int? DrawnLevel(float scale) => scale > 8 ? -4 : scale > 4 ? -3 : scale > 2 ? -2 : scale > 1 ? -1 : scale > 0.5f ? 0 : null;

	/// <summary>Before the game draws: makes the squares drawn with the pictures of the tiles, a few milliseconds each frame</summary>
	public static void Prepare(SpriteBatch spriteBatch, Vector2 center, float scale, int width, int height)
	{
		Change();
		if (EditorBackdrop.ReadColors())
			foreach ((Square square, Picture picture) in Pictures)
				picture.Changed |= !square.Drawn;
		if (WorldEditor.Busy || DrawnLevel(scale) is not { } level)
			return;
		Stopwatch watch = Stopwatch.StartNew();
		List<Square> squares = InView(true, level, center, scale, width, height);
		Make(spriteBatch, squares, watch);
		if (watch.ElapsedMilliseconds < 3 && !WorldEditor.Simulating && !Frame(squares) && level > Near)
			// Nothing left to do: what zooming in would show
			Make(spriteBatch, InView(true, level - 1, center, scale * 2, width, height), watch);
		Main.instance.GraphicsDevice.SetRenderTarget(null);
	}

	private static void Make(SpriteBatch spriteBatch, List<Square> squares, Stopwatch watch)
	{
		GraphicsDevice device = Main.instance.GraphicsDevice;
		List<Square> missing = squares.Where(square => !Pictures.TryGetValue(square, out Picture? picture) || picture.Made == 0).ToList();
		foreach (Square square in missing.Concat(squares.Where(square => Pictures.TryGetValue(square, out Picture? picture) && picture.Made > 0 && Old(picture))).ToList())
		{
			if (!Pictures.TryGetValue(square, out Picture? picture))
				Pictures[square] = picture = new Picture { Texture = new RenderTarget2D(device, DrawnSize, DrawnSize, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents) };
			RenderTarget2D target = (RenderTarget2D)picture.Texture;
			if (picture is { Made: 0, Part: 0 })
			{
				device.SetRenderTarget(target);
				device.Clear(Color.Transparent);
			}

			if (picture.Part == 0)
				picture.Changed = false;
			int tiles = Math.Min(square.Tiles, EditorSprites.Part), parts = square.Tiles / tiles, pixels = DrawnSize / parts;
			while (picture.Part < parts * parts && watch.ElapsedMilliseconds < 6)
			{
				Point place = new(picture.Part % parts, picture.Part / parts);
				Rectangle area = new(square.Area.X + place.X * tiles, square.Area.Y + place.Y * tiles, tiles, tiles), to = new(place.X * pixels, place.Y * pixels, pixels, pixels);
				if (area.X < Main.maxTilesX && area.Y < Main.maxTilesY && !Nearer(spriteBatch, target, to, area, square.Level))
					picture.Changed |= !EditorSprites.Draw(spriteBatch, target, to, area, true);
				picture.Part++;
			}

			if (picture.Part == parts * parts)
				(picture.Made, picture.Part) = (Environment.TickCount64, 0);
			picture.Used = Environment.TickCount64;
			if (watch.ElapsedMilliseconds >= 6)
				return;
		}
	}

	/// <summary>Copies an area from the next level, when it is already made</summary>
	private static bool Nearer(SpriteBatch spriteBatch, RenderTarget2D target, Rectangle to, Rectangle area, int level)
	{
		if (level == Near || WorldEditor.Simulating)
			return false;
		int tiles = new Square(true, level - 1, 0, 0).Tiles, pixels = DrawnSize / tiles;
		List<(Rectangle area, Texture2D texture)> found = new();
		for (int x = area.Left / tiles; x * tiles < area.Right; x++)
		for (int y = area.Top / tiles; y * tiles < area.Bottom; y++)
		{
			Square square = new(true, level - 1, x, y);
			if (!Pictures.TryGetValue(square, out Picture? picture) || picture.Made == 0 || picture.Changed)
				return false;
			found.Add((square.Area, picture.Texture));
		}

		Main.instance.GraphicsDevice.SetRenderTarget(target);
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
		foreach ((Rectangle whole, Texture2D texture) in found)
		{
			Rectangle part = Rectangle.Intersect(area, whole);
			spriteBatch.Draw(texture, to.TopLeft() + new Vector2(part.X - area.X, part.Y - area.Y) * pixels / 2,
				new Rectangle((part.X - whole.X) * pixels, (part.Y - whole.Y) * pixels, part.Width * pixels, part.Height * pixels), Color.White, 0, Vector2.Zero, 0.5f, SpriteEffects.None, 0);
		}

		spriteBatch.End();
		return true;
	}

	// The section of the world taking its shapes, and how far it is
	private static Point? Section;
	private static int Column;

	/// <summary>Nothing left to draw: the blocks in view take their shapes, some columns each frame (a whole section took 80 ms with many mods)</summary>
	/// <returns>False when they all have them</returns>
	private static bool Frame(List<Square> squares)
	{
		if (Section is not { } section || Main.sectionManager.SectionFramed(section.X, section.Y))
		{
			Section = null;
			Column = 0;
			foreach (Square square in squares)
			{
				Rectangle area = Rectangle.Intersect(square.Area, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
				for (int x = area.Left / Main.sectionWidth; x <= (area.Right - 1) / Main.sectionWidth; x++)
				for (int y = area.Top / Main.sectionHeight; y <= (area.Bottom - 1) / Main.sectionHeight; y++)
					if (Section == null && Main.sectionManager.SectionLoaded(x, y) && !Main.sectionManager.SectionFramed(x, y))
						Section = new Point(x, y);
				if (Section != null)
					return true;
			}

			return false;
		}

		Rectangle tiles = new(section.X * Main.sectionWidth, section.Y * Main.sectionHeight, Main.sectionWidth, Main.sectionHeight);
		WorldGen.noMapUpdate = true;
		for (Stopwatch watch = Stopwatch.StartNew(); Column < tiles.Width && watch.ElapsedMilliseconds < 6; Column++)
			for (int x = tiles.X + Column, y = tiles.Top; y < tiles.Bottom; y++)
				if (WorldGen.InWorld(x, y, 2))
				{
					WorldGen.TileFrame(x, y, true, true);
					Framing.WallFrame(x, y, true);
				}

		WorldGen.noMapUpdate = false;
		if (Column < tiles.Width)
			return true;
		Main.sectionManager.SetSectionFramed(section.X, section.Y);
		Touch(tiles);
		return true;
	}

	#endregion

	/// <param name="center">World position at the middle of the screen</param>
	/// <param name="scale">Pixels for a tile</param>
	public static void Draw(SpriteBatch spriteBatch, Vector2 center, float scale, int width, int height)
	{
		Upload();
		spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(0, 0, width, height), new Color(10, 12, 30));
		long now = Environment.TickCount64;
		int whole = Whole, level = Math.Clamp((int)Math.Floor(Math.Log2(1 / scale)), 0, whole);
		int? drawn = WorldEditor.Busy ? null : DrawnLevel(scale);
		List<Square> wanted = new();
		// Those kept of the levels between are seen until the nearest is made
		for (int shown = whole; shown >= level; shown--)
			DrawLevel(false, shown, shown == whole || shown == level);
		for (int shown = Far; shown >= drawn; shown--)
			DrawLevel(true, shown, shown == drawn);
		Wanted = wanted.ToArray();

		void DrawLevel(bool withPictures, int shown, bool needed)
		{
			foreach (Square square in InView(withPictures, shown, center, scale, width, height))
			{
				bool known = Pictures.TryGetValue(square, out Picture? picture);
				if (needed && !withPictures && (!known || Old(picture!)))
					wanted.Add(square);
				if (!known || !needed && picture!.Changed)
					continue;
				if (needed)
					picture!.Used = now;
				// Rounded edges: squares next to each other share them, no gap
				Vector2 origin = new Vector2(width, height) / 2 - center / 16 * scale;
				Rectangle area = square.Area;
				int x0 = (int)Math.Round(origin.X + area.Left * scale), x1 = (int)Math.Round(origin.X + area.Right * scale);
				int y0 = (int)Math.Round(origin.Y + area.Top * scale), y1 = (int)Math.Round(origin.Y + area.Bottom * scale);
				spriteBatch.Draw(picture!.Texture, new Rectangle(x0, y0, x1 - x0, y1 - y0), Color.White);
			}
		}

		long bytes = Pictures.Keys.Sum(square => square.Bytes);
		if (bytes <= KeptBytes)
			return;
		foreach ((Square old, Picture picture) in Pictures.Where(entry => (entry.Key.Drawn || entry.Key.Level != whole) && now - entry.Value.Used > 1000).OrderBy(entry => entry.Value.Used).ToList())
		{
			picture.Texture.Dispose();
			Pictures.Remove(old);
			bytes -= old.Bytes;
			if (bytes <= KeptBytes)
				break;
		}
	}
}
