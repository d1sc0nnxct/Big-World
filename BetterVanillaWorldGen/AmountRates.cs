namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// "Amounts" in the overhauled worldgen configuration: multipliers (1 = vanilla) for how many ores, life crystals,
/// statues, traps, chests, pots, gems... generate, and how much ore smashing an altar gives.
/// <para />
/// The vanilla passes are edited, not replaced, so other mods' hooks on them keep working:
/// <list type="bullet">
/// <item>Life Crystals, Statues, Buried Chests, Pots, Gem Caves and Traps already multiply their amount by
/// <c>Main.starGameMath</c> when the Zenith star game is on: that spot now also applies the rate.</item>
/// <item>Shinies (ores), Surface Chests, Water Chests and Gems In Ice Biome: their density constants are multiplied.</item>
/// <item>Caves, blocks, places, plants: the density constants, or the Main.maxTilesX / constant, of their passes.</item>
/// <item>Random Gems: its loops' Main.maxTilesX bound is multiplied.</item>
/// <item>Chlorophyte (in hardmode): WorldGen.Chlorophyte's local density caps (40 within 35 tiles, 130 within 85) are
/// multiplied, so it grows to a higher or lower density.</item>
/// </list>
/// With every rate at 1, generation is unchanged.
/// </summary>
public class AmountRates : ModSystem
{
	private static readonly string[] Keys =
		{ "Ores", "LifeCrystals", "Statues", "Traps", "Pots", "BuriedChests", "SurfaceChests", "WaterChests", "GemCaves", "Gems", "ExposedGems", "AltarOres", "Chlorophyte",
		"SmallHoles", "DirtLayerCaves", "RockLayerCaves", "SurfaceCaves", "Tunnels", "MountainCaves", "SpiderCaves", "CaveWalls",
		"RocksInDirt", "DirtInRocks", "Clay", "SandPatches", "Mud", "Silt", "Hives", "Lakes",
		"Oases", "LivingTrees", "Altars", "Hellforges", "Webs", "Piles", "Trees", "Sunflowers",
		"Flowers", "Mushrooms", "Herbs" };

	/// <summary>Rates used in game (not during generation): saved with the world</summary>
	private static readonly string[] InGameKeys = { "AltarOres", "Chlorophyte" };

	private static readonly Dictionary<string, string> StarGamePasses = new()
	{
		["Life Crystals"] = "LifeCrystals", ["Statues"] = "Statues", ["Buried Chests"] = "BuriedChests",
		["Pots"] = "Pots", ["Gem Caves"] = "GemCaves", ["Traps"] = "Traps"
	};

	/// <summary>Pass, rate, and which double constants of the pass are the amount</summary>
	private static readonly (string pass, string key, Func<double, bool> isAmount)[] DensityPasses =
	{
		("Shinies", "Ores", c => c > 0 && c < 0.001),
		("Surface Chests", "SurfaceChests", c => c == 0.005),
		("Water Chests", "WaterChests", c => c == 9.0),
		("Gems In Ice Biome", "ExposedGems", c => c == 0.25),
		("Small Holes", "SmallHoles", c => c is 0.0015),
		("Dirt Layer Caves", "DirtLayerCaves", c => c is 3E-05),
		("Rock Layer Caves", "RockLayerCaves", c => c is 0.00013),
		("Surface Caves", "SurfaceCaves", c => c is 0.002 or 0.0007 or 0.0003 or 0.0004 or 5.0),
		("Tunnels", "Tunnels", c => c is 0.0015),
		("Mount Caves", "MountainCaves", c => c is 0.001),
		("Spider Caves", "SpiderCaves", c => c is 0.005),
		("Cave Walls", "CaveWalls", c => c is 0.04 or 0.02),
		("Rocks In Dirt", "RocksInDirt", c => c is 0.00015 or 0.0002 or 0.0045),
		("Dirt In Rocks", "DirtInRocks", c => c is 0.005),
		("Clay", "Clay", c => c is 2E-05 or 7E-05 or 5E-05),
		("Sand Patches", "SandPatches", c => c is 0.013),
		("Dirt To Mud", "Mud", c => c is 0.001),
		("Silt", "Silt", c => c is 0.0001 or 0.0005),
		("Hives", "Hives", c => c is 5.0 or 8.0),
		("Lakes", "Lakes", c => c is 3.0 or 6.0),
		("Living Trees", "LivingTrees", c => c is 2.0 or 3.0),
		("Altars", "Altars", c => c is 3.3E-06),
		("Webs", "Webs", c => c is 0.0006),
		("Piles", "Piles", c => c is 0.06 or 0.01 or 0.003 or 0.0035 or 0.6 or 0.02 or 0.15),
		("Planting Trees", "Trees", c => c is 0.003),
		("Sunflowers", "Sunflowers", c => c is 0.002),
		("Flowers", "Flowers", c => c is 0.004),
		("Mushrooms", "Mushrooms", c => c is 0.002),
		("Herbs", "Herbs", c => c is 1.7)
	};

