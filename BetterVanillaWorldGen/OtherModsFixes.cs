using Mono.Cecil;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>For the world generation of Remnants and The Depths, and a slowdown of NoxusBoss</summary>
public class OtherModsFixes : ModSystem
{
	private static readonly List<IDisposable> Hooks = new();
	private static readonly List<DetourInfo> Undone = new();

	public override void PostSetupContent()
	{
		// Its terrain and biomes first (IL), then the remaining edge (Hook, which calls the edited method)
		if (ModLoader.TryGetMod("Remnants", out Mod remnants))
			EditEdges(remnants);
		Add("Remnants", "Remnants.Content.World.Terrain", "ApplyPass", method => new Hook(method, FillEdges));
		Add("Remnants", "Remnants.Content.World.BiomeMap+BiomeMapPopulation", "ApplyPass",
			method => new ILHook(method, TallerCells));
		const string depths = "TheDepths.Worldgen.Generation.DepthsGen";
		Add("TheDepths", depths, "Generate", method => new ILHook(method, il => ScaleAll(il, 80, 160, 200, 220)));
		Add("TheDepths", depths, "SpecialGenerate", method => new ILHook(method, il => ScaleAll(il, 80, 160, 200, 220)));
		Add("TheDepths", depths, "AddHolesBetweenTunnels", method => new ILHook(method, il => ScaleAll(il, 14, 18)));
		Add("TheDepths", depths, "AddBaseTiles", method => new ILHook(method, NoLiquidMinusOne));
		Add("TheDepths", "TheDepths.Worldgen.TheDepthsWorldGen", "FinishDepthsRemix", method => new ILHook(method, NoLiquidMinusOne));
		Add("RoA", "RoA.Content.World.Generations.DullDaikatanaWorldGen", "DullDaikatanaGenerator",
			method => new ILHook(method, CountTries));
		Add("Remnants", "Remnants.Content.World.Ores", "OreVein", method => new ILHook(method, CacheSets));
		Add("Remnants", "Remnants.Content.World.SwordShrines", "ApplyPass", method => new ILHook(method, CountShrineTries));
		Add("Stellamod", "Stellamod.WorldG.StellaWorld", "SmoothenSurface", method => new Hook(method, SmoothIfAny));
		if (ModLoader.TryGetMod("Stellamod", out Mod stella))
			foreach (MethodBase method in Underworld.Find(stella.Code, (method, il) =>
				         method.DeclaringType?.Name == "StellaWorld" && il.AsSpan().IndexOf(new byte[] { 0x20, 0x80, 0x96, 0x98, 0 }) >= 0))
				Hooks.Add(new ILHook(method, FewerTries));
		Add("Stellamod", "Stellamod.WorldG.StellaWorld", "WorldGenStoneCastle", method => new ILHook(method, CastleElsewhere));
		Add("StarlightRiver", "StarlightRiver.Core.StarlightWorld", "PermafrostGen", method => new Hook(method, CountArenaTries));
		Add("StarlightRiver", "StarlightRiver.Helpers.WorldGenHelper", "IsRectangleSafe", method => new Hook(method, ArenaOverStructures));
		Add("StarlightRiver", "StarlightRiver.Core.StarlightWorld", "DungeonGen", method => new Hook(method, CageWithoutChain));
		Add("SpiritReforged", "SpiritReforged.SpiritReforgedMod", "Call", method => new Hook(method, OldSavannaCall));
		Add("StarlightRiver", "StarlightRiver.Core.StarlightWorld", "GenPillar", method => new Hook(method, PillarInWorld));
		Add("SpiritMod", "SpiritMod.World.BriarGeneration", "FindSurfaceAt", method => new Hook(method, BriarSurface));
		Add("SpiritMod", "SpiritMod.World.BriarGeneration", "GrowTreeCustom", method => new Hook(method, BriarTreeInWorld));
		Add("SOTS", "SOTS.WorldgenHelpers.AbandonedVillageWorldgenHelper", "FlattenEvilBiome", method => new Hook(method, FlattenFoundBiome));
		Add("SOTS", "SOTS.WorldgenHelpers.GemStructureWorldgenHelper", "PlaceAndGenerateAmber", method => new ILHook(method, AmberInTallWorlds));
		Add("ThoriumMod", "ThoriumMod.Tiles.BirdFeederGlobalItem", "On_WorldGen_KillTile_ShouldDropSeeds",
			method => new Hook(method, SeedsWithoutPlayers));
		Add("SOTS", "SOTS.Common.Systems.ImportantTilesWorld", "ResetTileLocations", method => new Hook(method, ScanSafely));
		Add("Remnants", "Remnants.Content.NPCs.RemNPC", "PostAI", method => new Hook(method, NPCInWorld));
		Add("Remnants", "Remnants.Content.NPCs.RemNPC", "DrawEffects", method => new Hook(method, NPCInWorldDraw));
		Add("Spooky", "Spooky.Core.SpookyWorld", "IsInSubworld", method => new Hook(method, SubworldOnceATick));
		Add("CalamityMod", "CalamityMod.Tiles.Furniture.TheMonumentTileEntity", "IsInArea", method =>
		{
			MonumentType = method.DeclaringType;
			return new Hook(method, MonumentsOnly);
		});
		if (ModLoader.TryGetMod("NoxusBoss", out Mod noxus) &&
		    noxus.Code.GetType("NoxusBoss.Core.World.TileDisabling.TileDisablingSystem")?.GetProperty("TilesAreUninteractable") is { } disabled &&
		    disabled.GetSetMethod() is { } setter)
		{
			TilesDisabled = disabled;
			AreTilesDisabled = disabled.GetGetMethod()?.CreateDelegate<Func<bool>>();
			Hooks.Add(new Hook(setter, (Action<bool> orig, bool value) =>
			{
				orig(value);
				SyncTileLookup();
			}));
		}
		On_WorldGen.Check3x2 += GuardCheck3x2;
		if (typeof(TileLoader).GetMethod(nameof(TileLoader.CheckModTile)) is { } checkModTile)
			Hooks.Add(new Hook(checkModTile, GuardCheckModTile));
	}

