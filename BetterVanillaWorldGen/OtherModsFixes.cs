using Mono.Cecil;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>For the world generation of Remnants and The Depths, and a slowdown of NoxusBoss</summary>
public class OtherModsFixes : ModSystem
{
	private static readonly List<IDisposable> Hooks = new();
	private static readonly List<DetourInfo> Undone = new();

	public override void PostSetupContent()
	{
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
		Add("Stellamod", "Stellamod.WorldG.StellaWorld", "SmoothenSurface", method => new Hook(method, SmoothIfAny));
		Add("StarlightRiver", "StarlightRiver.Core.StarlightWorld", "PermafrostGen", method => new Hook(method, CountArenaTries));
		Add("StarlightRiver", "StarlightRiver.Helpers.WorldGenHelper", "IsRectangleSafe", method => new Hook(method, ArenaOverStructures));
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
		const int margin = 40;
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
		MethodInfo? method = typeof(Framing).GetMethod(nameof(Framing.GetTileSafely), new[] { typeof(int), typeof(int) });
		// Not for the worlds generated from inside a world
		if (!Main.gameMenu || method == null)
			return;
		foreach (DetourInfo detour in DetourManager.GetDetourInfo(method).Detours.ToArray())
		{
			if (detour.Entry.DeclaringType?.Assembly.GetName().Name != "NoxusBoss" || !detour.IsApplied)
				continue;
			detour.Undo();
			Undone.Add(detour);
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
		WorldgenUnreplace();
	}
}
