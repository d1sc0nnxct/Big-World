using Terraria.GameContent.Drawing;
using Terraria.GameContent.Liquid;
using Terraria.Graphics;

namespace BigWorld.Editor;

/// <summary>Blocks, walls, trees, liquids and NPCs with their own pictures, for the map seen from near and for previews</summary>
public static class EditorSprites
{
	private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	private static readonly Func<int, int, byte, Texture2D> TreeTop = typeof(TileDrawing).GetMethod("GetTreeTopTexture", Any)!
		.CreateDelegate<Func<int, int, byte, Texture2D>>(Main.instance.TilesRenderer);

	private static readonly Func<int, int, byte, Texture2D> TreeBranch = typeof(TileDrawing).GetMethod("GetTreeBranchTexture", Any)!
		.CreateDelegate<Func<int, int, byte, Texture2D>>(Main.instance.TilesRenderer);

	private static readonly Color[] Liquids = { new(40, 90, 220), new(253, 62, 3), new(254, 194, 20), new(190, 150, 255) };

	/// <param name="at">In the world</param>
	/// <returns>False when its picture is still loading</returns>
	public static bool Block(SpriteBatch spriteBatch, in TileCopy tile, Vector2 at, Color color, Point? inWorld = null)
	{
		int type = tile.Type.Type;
		if (!TextureAssets.Tile[type].IsLoaded)
		{
			Main.instance.LoadTiles(type);
			if (!TextureAssets.Tile[type].IsLoaded)
				return false;
		}

		short x = tile.State.TileFrameX, y = tile.State.TileFrameY;
		int width = 16, height = 16, top = 0;
		SpriteEffects effects = SpriteEffects.None;
		if (inWorld is { } place && Main.tileFrameImportant[type])
		{
			Main.instance.TilesRenderer.GetTileDrawData(place.X, place.Y, Main.tile[place.X, place.Y], (ushort)type, ref x, ref y, out width, out height,
				out top, out _, out int addX, out int addY, out effects, out _, out _, out _);
			x += (short)addX;
			y += (short)addY;
		}
		else if (tile.State.IsHalfBlock)
		{
			height = top = 8;
		}

		spriteBatch.Draw(TextureAssets.Tile[type].Value, at + new Vector2((16 - width) / 2, top), new Rectangle(x, y, width, height), color, 0, Vector2.Zero, 1, effects, 0);
		return true;
	}

	/// <returns>False when its picture is still loading</returns>
	public static bool Wall(SpriteBatch spriteBatch, int type, int frameX, int frameY, Vector2 at, Color color)
	{
		if (!TextureAssets.Wall[type].IsLoaded)
		{
			Main.instance.LoadWall(type);
			if (!TextureAssets.Wall[type].IsLoaded)
				return false;
		}

		spriteBatch.Draw(TextureAssets.Wall[type].Value, at - new Vector2(8), new Rectangle(frameX, frameY, 32, 32), color);
		return true;
	}

