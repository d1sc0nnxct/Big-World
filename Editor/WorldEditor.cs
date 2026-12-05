using System.Threading.Tasks;
using Terraria.DataStructures;
using Terraria.Graphics;
using Terraria.Graphics.Light;
using Terraria.UI;
using Terraria.WorldBuilding;

namespace BigWorld.Editor;

/// <summary>
/// World editor in the game, like TEdit: the world stands still (no players, NPCs, liquids or growth updated) unless it is
/// simulated, a free camera moves and zooms out to the whole world, and tiles, walls, liquids, objects and NPCs (also other
/// mods') are placed with the mouse. Generation steps (vanilla's and other mods') can be applied to the world one by one.
/// Entered from the world list ("Edit in Editor") or when creating a world ("Create in Editor": an empty world). Playing
/// the world and coming back needs no loading.
/// </summary>
public class WorldEditor : ModSystem
{
	/// <summary>The next world entered is edited</summary>
	public static bool Pending;

	/// <summary>The world being created is made empty and edited</summary>
	public static bool CreateEmpty;

	/// <summary>The world was entered in the editor: it can be played, and the editor come back to</summary>
	public static bool Session { get; private set; }

	public static bool Active { get; private set; }
	public static bool Busy => Running != null;

	private static Vector2 Camera;

	/// <summary>Pixels of the screen for a pixel of the world</summary>
	private static float Zoom = 1;

	private static Task? Running;
	public static string Status = "";
	public static GenerationProgress? Progress;

	public static List<GenPass> Passes = new();
	private static readonly Dictionary<GenPass, int> Applied = new();
	public static int TimesApplied(GenPass pass) => Applied.GetValueOrDefault(pass);
	public static void CountApplied(GenPass pass, int change) => Applied[pass] = Math.Max(0, TimesApplied(pass) + change);

	public static EditorUI? UI { get; private set; }
	private static UserInterface? Interface, PlayInterface;

	private static Hook? PreWorldGenHook, RunTasksHook, LayersHook;
	private static bool Capturing;

	private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	public override void Load()
	{
		if (Main.dedServ)
			return;
		On_Main.DoUpdateInWorld += Freeze;
		On_Main.DoDraw += DrawMapOnly;
		On_Main.DrawMap += DrawEditor;
		On_Player.Update += (orig, self, i) =>
		{
			if (Active) // Other mods' player effects and messages ran while simulating
			{
				if (i == Main.myPlayer)
					self.UpdateBiomes(); // What appears around it
			}
			else
				orig(self, i);
		};
		On_UserInterface.Update += (orig, self, time) =>
		{
			if (!Active || Main.gameMenu || self == Interface) // Hidden panels of other mods took clicks
				orig(self, time);
		};
		On_WorldGenerator.GenerateWorld += EmptyWorld;
		On_WorldGen.do_worldGenCallBack += EditCreated;
		On_UIWorldListItem.ctor += EditButton;
		On_UIWorldCreation.MakeBackAndCreatebuttons += CreateButton;
		PreWorldGenHook = new Hook(typeof(SystemLoader).GetMethod(nameof(SystemLoader.PreWorldGen), Any)!,
			(Action orig) =>
			{
				if (!Capturing) // Other mods reset their world data there
					orig();
			});
		// After every mod added its own
		LayersHook = new Hook(typeof(SystemLoader).GetMethod(nameof(SystemLoader.ModifyInterfaceLayers), Any)!,
			(Action<List<GameInterfaceLayer>> orig, List<GameInterfaceLayer> layers) =>
			{
				orig(layers);
				ChangeLayers(layers);
			});
		RunTasksHook = new Hook(typeof(WorldGen).GetMethod("GenerateWorld_RunTasksAndFinish", Any)!,
			(Action<int, Stopwatch, GenerationProgress> orig, int seed, Stopwatch stopwatch, GenerationProgress progress) =>
			{
				if (Capturing)
					CaptureTasks();
				else
					orig(seed, stopwatch, progress);
			});
	}

	public override void Unload()
	{
		PreWorldGenHook?.Dispose();
		RunTasksHook?.Dispose();
		LayersHook?.Dispose();
		Interface = PlayInterface = null;
		UI = null;
		Main.QueueMainThreadAction(EditorMap.Stop);
	}