	private void Add(string mod, string type, string name, Func<MethodInfo, IDisposable> hook)
	{
		if (!ModLoader.TryGetMod(mod, out Mod other))
			return;
		MethodInfo? method = other.Code.GetType(type)?.GetMethod(name,
			BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
		try
		{
			if (method != null)
				Hooks.Add(hook(method));
			else
				Mod.Logger.Info($"{mod} changed, {type}.{name} is not edited");
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"{type}.{name} is not edited", exception);
		}
	}

	public override void Unload()
	{
		SyncTileLookup(true);
		TilesDisabled = null;
		AreTilesDisabled = null;
		On_WorldGen.Check3x2 -= GuardCheck3x2;
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Undone.Clear();
		Sets.Clear();
	}

	private delegate void ApplyPass(GenPass self, GenerationProgress progress, GameConfiguration configuration);

	/// <summary>
	/// Its terrain leaves the 40 columns at each end of the world like vanilla made them: pillars of dirt over its lower
	/// surface, hundreds of tiles tall in tall worlds
	/// </summary>
	private static void FillEdges(ApplyPass orig, GenPass self, GenerationProgress progress, GameConfiguration configuration)
	{
		orig(self, progress, configuration);
		int margin = TerrainEdge;
		int last = Main.maxTilesX - 1;
		for (int x = 0; x < margin; x++)
		for (int y = 0; y < Main.maxTilesY; y++)
		{
			Tile left = Main.tile[x, y], right = Main.tile[last - x, y];
			left.CopyFrom(Main.tile[2 * margin - x, y]);
			right.CopyFrom(Main.tile[last - 2 * margin + x, y]);
			// Liquid next to the edge makes the liquid code read tiles outside the world (ModLiquidLib failed on it)
			if (x < 10)
				left.LiquidAmount = right.LiquidAmount = 0;
		}
	}

	private const int Edge = 10;