	/// <summary>Passes whose loops run Main.maxTilesX times: the loop bound is multiplied</summary>
	private static readonly Dictionary<string, string> LoopBoundPasses = new() { ["Random Gems"] = "ExposedGems" };

	/// <summary>Passes whose amount is Main.maxTilesX divided by a constant</summary>
	private static readonly Dictionary<string, (string key, int divisor)> DivisorPasses = new()
	{
		["Oasis"] = ("Oases", 2100), ["Hellforge"] = ("Hellforges", 200)
	};

	/// <summary>Groups of the overhauled worldgen configuration</summary>
	private static readonly string[] Groups = { "Amounts", "Caves", "Blocks", "Places", "Plants" };

	private static readonly double[] Rates = Keys.Select(_ => 1.0).ToArray();
	private static readonly HashSet<MethodBase> Edited = new();
	private static readonly List<ILHook> Hooks = new();

	public static double Rate(string key)
	{
		return Rates[Array.IndexOf(Keys, key)];
	}

	public static double Rate(int id)
	{
		return Rates[id];
	}

	/// <summary>Replaces <c>Main.starGame</c> in front of the amount multiplication</summary>
	public static bool ScaleAmount(int id)
	{
		return Main.starGame || Rates[id] != 1;
	}

	/// <summary>Replaces <c>Main.starGameMath(value)</c> in the amount multiplication</summary>
	public static double AmountMultiplier(double value, int id)
	{
		return (Main.starGame ? Main.starGameMath(value) : 1) * Rates[id];
	}

	public override void PreWorldGen()
	{
		for (int i = 0; i < Keys.Length; i++)
			Rates[i] = ReadRate(Keys[i]);
	}

	private static double ReadRate(string key)
	{
		try
		{
			// Presets saved before a setting existed do not have it
			foreach (string group in Groups)
				if (OverhauledWorldGenConfigurator.Root?[group]?[key] is JValue value)
					return Math.Max(0, value.Value<double>());
		}
		catch (Exception)
		{
			// Not a number: vanilla amount
		}

		return 1;
	}

	public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
	{
		foreach (GenPass pass in tasks)
		{
			// Vanilla adds one to these amounts, after the multiplication
			if (pass.Name is "Hives" && Rate("Hives") == 0 || pass.Name is "Oasis" && Rate("Oases") == 0 ||
			    pass.Name is "Living Trees" && Rate("LivingTrees") == 0)
				pass.Disable();

			if (pass is not PassLegacy || !ModCompatibility.IsVanillaPass(pass) ||
			    ModCompatibility.PassMethod(pass) is not { } method || Edited.Contains(method))
				continue;
			if (StarGamePasses.TryGetValue(pass.Name, out string? key))
			{
				int id = Array.IndexOf(Keys, key);
				Edit(method, il => ScaleStarGameAmounts(il, id), pass.Name);
			}
			else if (Array.FindIndex(DensityPasses, p => p.pass == pass.Name) is var index and >= 0)
			{
				(_, string densityKey, Func<double, bool> isAmount) = DensityPasses[index];
				int id = Array.IndexOf(Keys, densityKey);
				Edit(method, il => ScaleDensities(il, id, isAmount), pass.Name);
				if (pass.Name == "Mount Caves")
					Edit(method, il => new ILCursor(il).EmitDelegate(MakeRoomForMountains), pass.Name);
			}
			else if (DivisorPasses.TryGetValue(pass.Name, out (string key, int divisor) divided))
			{
				int id = Array.IndexOf(Keys, divided.key);
				Edit(method, il => ScaleDivisions(il, id, divided.divisor), pass.Name);
			}
			else if (LoopBoundPasses.TryGetValue(pass.Name, out string? loopKey))
			{
				int id = Array.IndexOf(Keys, loopKey);
				Edit(method, il => ScaleLoopBounds(il, id), pass.Name);
			}
		}
	}

	public override void Load()
	{
		if (typeof(WorldGen).GetMethod(nameof(WorldGen.Chlorophyte)) is { } chlorophyte)
			Edit(chlorophyte, il => ScaleChlorophyteCaps(il, Array.IndexOf(Keys, "Chlorophyte")), "Chlorophyte");
	}

	/// <summary>
	/// Converts the int on the stack: (int)(value * rate)
	/// </summary>
	private static void EmitScaleInt(ILCursor cursor, int id)
	{
		cursor.EmitConvR8();
		cursor.EmitLdcI4(id);
		cursor.EmitCall(typeof(AmountRates).GetMethod(nameof(Rate), new[] { typeof(int) })!);
		cursor.EmitMul();
		cursor.EmitConvI4();
	}