	public override void OnWorldLoad()
	{
		if (Main.dedServ || Main.netMode != NetmodeID.SinglePlayer || !Pending)
			return;
		Pending = false;
		Start();
	}

	/// <summary>Also when a client joins a server that edits its world</summary>
	private static void Start()
	{
		Active = Session = true;
		// Worlds made in the editor have no spawn yet (the player spawning there crashed): the middle of the world
		if (Main.spawnTileX < 50 || Main.spawnTileX > Main.maxTilesX - 50 || Main.spawnTileY < 50 || Main.spawnTileY > Main.maxTilesY - 50)
		{
			Main.spawnTileX = Main.maxTilesX / 2;
			Main.spawnTileY = Main.worldSurface > 50 ? (int)Main.worldSurface / 2 : Main.maxTilesY / 4;
		}

		Camera = new Vector2(Main.spawnTileX, Main.spawnTileY) * 16;
		Zoom = OldMinimum = Main.ForcedMinimumZoom;
		GameCamera = Camera;
		Layout = default;
		History.Clear();
		EditorTools.Reset();
		Applied.Clear();
		Framed.Clear();
		Passes = new List<GenPass>();
		UI = new EditorUI();
		Interface = new UserInterface();
		Interface.SetState(UI);
		PlayInterface = new UserInterface();
		PlayInterface.SetState(new PlayUI());
		Main.QueueMainThreadAction(EditorMap.Start);
	}

	public override void OnWorldUnload()
	{
		if (!Session)
			return;
		Pending = Active = Session = Simulating = false;
		Lighting.Mode = Lighting.Mode;
		Before = null;
		Interface = PlayInterface = null;
		UI = null;
		Passes = new List<GenPass>();
		Applied.Clear();
		Framed.Clear();
		History.Clear();
		EditorTools.Reset();
		Main.QueueMainThreadAction(EditorMap.Stop);
		WorldGen.drunkWorldGen = WorldGen.drunkWorldGenText = WorldGen.remixWorldGen = false; // The menu's logo
	}

	#region Simulating and playing

	public static bool Simulating { get; internal set; }
	public static int Speed = 1;

	/// <summary>The world before it was simulated or played</summary>
	private static WorldEntry? Before;

	public static bool CanRevert => Before != null;

	public static void Simulate()
	{
		if (Busy)
			return;
		History.EndStroke();
		if (Main.netMode == NetmodeID.MultiplayerClient)
		{
			EditorNet.Simulate(!Simulating); // For everyone, and not undone
			return;
		}

		if (!Simulating)
		{
			Before = WorldEntry.Before();
			if (Before == null)
				Main.NewText(EditorUI.Text("NoUndo"), Color.OrangeRed);
		}

		Simulating = !Simulating;
		if (!Simulating)
			Keep();
	}

	/// <summary>What happened since is one step to undo</summary>
	private static void Keep()
	{
		if (Before == null)
			return;
		Before.After(false);
		History.Push(Before);
		Before = null;
	}

	/// <summary>Leaves the editor and plays where the camera is</summary>
	public static void Play()
	{
		if (Busy || !Alone())
			return;
		if (Simulating)
			Simulate();
		History.EndStroke();
		Before = WorldEntry.Before();
		Active = false;
		Lighting.Mode = Lighting.Mode; // The game's light again
		Player player = Main.LocalPlayer;
		player.Center = Camera;
		player.velocity = Vector2.Zero;
		player.fallStart = (int)(player.position.Y / 16);
	}

	/// <summary>Back to the editor, with what playing changed or without it</summary>
	public static void Return(bool keep)
	{
		Player player = Main.LocalPlayer;
		Camera = player.Center;
		player.dead = false;
		player.statLife = player.statLifeMax2;
		Active = true;
		EditorMap.TouchAll();
		if (keep)
		{
			Keep();
			return;
		}

		Before?.After(false);
		Before?.Swap();
		Before = null;
		Main.refreshMap = true;
	}

	/// <summary>Not when others edit the world too</summary>
	public static bool Alone()
	{
		if (Main.netMode == NetmodeID.SinglePlayer)
			return true;
		Main.NewText(EditorUI.Text("SinglePlayerOnly"), Color.OrangeRed);
		return false;
	}

	private static void Freeze(On_Main.orig_DoUpdateInWorld orig, Main self, Stopwatch sw)
	{
		if (!Active)
		{
			orig(self, sw);
			return;
		}

		if (!Simulating)
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
				EditorNet.Still();
			return;
		}