	/// <summary>Every method of its world generation with "Main.maxTilesX - 40" in it</summary>
	private void EditEdges(Mod remnants)
	{
		FieldInfo width = typeof(Main).GetField(nameof(Main.maxTilesX))!;
		List<MethodBase> methods = Underworld.Find(remnants.Code, (method, il) =>
		{
			if (method.DeclaringType?.Namespace?.StartsWith("Remnants.Content.World") != true)
				return false;
			for (int i = 0; i + 8 <= il.Length; i++)
				if (il[i] == 0x7E && il[i + 5] == 0x1F && il[i + 6] == 40 && il[i + 7] == 0x59) // ldsfld, ldc.i4.s 40, sub
					try
					{
						if (method.Module.ResolveField(BitConverter.ToInt32(il, i + 1)) == width)
							return true;
					}
					catch
					{
						// Not a field token: the bytes were the middle of another instruction
					}

			return false;
		});
		int count = 0;
		List<string> names = new();
		foreach (MethodBase method in methods)
			try
			{
				int edited = 0;
				ILHook hook = new(method, il => edited = UseEdges(il));
				if (edited == 0)
				{
					hook.Dispose();
					continue;
				}

				Hooks.Add(hook);
				count++;
				names.Add($"{method.DeclaringType?.Name}.{method.Name}");
				if (method.DeclaringType?.Name == "Terrain")
					TerrainEdge = Edge;
			}
			catch (Exception exception)
			{
				Mod.Logger.Debug($"Remnants edges: {method.DeclaringType?.Name}.{method.Name} not edited: {exception.Message}");
			}

		Mod.Logger.Info($"Remnants edges: {count} methods go to {Edge} tiles from the edges instead of 40 ({string.Join(", ", names)})");
	}

	/// <summary>How far from the edges its terrain goes: 40 unless <see cref="UseEdges" /> could edit it</summary>
	private static int TerrainEdge = 40;

	/// <summary>
	/// It stops its terrain, biomes, grass and plants 40 tiles from both edges, where the game does not let players go: left
	/// empty, then filled with plain terrain, that space showed on the map. They go to 10 tiles from the edges instead
	/// (closer, liquids and framing read outside the world). Only the loops across the width: "Main.maxTilesX - 40" and the
	/// 40 their counter starts from.
	/// </summary>
	private static int UseEdges(ILContext il)
	{
		ILCursor cursor = new(il);
		List<VariableDefinition> counters = new();
		int edited = 0;
		while (cursor.TryGotoNext(i => i.MatchLdsfld(typeof(Main), nameof(Main.maxTilesX)), i => i.MatchLdcI4(40), i => i.MatchSub()))
		{
			if (cursor.Prev != null && cursor.Prev.MatchLdloc(out int counter))
				counters.Add(il.Body.Variables[counter]);
			cursor.Index++;
			cursor.Next!.OpCode = OpCodes.Ldc_I4;
			cursor.Next.Operand = Edge;
			edited++;
		}

		cursor.Index = 0;
		while (cursor.TryGotoNext(i => i.MatchLdcI4(40), i => i.MatchStloc(out int local) && counters.Contains(il.Body.Variables[local])))
		{
			cursor.Next!.OpCode = OpCodes.Ldc_I4;
			cursor.Next.Operand = Edge;
		}

		return edited;
	}