	public static void Liquid(SpriteBatch spriteBatch, int type, int amount, Vector2 at, float alpha)
	{
		int height = Math.Max(2, amount * 16 / 255);
		Color color = type < Liquids.Length ? Liquids[type] : Color.SlateGray;
		spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)at.X, (int)at.Y + 16 - height, 16, height), color * alpha);
	}

	/// <param name="feet">The middle of its bottom</param>
	public static void NPC(SpriteBatch spriteBatch, int type, Rectangle? frame, Vector2 feet, int direction, Color color)
	{
		Main.instance.LoadNPC(type);
		if (!TextureAssets.Npc[type].IsLoaded)
			return;
		Texture2D texture = TextureAssets.Npc[type].Value;
		Rectangle source = frame ?? new Rectangle(0, 0, texture.Width, texture.Height / Math.Max(1, Main.npcFrameCount[type]));
		spriteBatch.Draw(texture, feet, source, color, 0, new Vector2(source.Width / 2, source.Height), 1,
			direction > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
	}

	/// <summary>The game chooses the shapes of blocks and walls when it first comes near them</summary>
	private static bool Framed(int x, int y) => Main.sectionManager.SectionFramed(x / Main.sectionWidth, y / Main.sectionHeight);

	private static bool Framed(Rectangle area)
	{
		area.Inflate(6, 6);
		area = Rectangle.Intersect(area, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
		for (int x = area.Left / Main.sectionWidth; x <= (area.Right - 1) / Main.sectionWidth; x++)
		for (int y = area.Top / Main.sectionHeight; y <= (area.Bottom - 1) / Main.sectionHeight; y++)
			if (!Main.sectionManager.SectionFramed(x, y))
				return false;
		return true;
	}

	#region The world

	/// <summary>Tiles drawn at once, and around them: trees and vines reach out of their own tiles</summary>
	public const int Part = 64;
	private const int Side = 8, Above = 4;

	private static RenderTarget2D? Large;

	public static void Unload()
	{
		Large?.Dispose();
		Large = null;
	}

	/// <summary>A part of the world, drawn at its full size and made smaller: smooth</summary>
	/// <param name="backdrop">What is behind it too, else transparent</param>
	/// <returns>False when some pictures are still loading, or some shapes are not chosen</returns>
	public static bool Draw(SpriteBatch spriteBatch, RenderTarget2D target, Rectangle to, Rectangle area, bool backdrop)
	{
		GraphicsDevice device = Main.instance.GraphicsDevice;
		Large ??= new RenderTarget2D(device, (Part + Side * 2) * 16, (Part + Side * 2) * 16, true, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
		device.SetRenderTarget(Large);
		device.Clear(Color.Transparent);
		Rectangle seen = new(area.X - Side, area.Y - Above, area.Width + Side * 2, area.Height + Side * 2);
		if (backdrop)
			EditorBackdrop.Draw(spriteBatch, seen, Matrix.Identity);
		Behind(spriteBatch, seen);
		bool complete = Framed(seen) && Game(seen) || World(spriteBatch, seen);
		device.SetRenderTarget(target);
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
		spriteBatch.Draw(Large, to, new Rectangle(Side * 16, Above * 16, area.Width * 16, area.Height * 16), Color.White);
		spriteBatch.End();
		return complete;
	}

	private static bool Full(int x, int y) => Main.tile[x, y] is { HasTile: true, BlockType: BlockType.Solid } tile && Main.tileSolid[tile.TileType] && Main.tileBlockLight[tile.TileType];

	/// <summary>The edges of blocks are not full: without this the background is seen between two of them</summary>
	private static void Behind(SpriteBatch spriteBatch, Rectangle area)
	{
		Rectangle inside = Rectangle.Intersect(area, new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
		spriteBatch.Begin();
		for (int x = inside.Left; x < inside.Right; x++)
		for (int y = inside.Top, from = y; y <= inside.Bottom; y++)
		{
			if (y < inside.Bottom && Full(x, y) && Full(x - 1, y) && Full(x + 1, y) && Full(x, y - 1) && Full(x, y + 1))
				continue;
			if (y > from)
				spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((x - area.X) * 16, (from - area.Y) * 16, 16, (y - from) * 16), new Rectangle(0, 0, 1, 1), new Color(34, 26, 22));
			from = y + 1;
		}

		spriteBatch.End();
	}

	private static readonly Action<bool, int, float, bool> DrawLiquid = typeof(Main).GetMethod("DrawLiquid", Any)!.CreateDelegate<Action<bool, int, float, bool>>(Main.instance);

	private static SpriteViewMatrix? Unzoomed;

	/// <summary>Other mods' drawing failed here: not tried forever</summary>
	private static int Failures;

	/// <summary>With the game's own code (and that of mods) like its camera mode, in the target set</summary>
	private static bool Game(Rectangle area)
	{
		if (Failures >= 3)
			return false;
		var kept = (Main.screenPosition, Main.screenWidth, Main.screenHeight, Main.offScreenRange, Main.GameViewMatrix, Main.Rasterizer, LiquidEdgeRenderer.Enabled);
		TileDrawing tiles = Main.instance.TilesRenderer;
		void Batch(Action draw)
		{
			Main.tileBatch.Begin();
			Main.spriteBatch.Begin();
			draw();
			Main.tileBatch.End();
			Main.spriteBatch.End();
		}

		try
		{
			Main.screenPosition = new Vector2(area.X, area.Y) * 16;
			(Main.screenWidth, Main.screenHeight, Main.offScreenRange) = (area.Width * 16, area.Height * 16, 0);
			Main.GameViewMatrix = Unzoomed ??= new SpriteViewMatrix(Main.instance.GraphicsDevice);
			Main.Rasterizer = RasterizerState.CullCounterClockwise;
			LiquidEdgeRenderer.Enabled = false;
			int water = EditorBackdrop.Water(area.Center.X, area.Center.Y);
			LiquidRenderer.Instance.PrepareDraw(Rectangle.Intersect(new Rectangle(area.X - 3, area.Y - 1, area.Width + 6, area.Height + 6), new Rectangle(5, 5, Main.maxTilesX - 10, Main.maxTilesY - 10)));
			Batch(() => DrawLiquid(true, water, 1, true));
			Batch(Main.instance.WallsRenderer.DrawWalls);
			foreach (bool solid in new[] { false, true })
			{
				tiles.PreDrawTiles(solid, false, true);
				Batch(() => tiles.Draw(solid, false, true, water));
				tiles.PostDrawTiles(solid, false, false);
			}

			Batch(() => DrawLiquid(false, water, 1, true));
			return true;
		}
		catch (Exception exception)
		{
			Failures++;
			BigWorldMod.Instance.Logger.Warn("Editor: the game could not draw a part of the world for the map", exception);
			foreach (Action end in new Action[] { Main.tileBatch.End, Main.spriteBatch.End })
				try
				{
					end();
				}
				catch (InvalidOperationException)
				{
					// It was not drawing
				}

			return false;
		}
		finally
		{
			(Main.screenPosition, Main.screenWidth, Main.screenHeight, Main.offScreenRange, Main.GameViewMatrix, Main.Rasterizer, LiquidEdgeRenderer.Enabled) = kept;
		}
	}

	/// <summary>The pictures of tiles alone, where the game did not choose their shapes yet</summary>
	/// <returns>False when some pictures are still loading</returns>
	private static bool World(SpriteBatch spriteBatch, Rectangle area)
	{
		bool complete = true;
		Vector2 At(int x, int y) => new Vector2(x - area.X, y - area.Y) * 16;

		void Begin(SpriteSortMode sort) =>
			spriteBatch.Begin(sort, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);

		Rectangle inside = Rectangle.Intersect(area, new Rectangle(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2));
		List<Point> liquids = new();
		Begin(SpriteSortMode.Texture);
		for (int x = inside.Left; x < inside.Right; x++)
		for (int y = inside.Top; y < inside.Bottom; y++)
		{
			Tile tile = Main.tile[x, y];
			if (tile.LiquidAmount > 0)
				liquids.Add(new Point(x, y));
			if (tile.WallType > 0 && !Full(x, y))
				complete &= Wall(spriteBatch, tile.WallType, Framed(x, y) ? tile.WallFrameX : 36, Framed(x, y) ? tile.WallFrameY : 36, At(x, y), Color.White);
		}

		spriteBatch.End();
		Begin(SpriteSortMode.Deferred);
		foreach (Point at in liquids)
			if (Main.tile[at.X, at.Y] is var tile)
				Liquid(spriteBatch, tile.LiquidType, tile.LiquidAmount, At(at.X, at.Y), 0.75f);
		spriteBatch.End();
		Begin(SpriteSortMode.Texture);
		for (int x = inside.Left; x < inside.Right; x++)
		for (int y = inside.Top; y < inside.Bottom; y++)
			if (Main.tile[x, y].HasTile)
			{
				TileCopy tile = TileCopy.Of(x, y);
				if (!Main.tileFrameImportant[tile.Type.Type] && !Framed(x, y))
					tile.State = tile.State with { TileFrameX = 18, TileFrameY = 18 };
				complete &= Block(spriteBatch, tile, At(x, y), Color.White, new Point(x, y));
			}

		spriteBatch.End();
		Rectangle near = Rectangle.Intersect(area, new Rectangle(10, 10, Main.maxTilesX - 20, Main.maxTilesY - 20));
		Begin(SpriteSortMode.Texture);
		for (int x = near.Left; x < near.Right; x++)
		for (int y = near.Top; y < near.Bottom; y++)
			if (Main.tile[x, y].HasTile)
				Foliage(spriteBatch, x, y, At(x, y));
		spriteBatch.End();
		return complete;
	}

	/// <summary>Like the game's TileDrawing.DrawTrees</summary>
	private static void Foliage(SpriteBatch spriteBatch, int x, int y, Vector2 at)
	{
		Tile tile = Main.tile[x, y];
		WorldGen.GetTreeFoliageDataMethod? data = tile.TileType switch
		{
			TileID.Trees => WorldGen.GetCommonTreeFoliageData,
			>= TileID.TreeTopaz and <= TileID.TreeAmber => WorldGen.GetGemTreeFoliageData,
			TileID.VanityTreeSakura or TileID.VanityTreeYellowWillow => WorldGen.GetVanityTreeFoliageData,
			TileID.TreeAsh => WorldGen.GetAshTreeFoliageData,
			_ => null
		};
		if (data == null || tile.TileFrameY < 198 || tile.TileFrameX is not (22 or 44 or 66))
			return;
		int frame = WorldGen.GetTreeFrame(tile), style = 0, side = tile.TileFrameX switch { 44 => 1, 66 => -1, _ => 0 };
		if (!data(x, y, side, ref frame, ref style, out _, out int width, out int height))
			return;
		if (side == 0)
			spriteBatch.Draw(TreeTop(style, 0, tile.TileColor), at + new Vector2(8, 16), new Rectangle(frame * (width + 2), 0, width, height), Color.White, 0,
				new Vector2(width / 2, height), 1, SpriteEffects.None, 0);
		else if (side == 1)
			spriteBatch.Draw(TreeBranch(style, 0, tile.TileColor), at + new Vector2(16, 12), new Rectangle(0, frame * 42, 40, 40), Color.White, 0,
				new Vector2(40, 24), 1, SpriteEffects.None, 0);
		else
			spriteBatch.Draw(TreeBranch(style, 0, tile.TileColor), at + new Vector2(0, 18), new Rectangle(42, frame * 42, 40, 40), Color.White, 0,
				new Vector2(0, 30), 1, SpriteEffects.None, 0);
	}

	#endregion
}