		// A ghost does nothing and nothing happens to it, but creatures appear around it
		Player player = Main.LocalPlayer;
		player.ghost = true;
		try
		{
			for (int i = 0; i < (Main.netMode == NetmodeID.SinglePlayer ? Speed : 1); i++) // The server's speed
			{
				player.Center = Camera;
				orig(self, sw);
			}
		}
		finally
		{
			player.ghost = false;
		}
	}

	#endregion

	#region Camera, keys and mouse

	private static readonly FieldInfo LightField = typeof(Lighting).GetField("_activeEngine", Any)!;
	private static readonly ILightingEngine FullLight = new EverythingLit();

	/// <summary>Caves are black for the game until lit</summary>
	private class EverythingLit : ILightingEngine
	{
		public void ProcessArea(Rectangle area) => Main.renderCount = (Main.renderCount + 1) % 4; // Like the game's: it draws the tiles again from it
		public Vector3 GetColor(int x, int y) => Vector3.One;
		public void AddLight(int x, int y, Vector3 color) { }
		public void Rebuild() { }
		public void Clear() { }
	}

	/// <summary>Too far for the game to draw, or the world is being changed: the map is shown instead</summary>
	private static bool OnMap => Busy || Zoom < Main.ForcedMinimumZoom - 0.001f;

	private static Vector2 Screen => new(PlayerInput.RealScreenWidth, PlayerInput.RealScreenHeight);
	private static Vector2 MousePixel => new(PlayerInput.MouseX, PlayerInput.MouseY);

	/// <summary>Where the game draws the world. It stays while the map is shown: the game loaded every place dragged over</summary>
	private static Vector2 GameCamera;

	/// <summary>From the world, less a position, to the pixels of the screen</summary>
	public static Matrix View(out Vector2 position)
	{
		position = OnMap ? Camera : Main.screenPosition;
		return OnMap ? Matrix.CreateScale(Zoom, Zoom, 1) * Matrix.CreateTranslation(Screen.X / 2, Screen.Y / 2, 0) : Main.GameViewMatrix.TransformationMatrix;
	}

	private static Vector2 MouseInWorld => Vector2.Transform(MousePixel, Matrix.Invert(View(out Vector2 position))) + position;

	public static Rectangle ToScreen(Rectangle tiles)
	{
		Matrix view = View(out Vector2 position);
		Vector2 from = Vector2.Transform(new Vector2(tiles.Left, tiles.Top) * 16 - position, view);
		Vector2 to = Vector2.Transform(new Vector2(tiles.Right, tiles.Bottom) * 16 - position, view);
		return new Rectangle((int)from.X, (int)from.Y, Math.Max(1, (int)to.X - (int)from.X), Math.Max(1, (int)to.Y - (int)from.Y));
	}

	private static bool MapOnly;

	/// <summary>Under the map the game draws nothing, like under its own full screen map</summary>
	private static void DrawMapOnly(On_Main.orig_DoDraw orig, Main self, GameTime gameTime)
	{
		MapOnly = Active && OnMap && !Main.gameMenu;
		if (!MapOnly)
		{
			orig(self, gameTime);
			return;
		}

		EditorMap.Prepare(Main.spriteBatch, Camera, Zoom * 16, (int)Screen.X, (int)Screen.Y);
		Main.mapFullscreen = true;
		try
		{
			orig(self, gameTime);
		}
		finally
		{
			Main.mapFullscreen = MapOnly = false;
		}
	}

	private static void DrawEditor(On_Main.orig_DrawMap orig, Main self, GameTime gameTime)
	{
		if (!MapOnly)
		{
			orig(self, gameTime);
			return;
		}

		SpriteBatch spriteBatch = Main.spriteBatch;
		spriteBatch.End();
		PlayerInput.SetZoom_UI(); // For the panels under the mouse
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
		DrawWorld(spriteBatch);
		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise,
			null, Main.UIScaleMatrix);
		Interface?.Draw(spriteBatch, gameTime);
	}

	public static void Fill(SpriteBatch spriteBatch, Rectangle tiles, Color color)
	{
		spriteBatch.Draw(TextureAssets.MagicPixel.Value, ToScreen(tiles), color);
	}

	public override void ModifyScreenPosition()
	{
		if (!Active)
			return;
		Main.screenPosition = GameCamera - new Vector2(Main.screenWidth, Main.screenHeight) / 2;
	}

	public override void ModifyTransformMatrix(ref SpriteViewMatrix transform)
	{
		if (Active && !Main.gameMenu)
			transform.Zoom = new Vector2(Math.Max(Zoom, Main.ForcedMinimumZoom));
	}

	private static KeyboardState OldKeys;
	private static bool OldLeft, OldRight, OldMiddle, Blocked;
	private static int OldWheel;
	private static Vector2 OldMouse;

	// The panels are laid out again when one changes
	private static (int, int, float) Layout;
	private static float OldMinimum;

	public static bool Pressed(Keys key) => Main.keyState.IsKeyDown(key) && !OldKeys.IsKeyDown(key);

	public override void UpdateUI(GameTime gameTime)
	{
		if (Main.netMode == NetmodeID.MultiplayerClient && EditorNet.Editing && !Session)
			Start();
		if (Session && Layout != (Main.screenWidth, Main.screenHeight, Main.UIScale))
		{
			Layout = (Main.screenWidth, Main.screenHeight, Main.UIScale);
			UI?.Arrange();
			Interface?.Recalculate();
			PlayInterface?.Recalculate();
		}

		if (Session && !Active)
		{
			PlayInterface?.Update(gameTime);
			if (PlayInterface?.CurrentState is PlayUI { MouseOver: true })
				Main.LocalPlayer.mouseInterface = true;
		}

		if (!Active || Interface == null)
			return;
		if (OldMinimum != Main.ForcedMinimumZoom)
		{
			// The window changed: the same part of the world
			Zoom *= Main.ForcedMinimumZoom / OldMinimum;
			OldMinimum = Main.ForcedMinimumZoom;
		}

		if (LightField.GetValue(null) != FullLight)
			LightField.SetValue(null, FullLight);
		Interface.Update(gameTime);
		Main.playerInventory = false;
		if (!Simulating)
		{
			// They are made while drawing, and would never go
			foreach (Dust dust in Main.dust)
				dust.active = false;
			foreach (Gore gore in Main.gore)
				gore.active = false;
		}

		FrameNPCs();
		Input(UI!.MouseOver());
		Follow();
		EditorNet.Update(MouseInWorld);
	}

	private static int Followed;

	/// <summary>The game draws, lights and sounds the place seen. At once after a jump: it would show the last place for a moment</summary>
	private static void Follow()
	{
		Player player = Main.LocalPlayer;
		if (OnMap)
		{
			player.Center = GameCamera;
			Main.ambientWaterfallStrength = Main.ambientLavafallStrength = Main.ambientLavaStrength = 0;
			return;
		}

		bool jumped = Vector2.Distance(GameCamera, Camera) > 800;
		player.Center = GameCamera = Camera; // Music and backgrounds follow it
		if (jumped)
		{
			Main.renderNow = true;
			Main.instantBGTransitionCounter = 10;
		}

		// The biome is otherwise found while the world is simulated
		if (!jumped && ++Followed % 20 != 0)
			return;
		Main.screenPosition = GameCamera - new Vector2(Main.screenWidth, Main.screenHeight) / 2;
		player.ForceUpdateBiomes();
		if (jumped)
			Main.instance.waterfallManager.FindWaterfalls(true);
	}

	/// <summary>Also from the menu, while a generation step runs</summary>
	public static void Input(bool overUI)
	{
		bool left = Main.mouseLeft, right = Main.mouseRight, middle = Main.mouseMiddle;
		int wheel = PlayerInput.MouseInfo.ScrollWheelValue;
		Vector2 mouse = MousePixel;
		// A click that starts on a panel stays there
		if (overUI && (left && !OldLeft || right && !OldRight))
			Blocked = true;
		else if (!left && !right)
			Blocked = false;

		if (right && !Blocked)
			Camera -= (mouse - OldMouse) / Zoom;
		if (wheel != OldWheel && !overUI)
		{
			Vector2 offset = mouse - Screen / 2;
			float whole = Math.Min(Screen.X / Main.maxTilesX, Screen.Y / Main.maxTilesY) / 16;
			float zoom = Math.Clamp(Zoom * (float)Math.Pow(1.25, (wheel - OldWheel) / 120.0), whole / 4, Main.ForcedMinimumZoom * 32);
			if (Math.Abs(zoom / Main.ForcedMinimumZoom - 1) < 0.1f)
				zoom = Main.ForcedMinimumZoom;
			Camera += offset / Zoom - offset / zoom; // What is under the mouse stays there
			Zoom = zoom;
		}

		bool typing = EditorTextBox.Focused != null || Main.drawingPlayerChat;
		bool control = Main.keyState.IsKeyDown(Keys.LeftControl) || Main.keyState.IsKeyDown(Keys.RightControl);
		if (!typing && !control)
		{
			float speed = (Main.keyState.IsKeyDown(Keys.LeftShift) ? 64 : 16) / Math.Min(1, Zoom);
			if (Main.keyState.IsKeyDown(Keys.W)) Camera.Y -= speed;
			if (Main.keyState.IsKeyDown(Keys.S)) Camera.Y += speed;
			if (Main.keyState.IsKeyDown(Keys.A)) Camera.X -= speed;
			if (Main.keyState.IsKeyDown(Keys.D)) Camera.X += speed;
		}

		Camera = Vector2.Clamp(Camera, Vector2.Zero, new Vector2(Main.maxTilesX, Main.maxTilesY) * 16);
		if (!Busy)
		{
			Point tile = MouseInWorld.ToTileCoordinates();
			if (!typing)
				UI!.PressKeys(control, Main.keyState.IsKeyDown(Keys.LeftShift));
			if (middle && !OldMiddle && !overUI)
			{
				EditorTools.Pick(tile);
				UI!.ShowPicked();
			}
			EditorTools.Mouse(tile, MouseInWorld, left && !OldLeft && !Blocked && !overUI, left && !Blocked);
		}

		(OldLeft, OldRight, OldMiddle, OldWheel, OldMouse, OldKeys) = (left, right, middle, wheel, mouse, Main.keyState);
	}

	private static readonly HashSet<NPC> Framed = new();

	/// <summary>An NPC gets its picture when it is updated: before that, all its animations were drawn at once</summary>
	private static void FrameNPCs()
	{
		foreach (NPC npc in Main.npc)
		{
			if (!npc.active || Framed.Contains(npc))
				continue;
			Main.instance.LoadNPC(npc.type);
			if (!TextureAssets.Npc[npc.type].IsLoaded)
				continue;
			Framed.Add(npc);
			npc.frame = new Rectangle(0, 0, TextureAssets.Npc[npc.type].Width(), TextureAssets.Npc[npc.type].Height() / Math.Max(1, Main.npcFrameCount[npc.type]));
			try
			{
				npc.FindFrame();
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Debug($"Editor: {npc.FullName} is drawn with its first picture: {exception.Message}");
			}
		}
	}

	/// <summary>Tiles and walls around changed ones</summary>
	public static void Frame(ICollection<Point> cells) => EditorTools.Frame(cells);

	private static void ChangeLayers(List<GameInterfaceLayer> layers)
	{
		int index = Math.Max(layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text"), 0);
		if (Session && !Active)
			layers.Insert(index, new LegacyGameInterfaceLayer("BigWorld: Return to editor", () =>
			{
				PlayInterface?.Draw(Main.spriteBatch, new GameTime());
				return true;
			}, InterfaceScaleType.UI));
		if (!Active)
			return;
		foreach (GameInterfaceLayer layer in layers)
			if (layer.Name is not ("Vanilla: Player Chat" or "Vanilla: Mouse Text" or "Vanilla: Cursor" or "Vanilla: Interface Logic 1" or
			    "Vanilla: Interface Logic 2" or "Vanilla: Interface Logic 3" or "Vanilla: Interface Logic 4"))
				layer.Active = false;
		layers.Insert(index, new LegacyGameInterfaceLayer("BigWorld: Editor", () =>
		{
			Interface?.Draw(Main.spriteBatch, new GameTime());
			return true;
		}, InterfaceScaleType.UI));
		layers.Insert(index, new LegacyGameInterfaceLayer("BigWorld: Edited world", () =>
		{
			DrawWorld(Main.spriteBatch);
			return true;
		}, InterfaceScaleType.None));
	}

	/// <summary>In pixels of the screen</summary>
	public static void DrawWorld(SpriteBatch spriteBatch)
	{
		if (OnMap)
			EditorMap.Draw(spriteBatch, Camera, Zoom * 16, (int)Screen.X, (int)Screen.Y);
		if (Busy)
			return;
		if (OnMap && Zoom > 0.125f)
			DrawNPCs(spriteBatch);
		EditorTools.Draw(spriteBatch, MouseInWorld.ToTileCoordinates(), MouseInWorld, UI?.MouseOver() == false);
		EditorNet.Draw(spriteBatch);
	}

	private static void DrawNPCs(SpriteBatch spriteBatch)
	{
		Matrix view = View(out Vector2 position);
		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, view);
		foreach (NPC npc in Main.npc)
			if (npc.active)
				EditorSprites.NPC(spriteBatch, npc.type, npc.frame, npc.Bottom - position, npc.spriteDirection, Color.White);
		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
	}

	public static string MouseText
	{
		get
		{
			Point at = MouseInWorld.ToTileCoordinates();
			return $"{at.X}, {at.Y}   ×{Zoom / Main.ForcedMinimumZoom:0.##}";
		}
	}

	#endregion

	#region Generation steps

	/// <summary>
	/// The steps of a generation of this world, made like a new generation does (vanilla's and every mod's), without
	/// running them, or other mods' PreWorldGen (they reset their world data there)
	/// </summary>
	public static void LoadPasses()
	{
		bool lockBackground = Main.lockMenuBGChange, starGame = Main.starGame;
		UnifiedRandom rand = Main.rand;
		// The generation flags, as the world's (Big World removed vanilla's start of GenerateWorld setting them)
		WorldGen.tempRemixWorldGen = WorldGen.remixWorldGen = Main.remixWorld;
		WorldGen.tempTenthAnniversaryWorldGen = WorldGen.tenthAnniversaryWorldGen = Main.tenthAnniversaryWorld;
		WorldGen.drunkWorldGen = Main.drunkWorld;
		WorldGen.notTheBees = Main.notTheBeesWorld;
		WorldGen.noTrapsWorldGen = Main.noTrapsWorld;
		WorldGen.getGoodWorldGen = Main.getGoodWorld;
		WorldGen.dontStarveWorldGen = Main.dontStarveWorld;
		WorldGen.everythingWorldGen = Main.zenithWorld;
		Capturing = true;
		try
		{
			WorldGen.GenerateWorld(Main.ActiveWorldFileData.Seed, new GenerationProgress());
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Error("The generation steps could not be listed", exception);
			Main.NewText(exception.Message, Color.OrangeRed);
		}
		finally
		{
			Capturing = false;
			Main.lockMenuBGChange = lockBackground;
			Main.starGame = starGame;
			Main.rand = rand;
		}

		// The world's ores, not those the start of a generation sets
		GenVars.copper = WorldGen.SavedOreTiers.Copper;
		GenVars.iron = WorldGen.SavedOreTiers.Iron;
		GenVars.silver = WorldGen.SavedOreTiers.Silver;
		GenVars.gold = WorldGen.SavedOreTiers.Gold;
		if (Main.worldSurface > 0)
			LayersFromWorld();
		Applied.Clear();
	}

	/// <summary>
	/// Heights the Terrain step sets and most later steps use (0 at the start of a generation: they failed on an existing
	/// world). The surface range is measured; the cavern layer's is around it, like Terrain makes it
	/// </summary>
	private static void LayersFromWorld()
	{
		int low = (int)Main.worldSurface, high = 0;
		for (int x = 50; x < Main.maxTilesX - 50; x += 4)
		{
			int y = 20;
			while (y < Main.worldSurface && !(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]))
				y++;
			if (y >= Main.worldSurface)
				continue;
			low = Math.Min(low, y);
			high = Math.Max(high, y);
		}

		if (high <= low)
			(low, high) = ((int)Main.worldSurface - 100, (int)Main.worldSurface - 10);
		GenVars.worldSurfaceLow = low;
		GenVars.worldSurfaceHigh = high;
		GenVars.worldSurface = Main.worldSurface;
		GenVars.rockLayer = Main.rockLayer;
		GenVars.rockLayerLow = Math.Max(Main.worldSurface + 1, Main.rockLayer - 40);
		GenVars.rockLayerHigh = Main.rockLayer + 40;

		// Set by the Reset step: the dungeon is on the side opposite the jungle, where it already is if there is one
		int jungleLeft = 0, jungleRight = 0;
		long jungleX = 0;
		for (int x = 0; x < Main.maxTilesX; x += 8)
		for (int y = (int)GenVars.worldSurfaceLow; y < Main.worldSurface; y += 4)
			if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.JungleGrass)
			{
				jungleX += x;
				if (x < Main.maxTilesX / 2) jungleLeft++;
				else jungleRight++;
			}

		if (jungleLeft + jungleRight > 0)
			GenVars.jungleOriginX = (int)(jungleX / (jungleLeft + jungleRight));
		GenVars.dungeonSide = Main.dungeonX > 0 ? Main.dungeonX < Main.maxTilesX / 2 ? -1 : 1
			: jungleLeft + jungleRight > 0 ? jungleLeft > jungleRight ? 1 : -1
			: WorldGen.genRand.NextBool() ? 1 : -1;
		GenVars.dungeonLocation = Main.dungeonX > 0 ? Main.dungeonX
			: GenVars.dungeonSide == -1 ? WorldGen.genRand.Next((int)(Main.maxTilesX * 0.07), (int)(Main.maxTilesX * 0.2))
			: WorldGen.genRand.Next((int)(Main.maxTilesX * 0.8), (int)(Main.maxTilesX * 0.93));
	}

	private static readonly FieldInfo GeneratorField = typeof(WorldGen).GetField("_generator", Any)!;
	private static readonly FieldInfo PassesField = typeof(WorldGenerator).GetField("_passes", Any)!;

	private static void CaptureTasks()
	{
		object generator = GeneratorField.GetValue(null)!;
		List<GenPass> passes = (List<GenPass>)PassesField.GetValue(generator)!;
		double weight = 0;
		SystemLoader.ModifyWorldGenTasks(passes, ref weight);
		Passes = passes.ToList();
	}

	/// <summary>
	/// Runs a step on the world, out of the game loop. The game is in its menu meanwhile (nothing of the world is drawn or
	/// updated while it changes), which shows the editor's map: the step is seen working
	/// </summary>
	public static void Apply(GenPass pass)
	{
		if (Busy || !Alone())
			return;
		if (Simulating)
			Simulate();
		History.EndStroke();
		EditorTools.Reset();
		Progress = new GenerationProgress { TotalWeight = 1 };
		Status = pass.Name;
		Main.gameMenu = true;
		Main.menuMode = 888;
		Main.MenuUI.SetState(new EditorProgress());
		Running = Task.Run(() =>
		{
			WorldEntry? undo = null;
			try
			{
				Status = Language.GetTextValue("Mods.BigWorld.Editor.Saving");
				undo = WorldEntry.Before(pass);
				if (undo == null)
					Finish(Language.GetTextValue("Mods.BigWorld.Editor.NoUndo"));
				Status = pass.Name;
				Replacer.WorldgenReplace();
				WorldGen.gen = WorldGen.generatingWorld = WorldGen.noTileActions = true;
				WorldGenerator.CurrentGenerationProgress = Progress;
				Progress.Start(1);
				if (!PassGuard.TryApply(pass, Progress, GenVars.configuration.GetPassConfiguration(pass.Name)))
					Finish(Language.GetTextValue("Mods.BigWorld.Editor.Failed", pass.Name));
				else
					Applied[pass] = TimesApplied(pass) + 1;
				Progress.End();
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Error($"Editor: step {pass.Name} failed", exception);
				Finish(Language.GetTextValue("Mods.BigWorld.Editor.Failed", pass.Name) + " " + exception.Message);
			}
			finally
			{
				Replacer.WorldgenUnreplace();
				WorldGen.gen = WorldGen.generatingWorld = WorldGen.noTileActions = false;
				WorldGenerator.CurrentGenerationProgress = null;
				Status = Language.GetTextValue("Mods.BigWorld.Editor.Framing");
				try
				{
					// The generation does not frame terrain: what the step changed is framed (all, when it can't be undone)
					if (undo == null)
						WorldGen.EveryTileFrame();
					else
						undo.After(true);
				}
				catch (Exception exception)
				{
					BigWorldMod.Instance.Logger.Warn("Editor: framing failed", exception);
				}

				Main.QueueMainThreadAction(() =>
				{
					if (undo != null)
						History.Push(undo);
					Running = null;
					Main.gameMenu = false;
					Main.menuMode = 0;
					Main.refreshMap = true;
				});
			}
		});
	}

	private static void Finish(string message)
	{
		Main.QueueMainThreadAction(() => Main.NewText(message, Color.OrangeRed));
	}

	/// <summary>"Create in Editor": the new world only goes through the first step (Reset), and is edited</summary>
	private static void EmptyWorld(On_WorldGenerator.orig_GenerateWorld orig, WorldGenerator self, GenerationProgress progress)
	{
		if (CreateEmpty && !Capturing)
			((List<GenPass>)PassesField.GetValue(self)!).RemoveAll(pass => pass.Name != "Reset");
		orig(self, progress);
	}

	private static void EditCreated(On_WorldGen.orig_do_worldGenCallBack orig, object threadContext)
	{
		bool edit = CreateEmpty;
		try
		{
			orig(threadContext);
		}
		finally
		{
			CreateEmpty = false;
		}

		if (!edit || BigWorldMod.Instance.UIChanger.Aborting || Main.ActiveWorldFileData == null)
			return;
		WorldFileData data = Main.ActiveWorldFileData;
		Main.QueueMainThreadAction(() =>
		{
			if (!File.Exists(data.Path))
				return;
			Pending = true;
			data.SetAsActive();
			Main.menuMode = 10;
			WorldGen.playWorld();
		});
	}

	#endregion

	#region Menu buttons

	private static void EditButton(On_UIWorldListItem.orig_ctor orig, UIWorldListItem self, WorldFileData data,
		int orderInList, bool canBePlayed)
	{
		orig(self, data, orderInList, canBePlayed);
		if (!canBePlayed)
			return;
		UITextPanel<string> button = new(Language.GetTextValue("Mods.BigWorld.Editor.Edit"), 0.8f)
		{
			HAlign = 1f,
			VAlign = 1f,
			Left = { Pixels = -30 },
			Top = { Pixels = 2 },
			PaddingTop = 4,
			PaddingBottom = 4
		};
		button.OnMouseOver += (_, _) => button.BackgroundColor = new Color(73, 94, 171);
		button.OnMouseOut += (_, _) => button.BackgroundColor = new Color(63, 82, 151) * 0.7f;
		button.OnLeftClick += (_, _) =>
		{
			if (!data.IsValid)
				return;
			if (Main.menuMultiplayer)
			{
				// Hosted: the server edits it, and every player who joins
				EditorNet.HostEditing = true;
				typeof(UIWorldListItem).GetMethod("PlayGame", Any)!.Invoke(self, new object[] { new UIMouseEvent(self, Main.MouseScreen), self });
				return;
			}

			SoundEngine.PlaySound(SoundID.MenuOpen);
			Pending = true;
			data.SetAsActive();
			Main.clrInput();
			Main.menuMode = 10;
			WorldGen.playWorld();
		};
		self.Append(button);
	}

	private static void CreateButton(On_UIWorldCreation.orig_MakeBackAndCreatebuttons orig, UIWorldCreation self,
		UIElement container)
	{
		orig(self, container);
		// Back and Create go up to make room under them
		foreach (UIElement element in container.Children.OfType<UITextPanel<LocalizedText>>())
			if (element.VAlign == 1f && element.Top.Pixels == -45f)
				element.Top.Pixels = -45f - EditorUI.CreateRow;

		UITextPanel<string> button = new(Language.GetTextValue("Mods.BigWorld.Editor.Create"), 0.7f, true)
		{
			Width = { Percent = 1f },
			Height = { Pixels = 50 },
			VAlign = 1f,
			Top = { Pixels = -45f }
		};
		button.OnMouseOver += UIChanger.FadedMouseOver;
		button.OnMouseOut += (evt, _) =>
		{
			UIPanel panel = (UIPanel)evt.Target;
			panel.BackgroundColor = new Color(63, 82, 151) * 0.8f;
			panel.BorderColor = Color.Black;
		};
		button.OnLeftMouseDown += (evt, element) =>
		{
			CreateEmpty = true;
			typeof(UIWorldCreation).GetMethod("Click_NamingAndCreating", Any)!.Invoke(self, new object[] { evt, element });
		};
		container.Append(button);
	}

	#endregion
}

/// <summary>The player stays at the camera while editing (lighting, music, backgrounds): not drawn</summary>
public class EditorPlayer : ModPlayer
{
	public override void HideDrawLayers(PlayerDrawSet drawInfo)
	{
		if (WorldEditor.Active)
			foreach (PlayerDrawLayer layer in PlayerDrawLayerLoader.Layers)
				layer.Hide();
	}
}