	private static void ScaleDivisions(ILContext il, int id, int divisor)
	{
		ILCursor cursor = new(il);
		int count = 0;
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)),
			       i => i.MatchLdcI4(divisor), i => i.MatchDiv()))
		{
			EmitScaleInt(cursor, id);
			count++;
		}

		Report(il, count);
	}

	/// <summary>Vanilla has room for 30 mountains, and does not check it</summary>
	private static void MakeRoomForMountains()
	{
		int count = (int)(Main.maxTilesX * 0.0015 * Rate("MountainCaves")) + 1; // Half more in remix worlds
		if (count <= GenVars.mCaveX.Length)
			return;
		Array.Resize(ref GenVars.mCaveX, count);
		Array.Resize(ref GenVars.mCaveY, count);
	}

	private static void ScaleLoopBounds(ILContext il, int id)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)),
			       i => i.OpCode.FlowControl == FlowControl.Cond_Branch))
		{
			cursor.Index--; // between the bound and the comparison
			EmitScaleInt(cursor, id);
			cursor.Index++;
		}
	}

	private static void ScaleChlorophyteCaps(ILContext il, int id)
	{
		ILCursor cursor = new(il);
		foreach (int cap in new[] { 40, 130 })
		{
			if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(cap)))
			{
				BigWorldMod.Instance.Logger.Warn("Amounts: WorldGen.Chlorophyte changed, chlorophyte keeps its vanilla amount");
				return;
			}

			EmitScaleInt(cursor, id);
		}
	}

	private void Edit(MethodBase method, ILContext.Manipulator manipulator, string name)
	{
		Edited.Add(method);
		try
		{
			Hooks.Add(new ILHook(method, manipulator));
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"Amounts: \"{name}\" keeps its vanilla amount: {exception.Message}");
		}
	}

	private static void ScaleStarGameAmounts(ILContext il, int id)
	{
		MethodInfo starGameMath = typeof(Main).GetMethod(nameof(Main.starGameMath))!;
		ILCursor cursor = new(il);
		int count = 0;
		while (cursor.TryGotoNext(MoveType.Before, i => i.MatchCall(starGameMath)))
		{
			Instruction math = cursor.Next!;
			// The "if (Main.starGame)" guarding it, a few instructions before
			ILCursor guard = new(il) { Next = math };
			if (!guard.TryGotoPrev(MoveType.Before, i => i.MatchLdsfld<Main>(nameof(Main.starGame))) ||
			    math.Offset - guard.Next!.Offset > 40)
			{
				cursor.Index++;
				continue;
			}

			// Changed in place (not removed): the instruction may be a branch target
			guard.Next!.OpCode = OpCodes.Ldc_I4;
			guard.Next.Operand = id;
			guard.Index++;
			guard.EmitCall(typeof(AmountRates).GetMethod(nameof(ScaleAmount))!);

			cursor.Goto(math);
			cursor.EmitLdcI4(id);
			math.Operand = il.Import(typeof(AmountRates).GetMethod(nameof(AmountMultiplier))!);
			cursor.Goto(math, MoveType.After);
			count++;
		}

		if (count == 0)
			BigWorldMod.Instance.Logger.Warn($"Amounts: no amount found in {il.Method.Name}, it keeps its vanilla amount");
	}

	private static void ScaleDensities(ILContext il, int id, Func<double, bool> isAmount)
	{
		ILCursor cursor = new(il);
		MethodInfo rate = typeof(AmountRates).GetMethod(nameof(Rate), new[] { typeof(int) })!;
		int count = 0;
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcR8(out double value) && isAmount(value)))
		{
			cursor.EmitLdcI4(id);
			cursor.EmitCall(rate);
			cursor.EmitMul();
			count++;
		}

		Report(il, count);
	}

	private static void Report(ILContext il, int count)
	{
		if (count == 0)
			BigWorldMod.Instance.Logger.Warn($"Amounts: no amount found in {il.Method.Name}, it keeps its vanilla amount");
	}

	public override void SaveWorldData(TagCompound tag)
	{
		foreach (string key in InGameKeys)
			if (Rate(key) != 1)
				tag[key + "Rate"] = Rate(key);
	}

	public override void LoadWorldData(TagCompound tag)
	{
		foreach (string key in InGameKeys)
			Rates[Array.IndexOf(Keys, key)] = tag.TryGet(key + "Rate", out double rate) ? rate : 1;
	}

	/// <inheritdoc cref="Underworld.ClearWorld" />
	public override void ClearWorld()
	{
		Array.Fill(Rates, 1.0);
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Edited.Clear();
	}
}
