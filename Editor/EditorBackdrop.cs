using System.Collections.Concurrent;

namespace BigWorld.Editor;

/// <summary>
/// What the map shows where there is neither block nor wall: the sky and mountains, or the caves, of the biome of each
/// place (those of mods only show when the game itself draws). Also the average colors of pictures, for the far levels.
/// </summary>
public static class EditorBackdrop
{
	private enum Biome : byte { Unknown, Forest, Snow, Desert, Jungle, Corruption, Crimson, Hallow, Mushroom, Ocean }

	private const int Cell = 64;

	/// <summary>The biome of each cell of the world, when it was needed. Also from the threads reading colors</summary>
	private static byte[] Known = Array.Empty<byte>();

	/// <summary>Where the ground is, in most places</summary>
	private static int Ground;

	private static int Columns => Main.maxTilesX / Cell + 1;

	public static void Start()
	{
		Known = new byte[Columns * (Main.maxTilesY / Cell + 1)];
		List<int> heights = new();
		for (int x = 50; x < Main.maxTilesX - 50; x += Math.Max(1, Main.maxTilesX / 200))
		{
			int y = 40;
			while (y < Main.worldSurface && !(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]))
				y++;
			heights.Add(y);
		}

		heights.Sort();
		Ground = heights.Count > 0 ? heights[heights.Count / 2] : (int)Main.worldSurface / 2;
	}

	/// <summary>Tiles changed there</summary>
	public static void Forget(Rectangle area)
	{
		for (int x = Math.Max(0, area.Left / Cell - 1); x <= Math.Min(Columns - 1, area.Right / Cell + 1); x++)
		for (int y = Math.Max(0, area.Top / Cell - 1); y <= Math.Min(Main.maxTilesY / Cell, area.Bottom / Cell + 1); y++)
			Known[y * Columns + x] = 0;
	}

	private static Biome At(int x, int y)
	{
		x = Math.Clamp(x / Cell, 0, Columns - 1);
		y = Math.Clamp(y / Cell, 0, Main.maxTilesY / Cell);
		byte[] known = Known;
		int place = y * Columns + x;
		if (place >= known.Length)
			return Biome.Forest;
		if (known[place] == 0)
			known[place] = (byte)Find(x, y);
		return (Biome)known[place];
	}

	/// <summary>Like SceneMetrics: counts the tiles around (one in 16), with its limits for that many</summary>
	private static Biome Find(int column, int row)
	{
		if (row * Cell < Main.worldSurface && (column * Cell < WorldGen.beachDistance || (column + 1) * Cell > Main.maxTilesX - WorldGen.beachDistance))
			return Biome.Ocean;
		int corrupt = 0, crimson = 0, hallow = 0, snow = 0, sand = 0, jungle = 0, mushroom = 0;
		for (int x = Math.Max(0, column - 1) * Cell; x < Math.Min(Main.maxTilesX, (column + 2) * Cell); x += 4)
		for (int y = Math.Max(0, row - 1) * Cell; y < Math.Min(Main.maxTilesY, (row + 2) * Cell); y += 4)
		{
			Tile tile = Main.tile[x, y];
			if (!tile.HasTile)
				continue;
			int type = tile.TileType;
			corrupt += TileID.Sets.CorruptBiome[type];
			crimson += TileID.Sets.CrimsonBiome[type];
			hallow += TileID.Sets.HallowBiome[type];
			snow += TileID.Sets.SnowBiome[type];
			sand += TileID.Sets.SandBiome[type];
			jungle += TileID.Sets.JungleBiome[type];
			mushroom += TileID.Sets.MushroomBiome[type];
		}

		return mushroom > 11 ? Biome.Mushroom : corrupt > 33 ? Biome.Corruption : crimson > 33 ? Biome.Crimson : hallow > 14 ? Biome.Hallow :
			snow > 165 ? Biome.Snow : jungle > 15 ? Biome.Jungle : sand > 165 ? Biome.Desert : Biome.Forest;
	}

	#region Pictures

	/// <summary>The game's background pictures, the farthest first</summary>
	private static int[] Mountains(Biome biome, int x) => biome switch
	{
		Biome.Snow => Main.snowBG,
		Biome.Desert => Main.desertBG,
		Biome.Jungle => Main.jungleBG,
		Biome.Corruption => Main.corruptBG,
		Biome.Crimson => Main.crimsonBG,
		Biome.Hallow => Main.hallowBG,
		Biome.Mushroom => Main.mushroomBG,
		Biome.Ocean => new[] { Main.oceanBG },
		_ => x < Main.treeX[0] ? Main.treeBGSet1 : x < Main.treeX[1] ? Main.treeBGSet2 : x < Main.treeX[2] ? Main.treeBGSet3 : Main.treeBGSet4
	};

	/// <summary>Like Main.DrawBackground: under the surface, then in the cavern layer</summary>
	private static int Caves(int x, int y, bool deep)
	{
		(int dirt, int rock) = At(x, y) switch
		{
			Biome.Snow => Main.iceBackStyle switch { 0 => (33, 32), 1 => (118, 117), 2 => (165, 167), _ => (120, 119) },
			Biome.Jungle => Main.jungleBackStyle == 0 ? (147, 149) : (154, 156),
			Biome.Mushroom => (63, 65),
			Biome.Corruption => (67, 193 + Main.worldID % 4),
			Biome.Crimson => (67, 188 + Main.worldID % 5),
			Biome.Hallow => (67, 197 + Main.worldID % 3),
			_ => (Main.caveBackStyle[x <= Main.caveBackX[0] ? 0 : x <= Main.caveBackX[1] ? 1 : x <= Main.caveBackX[2] ? 2 : 3] + 3) switch
			{
				3 => (67, 69), 4 => (71, 72), 5 => (74, 76), 6 => (78, 80), 7 => (81, 82), 8 => (84, 86), 9 => (87, 89), _ => (122, 124)
			}
		};
		return deep ? rock : dirt;
	}

	private static Color Sky(int y) => Color.Lerp(new Color(50, 40, 255), new Color(145, 185, 255), (float)(y / Math.Max(1, Main.worldSurface)));

	private static readonly Color Hell = new(38, 16, 12);

	private static Texture2D? Picture(int background)
	{
		if (background < 0)
			return null;
		Main.instance.LoadBackground(background);
		return TextureAssets.Background[background].IsLoaded ? TextureAssets.Background[background].Value : null;
	}

	/// <summary>Like Main.CalculateWaterStyle</summary>
	public static int Water(int x, int y) => At(x, y) switch
	{
		Biome.Corruption => 2, Biome.Jungle => 3, Biome.Hallow => 4, Biome.Snow => 5, Biome.Desert => y > Main.worldSurface ? 12 : 6, Biome.Crimson => 10,
		_ => y <= Main.worldSurface ? 0 : y <= Main.rockLayer + 40 ? 7 : 8
	};

	/// <summary>Moves the borders of biomes a little, the same way each time</summary>
	private static int Jitter(int x, int y, int range) => (int)((uint)(x * 73856093 ^ y * 19349663) * 2654435761u >> 16) % range - range / 2;

	/// <param name="pixels">From pixels of the world, less the area's corner, to those of the target</param>
	public static void Draw(SpriteBatch spriteBatch, Rectangle area, Matrix pixels)
	{
		Texture2D white = TextureAssets.MagicPixel.Value;
		Rectangle one = new(0, 0, 1, 1);
		int surface = (int)Main.worldSurface, hell = Main.UnderworldLayer;
		// Pictures repeat beyond their edges
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearWrap, DepthStencilState.None, RasterizerState.CullNone, null, pixels);
		for (int y = area.Top; y < Math.Min(area.Bottom, surface); y++)
			spriteBatch.Draw(white, new Rectangle(0, (y - area.Y) * 16, area.Width * 16, 16), one, Sky(y));
		const int strip = 8;
		if (area.Top < surface && area.Bottom > Ground - 100)
			for (int x = area.Left - area.Left % strip; x < area.Right; x += strip)
			{
				// Goes from the biome of a cell to the next one's
				float place = Math.Max(0, (x + strip / 2f) / Cell - 0.5f);
				int cell = (int)place;
				Biome left = At(cell * Cell, Ground), right = At((cell + 1) * Cell, Ground);
				DrawMountains(left, x, 1);
				if (right != left)
					DrawMountains(right, x, place - cell);
			}

		void DrawMountains(Biome biome, int x, float alpha)
		{
			int[] layers = Mountains(biome, x);
			for (int i = 0; i < layers.Length; i++)
			{
				if (Picture(layers[i]) is not { } texture)
					continue;
				const int scale = 2;
				int height = Math.Min(texture.Height, Main.backgroundHeight[layers[i]]), top = (Ground - 50 + i * 12) * 16 - area.Y * 16, shown = height * scale;
				Rectangle source = new(x * 16 / scale % texture.Width, 0, strip * 16 / scale, height);
				spriteBatch.Draw(texture, new Rectangle((x - area.X) * 16, top, strip * 16, shown), source, Color.White * alpha);
				int rest = (surface - area.Y) * 16 - top - shown;
				if (rest > 0) // Down to the caves
					spriteBatch.Draw(texture, new Rectangle((x - area.X) * 16, top + shown, strip * 16, rest), source with { Y = height - 2, Height = 1 }, Color.White * alpha);
			}
		}

		const int wide = 8, high = 6; // Tiles of the pieces cave backgrounds are made of
		for (int row = Math.Max(0, (area.Top - surface) / high); surface + row * high < Math.Min(area.Bottom, hell); row++)
		for (int column = area.Left / wide; column * wide < area.Right; column++)
		{
			int x = column * wide, y = surface + row * high;
			if (Picture(Caves(x + Jitter(column, row, 24), y + Jitter(row, column, 24), y >= Main.rockLayer)) is { } texture)
				spriteBatch.Draw(texture, new Rectangle((x - area.X) * 16, (y - area.Y) * 16, wide * 16, high * 16),
					new Rectangle(16 + column * wide * 16 % Math.Max(128, texture.Width - 32), row * high * 16 % Math.Max(96, texture.Height), wide * 16, high * 16), new Color(230, 230, 230));
		}

		if (area.Bottom > hell)
			spriteBatch.Draw(white, new Rectangle(0, (hell - area.Y) * 16, area.Width * 16, (area.Bottom - hell) * 16), one, Hell);
		spriteBatch.End();
	}

	#endregion

	#region Average colors

	private enum Of { Tile, Wall, Background }

	private static readonly ConcurrentDictionary<(Of, int), uint> Colors = new();
	private static readonly ConcurrentQueue<(Of, int)> Asked = new();

	/// <summary>Not known yet: it is read soon, on the main thread, and 0 until then</summary>
	private static uint Average(Of of, int type)
	{
		if (Colors.TryGetValue((of, type), out uint color))
			return color;
		if (Colors.TryAdd((of, type), 0))
			Asked.Enqueue((of, type));
		return 0;
	}

	/// <returns>True when new colors are known, and none are asked for: what is far can be made again with them</returns>
	public static bool ReadColors()
	{
		Stopwatch watch = Stopwatch.StartNew();
		bool some = false;
		while (watch.ElapsedMilliseconds < 3 && Asked.TryDequeue(out (Of of, int type) next))
		{
			Asset<Texture2D> asset = next.of switch { Of.Tile => TextureAssets.Tile[next.type], Of.Wall => TextureAssets.Wall[next.type], _ => TextureAssets.Background[next.type] };
			if (next.of == Of.Tile) Main.instance.LoadTiles(next.type);
			else if (next.of == Of.Wall) Main.instance.LoadWall(next.type);
			else Main.instance.LoadBackground(next.type);
			if (!asset.IsLoaded)
			{
				Asked.Enqueue(next);
				return false;
			}

			Texture2D texture = asset.Value;
			// The middle of a block without neighbors missing, of a wall too; of a landscape its lower part
			Rectangle part = Rectangle.Intersect(texture.Bounds, next.of switch
			{
				Of.Tile => new Rectangle(18, 18, 52, 16), Of.Wall => new Rectangle(36, 36, 104, 32),
				_ => texture.Height > 200 ? new Rectangle(0, texture.Height * 2 / 3, texture.Width, 8) : new Rectangle(0, 0, texture.Width, 96)
			});
			if (part.IsEmpty || texture.Format != SurfaceFormat.Color)
				continue;
			Color[] pixels = new Color[part.Width * part.Height];
			texture.GetData(0, part, pixels, 0, pixels.Length);
			long red = 0, green = 0, blue = 0, count = 0;
			foreach (Color pixel in pixels)
				if (pixel.A > 128)
					(red, green, blue, count) = (red + pixel.R, green + pixel.G, blue + pixel.B, count + 1);
			if (count == 0)
				continue;
			Colors[next] = new Color((int)(red / count), (int)(green / count), (int)(blue / count)).PackedValue;
			some = true;
		}

		Waiting |= some;
		if (!Waiting || !Asked.IsEmpty)
			return false;
		Waiting = false;
		return true;
	}

	private static bool Waiting;

	private static readonly Color[] Leaves =
	{
		default, new(40, 130, 60), new(190, 210, 225), new(90, 140, 50), new(80, 140, 30), new(110, 90, 150), new(160, 50, 45), new(90, 170, 210), new(80, 100, 210), new(70, 140, 60)
	};

	/// <summary>The color of the leaves of a tree, default when there is none</summary>
	public static Color Leaf(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && tile.TileType == TileID.Trees && tile.TileFrameX == 22 && tile.TileFrameY >= 198 ? Leaves[(int)At(x, y)] : default;
	}

	/// <summary>The color a tile has from far. From any thread</summary>
	/// <param name="backdrop">With the biome's background where there is nothing, else the map's own color</param>
	public static Color Seen(int x, int y, bool backdrop = true)
	{
		Tile tile = Main.tile[x, y];
		uint color = 0;
		if (tile.HasTile)
			color = Main.tileFrameImportant[tile.TileType] || tile.TileColor != 0 ? 0 : Average(Of.Tile, tile.TileType);
		else if (tile.LiquidAmount <= 32)
		{
			if (tile.WallType != 0)
				color = tile.WallColor != 0 ? 0 : Average(Of.Wall, tile.WallType);
			else if (!backdrop)
				color = 0;
			else if (y >= Main.UnderworldLayer)
				return Hell;
			else if (y >= Main.worldSurface)
				color = Scaled(Average(Of.Background, Caves(x, y, y >= Main.rockLayer)));
			else if (y < Ground - 30)
				return Sky(y);
			else if (Mountains(At(x, Ground), x) is { Length: > 0 } layers && layers[^1] >= 0)
				color = Average(Of.Background, layers[^1]);
			else
				return Sky(y);
		}

		if (color != 0)
			return new Color { PackedValue = color };
		return MapReader.Read(x, y, false) is { } map ? MapHelper.GetMapTileXnaColor(ref map) : default;
	}

	private static uint Scaled(uint color) => color == 0 ? 0 : new Color { PackedValue = color }.MultiplyRGB(new Color(230, 230, 230)).PackedValue;

	#endregion
}