	/// <summary>The last 4 cells (of 50 tiles) of the height of its biome map are the underworld</summary>
	private static void TallerCells(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After,
			       i => i.Operand is MethodReference { Name: "get_Height" }, i => i.MatchLdcI4(out _), i => i.MatchSub()))
		{
			cursor.Index--;
			cursor.EmitDelegate((int cells) => cells + (Underworld.Depth - Underworld.VanillaDepth) / 50);
			cursor.Index++;
		}
	}

	private static void ScaleAll(ILContext il, params int[] sizes)
	{
		MethodInfo scale = typeof(Underworld).GetMethod(nameof(Underworld.Scale))!;
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(out int size) && Array.IndexOf(sizes, size) >= 0))
			cursor.EmitCall(scale);
	}

	/// <summary>
	/// The Depths clears liquids with <c>LiquidType = -1</c>, kept as 63, not a liquid: water or lava poured there later
	/// keeps that type and ModLiquidLib fails on it ("Settle Liquids Again"). Water instead.
	/// </summary>
	private static void NoLiquidMinusOne(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(i => i.MatchLdcI4(-1), i => i.Operand is MethodReference { Name: "set_LiquidType" }))
			cursor.Next!.OpCode = OpCodes.Ldc_I4_0;
	}

	private static int Tries;

	/// <summary>
	/// RoA's Dull Daikatana gives up after 10000 tries, but only counts those that found a wall of a hell building: with
	/// none in its area (Remnants, a taller underworld) it searched forever. Past a million tries each one fails, which its
	/// catch counts.
	/// </summary>
	private static void CountTries(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.EmitDelegate(() => { Tries = 0; });
		// The first tile read of each try is in its try block
		if (!cursor.TryGotoNext(MoveType.Before, i => i.Operand is MethodReference { Name: "GetTileSafely" }))
		{
			BigWorldMod.Instance.Logger.Info("RoA changed, its Dull Daikatana keeps its own limit");
			return;
		}

		cursor.EmitDelegate(() =>
		{
			if (++Tries > 1_000_000)
				throw new TimeoutException("Dull Daikatana: no place found");
		});
	}

	[ThreadStatic] private static int Check3x2Depth;
	[ThreadStatic] private static bool Check3x2Stopped;
	private static bool Check3x2Logged;

	/// <summary>
	/// An object (3x2, or a mod's) with a wrong frame is removed, then its neighbours are framed again, which checks it
	/// again. When it cannot be removed (a dresser with items in it), the two call each other until the game closes (stack
	/// overflow, seen with SpiritMod's "Sunken Surface" and Starlight River's "Vitric Desert"). The whole chain of checks is
	/// given up instead: the object stays as it is.
	/// </summary>
	private static void GuardCheck3x2(On_WorldGen.orig_Check3x2 orig, int i, int j, int type)
	{
		Guarded(() => orig(i, j, type), i, j, type);
	}

	private static void GuardCheckModTile(Action<int, int, int> orig, int i, int j, int type)
	{
		Guarded(() => orig(i, j, type), i, j, type);
	}

	private static void Guarded(Action check, int i, int j, int type)
	{
		if (Check3x2Stopped)
			return;
		if (Check3x2Depth > 32)
		{
			Check3x2Stopped = true;
			if (!Check3x2Logged)
				BigWorldMod.Instance.Logger.Warn($"Endless check of the object at {i}, {j} (tile {type}) stopped");
			Check3x2Logged = true;
			return;
		}

		Check3x2Depth++;
		try
		{
			check();
		}
		finally
		{
			if (--Check3x2Depth == 0)
				Check3x2Stopped = false;
		}
	}

	private static readonly Dictionary<(SetFactory, bool, string), bool[]> Sets = new();

	/// <summary>
	/// Remnants makes a new set of all tile types (thousands with mods) for each ore vein, which took most of its
	/// "Minerals" step. The set is only read: one per content.
	/// </summary>
	private static void CacheSets(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(i => i.Operand is MethodReference { Name: nameof(SetFactory.CreateBoolSet) } method &&
		                               method.Parameters.Count == 2 && method.Parameters[0].ParameterType.Name == "Boolean"))
		{
			cursor.Next!.OpCode = OpCodes.Call;
			cursor.Next.Operand = il.Import(typeof(OtherModsFixes).GetMethod(nameof(CachedSet), BindingFlags.Static | BindingFlags.NonPublic)!);
		}
	}

	private static bool[] CachedSet(SetFactory factory, bool value, int[] types)
	{
		(SetFactory, bool, string) key = (factory, value, string.Join(",", types));
		lock (Sets)
		{
			if (!Sets.TryGetValue(key, out bool[]? set))
				Sets[key] = set = factory.CreateBoolSet(value, types);
			return set;
		}
	}

	/// <summary>
	/// Starlight River hangs its cage at the dungeon entrance with a chain up to the first solid block. With nothing above
	/// (Remnants' dungeon), the chain went out of the world ("Starlight River Dungeon Cage": IndexOutOfRangeException).
	/// The cage stays, without its chain.
	/// </summary>
	private static void CageWithoutChain(GenMethod orig, ModSystem self, GenerationProgress progress, GameConfiguration configuration)
	{
		try
		{
			orig(self, progress, configuration);
		}
		catch (IndexOutOfRangeException)
		{
			int x = Main.dungeonX + (Main.dungeonX > Main.maxTilesX / 2 ? 38 : -38);
			if (x < 0 || x >= Main.maxTilesX)
				throw;
			for (int y = 0; y < Main.maxTilesY && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.Chain; y++)
				Main.tile[x, y].ClearTile();
			BigWorldMod.Instance.Logger.Info("Starlight River's dungeon cage has nothing above it to hang from: no chain");
		}
	}

	/// <summary>
	/// RoA asks Spirit Reforged for "GetSavannaArea", now "GetSavannaAreas" (a list): the answer was null, which RoA's
	/// dryad entrance does not expect. The first savanna, or none.
	/// </summary>
	private static object? OldSavannaCall(Func<Mod, object[], object?> orig, Mod self, object[] arguments)
	{
		if (arguments is not ["GetSavannaArea"])
			return orig(self, arguments);
		return orig(self, new object[] { "GetSavannaAreas" }) is List<Rectangle> { Count: > 0 } areas ? areas[0] : Rectangle.Empty;
	}

	/// <summary>
	/// Starlight River's vitric ruins check the floor and ceiling of a pillar in its middle only: a side without one placed
	/// tiles above the world ("Starlight River Vitric Desert": IndexOutOfRangeException). That pillar fails, it tries another.
	/// </summary>
	private static bool PillarInWorld(Func<int, int, bool> orig, int x, int y)
	{
		try
		{
			return orig(x, y);
		}
		catch (IndexOutOfRangeException)
		{
			return false;
		}
	}

	private static uint SubworldTick = uint.MaxValue;
	private static bool InSubworld;

	/// <summary>
	/// Spooky asks every loaded mod whether it is in a SubworldLibrary subworld (a Mod.Call per mod), several times per
	/// player and NPC spawn check each tick. The answer changes only when entering or leaving one: asked once a tick.
	/// </summary>
	private static bool SubworldOnceATick(Func<bool> orig)
	{
		if (SubworldTick != Main.GameUpdateCount)
		{
			InSubworld = orig();
			SubworldTick = Main.GameUpdateCount;
		}

		return InSubworld;
	}

	private static Type? MonumentType;
	private static uint MonumentTick = uint.MaxValue;
	private static bool AnyMonument;

	/// <summary>
	/// Calamity checks for its Monument near every town NPC every tick by going through all tile entities of the world.
	/// Without a Monument in the world (checked once a tick) the answer is no.
	/// </summary>
	private static bool MonumentsOnly(Func<Rectangle, bool> orig, Rectangle area)
	{
		if (MonumentTick != Main.GameUpdateCount)
		{
			AnyMonument = TileEntity.ByID.Values.Any(entity => entity.GetType() == MonumentType);
			MonumentTick = Main.GameUpdateCount;
		}

		return AnyMonument && orig(area);
	}

	/// <summary>
	/// Remnants checks the wall under every NPC without checking it is in the world: NPCs past an edge threw an
	/// IndexOutOfRangeException (caught by tModLoader at a high cost, a third of the updates in a test). Not for them.
	/// </summary>
	private static bool TileUnderInWorld(NPC npc) =>
		WorldGen.InWorld((int)(npc.Center.X / 16f), (int)((npc.position.Y + npc.height) / 16f));

	private static void NPCInWorld(Action<GlobalNPC, NPC> orig, GlobalNPC self, NPC npc)
	{
		if (TileUnderInWorld(npc))
			orig(self, npc);
	}

	private delegate void DrawEffectsOrig(GlobalNPC self, NPC npc, ref Color drawColor);

	private static void NPCInWorldDraw(DrawEffectsOrig orig, GlobalNPC self, NPC npc, ref Color drawColor)
	{
		if (TileUnderInWorld(npc))
			orig(self, npc, ref drawColor);
	}

	/// <summary>
	/// SpiritMod's briar looks up from the surface for empty tiles, without stopping at the top of the world: above it,
	/// GetTileSafely gives the tile at 0, 0, which never ended the search when it was not empty ("Briar" running forever).
	/// The same search, stopping at the top.
	/// </summary>
	private static int BriarSurface(Func<int, int, bool, int> orig, int x, int checkAmt, bool ignoreTrees)
	{
		int y = (int)Main.worldSurface, empty = 0;
		for (; y > 0; y--)
		{
			Tile tile = Framing.GetTileSafely(x, y);
			if (!tile.HasTile && tile.WallType == 0 || ignoreTrees && tile.TileType is TileID.LivingWood or TileID.LeafBlock or TileID.Trees)
			{
				if (++empty >= checkAmt)
					break;
			}
			else
			{
				empty = 0;
			}
		}

		return y + checkAmt;
	}

	/// <summary>A briar tree growing out of the world ("Briar Grass": IndexOutOfRangeException) is not grown</summary>
	private static bool BriarTreeInWorld(Func<int, int, int, int, bool> orig, int i, int y, int minHeight, int maxHeight)
	{
		try
		{
			return orig(i, y, minHeight, maxHeight);
		}
		catch (IndexOutOfRangeException)
		{
			return false;
		}
	}

	/// <summary>
	/// SOTS scans the whole world for its tiles on a thread of its own: when the world changes during the scan (another
	/// mod loading a world of its own), the error closed the game or the server.
	/// </summary>
	private static void ScanSafely(Action<object> orig, object state)
	{
		try
		{
			orig(state);
		}
		catch (Exception exception) when (exception is IndexOutOfRangeException or NullReferenceException)
		{
			BigWorldMod.Instance.Logger.Warn("SOTS's scan of important tiles failed (the world changed during it)", exception);
		}
	}

	private delegate bool SeedsHook(On_WorldGen.orig_KillTile_ShouldDropSeeds orig, int x, int y);

	/// <summary>
	/// Thorium's bird feeder reads the closest player when a tile breaks: on a server without players (one creating its
	/// world), that player has no mod data and it failed, a mod step or the whole generation (a mod breaking tiles after it).
	/// Without players, the game decides alone.
	/// </summary>
	private static bool SeedsWithoutPlayers(SeedsHook thorium, On_WorldGen.orig_KillTile_ShouldDropSeeds orig, int x, int y)
	{
		return Main.dedServ && !Main.player.Any(player => player is { active: true })
			? orig(x, y)
			: thorium(orig, x, y);
	}

	/// <summary>
	/// SOTS flattens the evil biome it found for its village: with none found (Remnants' evil biomes), -1 failed the whole
	/// "SOTS: Structures" step. Nothing is flattened, its other structures are made.
	/// </summary>
	private static void FlattenFoundBiome(Action<int> orig, int oneToFlatten)
	{
		if (oneToFlatten >= 0)
			orig(oneToFlatten);
	}

	/// <summary>
	/// SOTS looks for its amber vault in the 1600 first tiles of the ocean side, then moves the place until it is in the
	/// world: found nowhere (a taller world, deeper ocean), the height stays 0 and it moved forever ("SOTS: GemStructures").
	/// It looks in the same share of the height, and without a place there is no vault.
	/// </summary>
	private static void AmberInTallWorlds(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(1600)))
			cursor.EmitDelegate((int depth) => (int)((long)depth * Main.maxTilesY / 2400));

		cursor.Index = 0;
		int x = 0, y = 0;
		if (!cursor.TryGotoNext(i => i.MatchLdloc(out x), i => i.MatchLdloc(out y), i => i.MatchLdcI4(50),
			    i => i.Operand is MethodReference { Name: nameof(WorldGen.InWorld) }))
		{
			BigWorldMod.Instance.Logger.Info("SOTS changed, its amber vault is not checked");
			return;
		}

		Instruction condition = cursor.Next!;
		ILCursor start = new(il);
		if (!start.TryGotoNext(i => (i.OpCode == OpCodes.Br || i.OpCode == OpCodes.Br_S) && i.Operand == condition))
			return;
		ILLabel found = start.DefineLabel();
		start.Emit(OpCodes.Ldloc, il.Body.Variables[y]);
		start.EmitDelegate((int height) => height > 50);
		start.EmitBrtrue(found);
		start.EmitRet();
		start.MarkLabel(found);
	}

	[ThreadStatic] private static int ArenaTries;

	/// <summary>
	/// Starlight River fails the world ("Could not place a required structure: Auroracle Arena") after 100 random places in
	/// the tundra, which can all be on small structures (vanilla's cabins, traps, fishing spots...). After 50, these are
	/// ignored: its arena, needed for a boss, goes over them. Its other rules (dungeon, temple...) stay.
	/// </summary>
	private delegate void GenMethod(ModSystem self, GenerationProgress progress, GameConfiguration configuration);

	private static void CountArenaTries(GenMethod orig, ModSystem self, GenerationProgress progress, GameConfiguration configuration)
	{
		ArenaTries = 1;
		try
		{
			orig(self, progress, configuration);
		}
		finally
		{
			ArenaTries = 0;
		}
	}

	private static bool ArenaOverStructures(Func<Rectangle, Func<Tile, Point16, bool>?, bool, bool> orig, Rectangle area,
		Func<Tile, Point16, bool>? extraConstraints, bool extraConstraintsOnly)
	{
		if (orig(area, extraConstraints, extraConstraintsOnly))
			return true;
		if (ArenaTries == 0 || ++ArenaTries <= 50)
			return false;
		StructureMap structures = GenVars.structures;
		GenVars.structures = new StructureMap();
		try
		{
			if (!orig(area, extraConstraints, extraConstraintsOnly))
				return false;
		}
		finally
		{
			GenVars.structures = structures;
		}

		BigWorldMod.Instance.Logger.Info($"Auroracle Arena of Starlight River placed over small structures at {area}");
		return true;
	}

	private static int ShrineTries;

	/// <summary>
	/// Remnants looks for places for its sword shrines in the plains, forever when there is none left ("Enchanted Swords").
	/// Its loop ends after 100000 tries.
	/// </summary>
	private static void CountShrineTries(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.EmitDelegate(() => { ShrineTries = 0; });
		cursor.Index = il.Instrs.Count;
		// while (made < wanted)
		if (!cursor.TryGotoPrev(MoveType.Before, i => i.MatchBlt(out _)))
			throw new InvalidOperationException("no loop");
		cursor.EmitDelegate((int wanted) => ++ShrineTries > 100_000 ? 0 : wanted);
	}

	private static int CastleTries;
	private static Point CastlePlace;

	/// <summary>
	/// Stellamod only tries its Stone Castle at half the height of the world, at most 500 tiles from its center: with many
	/// mods all of that can be taken. Then it looks in the rest of the caverns, farther and farther.
	/// </summary>
	private static void CastleElsewhere(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.EmitDelegate(() => { CastleTries = 0; });
		if (!cursor.TryGotoNext(MoveType.After, i => i.Operand is MethodReference { Name: "Next", Parameters.Count: 2 }, i => i.MatchAdd()))
			throw new InvalidOperationException("no column");
		cursor.EmitDelegate((int x) =>
		{
			CastlePlace = new Point(x, Main.maxTilesY / 2);
			if (++CastleTries <= 5000)
				return x;
			const int width = 86, height = 51; // Its size. The place is its bottom left
			int distance = Math.Min(CastleTries / 10, Main.maxTilesX / 2 - 400);
			for (int i = 0; i < 100; i++)
			{
				Point place = new(Main.maxTilesX / 2 + WorldGen.genRand.Next(-distance, distance),
					WorldGen.genRand.Next((int)Main.rockLayer + height, Main.UnderworldLayer - 50));
				Rectangle area = new(place.X, place.Y - height, width, height);
				if (!GenVars.structures.CanPlace(area) || Bricks(area))
					continue;
				CastlePlace = place;
				break;
			}

			return CastlePlace.X;
		});
		if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld(typeof(Main), nameof(Main.maxTilesY)), i => i.MatchLdcI4(2), i => i.MatchDiv()))
			throw new InvalidOperationException("no row");
		cursor.EmitDelegate((int _) => CastlePlace.Y);
	}

	/// <summary>The dungeon or the temple: Stellamod looks for them in the wrong place (it adds the position twice)</summary>
	private static bool Bricks(Rectangle area)
	{
		for (int x = area.Left; x < area.Right; x++)
		for (int y = area.Top; y < area.Bottom; y++)
			if (Main.tile[x, y] is { HasTile: true } tile && (Main.tileDungeon[tile.TileType] || tile.TileType == TileID.LihzahrdBrick))
				return true;
		return false;
	}

	/// <summary>
	/// Stellamod tries 10 million random places for each of its structures: 20 minutes when there is none. A million.
	/// </summary>
	private static void FewerTries(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(i => i.MatchLdcI4(10_000_000)))
			cursor.Next!.Operand = 1_000_000;
	}

	private delegate void Smoothen(ModSystem self, int left, int right, int levels);

	/// <summary>
	/// Stellamod smooths the surface between the first and last snow block, and fails ("Smooth Ice") when there is none,
	/// as with Remnants
	/// </summary>
	private static void SmoothIfAny(Smoothen orig, ModSystem self, int left, int right, int levels)
	{
		if (right > left)
			orig(self, left, right, levels);
	}

	/// <summary>
	/// NoxusBoss hooks Framing.GetTileSafely, which some generation steps call billions of times, for what happens in its
	/// boss fights
	/// </summary>
	public static void WorldgenReplace()
	{
		// Not for the worlds generated from inside a world
		if (!Main.gameMenu)
			return;
		foreach (DetourInfo detour in TileLookupDetours())
		{
			if (!detour.IsApplied)
				continue;
			detour.Undo();
			Undone.Add(detour);
		}
	}

	/// <summary>
	/// NoxusBoss's hooks that only act while one of its fights makes tiles uninteractable: on Framing.GetTileSafely,
	/// WorldGen.SolidOrSlopedTile(Tile) and TileLoader.TileFrame, each called for every tile drawn, framed or generated
	/// </summary>
	private static IEnumerable<DetourInfo> TileLookupDetours()
	{
		(MethodInfo? method, string? entry)[] targets =
		{
			(typeof(Framing).GetMethod(nameof(Framing.GetTileSafely), new[] { typeof(int), typeof(int) }), null),
			(typeof(WorldGen).GetMethod(nameof(WorldGen.SolidOrSlopedTile), new[] { typeof(Tile) }), "DisableSlopeCollision_NonCollisionMethod"),
			(typeof(TileLoader).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
				.FirstOrDefault(m => m.Name == nameof(TileLoader.TileFrame) && m.GetParameters().Length == 5), "DisableAllTileFraming")
		};
		foreach ((MethodInfo? method, string? entry) in targets)
		{
			if (method == null)
				continue;
			foreach (DetourInfo detour in DetourManager.GetDetourInfo(method).Detours.ToArray())
				if (detour.Entry.DeclaringType?.Assembly.GetName().Name == "NoxusBoss" &&
				    (entry == null || detour.Entry.Name.StartsWith(entry)))
					yield return detour;
		}
	}

	public static void WorldgenUnreplace()
	{
		foreach (DetourInfo detour in Undone)
			detour.Apply();
		Undone.Clear();
	}

	/// <summary>When the generation failed</summary>
	public override void OnWorldLoad()
	{
		SubworldTick = MonumentTick = uint.MaxValue;
		WorldgenUnreplace();
		SyncTileLookup();
		// Its last scan of the world left is used in the next one: positions out of a smaller world closed the game
		if (ModLoader.TryGetMod("Nitrate", out Mod nitrate))
			nitrate.Code.GetType("Nitrate.Optimizations.SceneMetricsParallelismSystem")
				?.GetField("loadedMetrics", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, null);
	}

	public override void OnWorldUnload()
	{
		SyncTileLookup(true);
	}

	private static PropertyInfo? TilesDisabled;
	private static Func<bool>? AreTilesDisabled;
	private static bool LookupWanted = true;

	/// <summary>Also checked every tick: a setter inlined in NoxusBoss would not go through the hook</summary>
	public override void PostUpdateEverything()
	{
		if (AreTilesDisabled != null && AreTilesDisabled() != LookupWanted)
			SyncTileLookup();
	}

	/// <summary>
	/// NoxusBoss's tile hooks (see <see cref="TileLookupDetours" />) only matter while one of its fights makes tiles
	/// uninteractable, but cost every call (several per tile drawn, 3% of drawing with many mods): they are on only then.
	/// </summary>
	private static void SyncTileLookup(bool restore = false)
	{
		if (TilesDisabled == null || Main.gameMenu && !restore)
			return;
		bool wanted = restore || TilesDisabled.GetValue(null) is true;
		LookupWanted = wanted;
		foreach (DetourInfo detour in TileLookupDetours())
		{
			if (detour.IsApplied == wanted)
				continue;
			if (wanted)
				detour.Apply();
			else
				detour.Undo();
		}
	}
}
