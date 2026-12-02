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
/// <item>Random Gems: its loops' Main.maxTilesX bound is multiplied.</item>
/// <item>Chlorophyte (in hardmode): WorldGen.Chlorophyte's local density caps (40 within 35 tiles, 130 within 85) are
/// multiplied, so it grows to a higher or lower density.</item>
/// </list>
/// With every rate at 1, generation is unchanged.
/// </summary>
public class AmountRates : ModSystem
{
	private static readonly string[] Keys =
		{ "Ores", "LifeCrystals", "Statues", "Traps", "Pots", "BuriedChests", "SurfaceChests", "WaterChests", "GemCaves", "Gems", "ExposedGems", "AltarOres", "Chlorophyte" };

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
		("Gems In Ice Biome", "ExposedGems", c => c == 0.25)
	};

	/// <summary>Passes whose loops run Main.maxTilesX times: the loop bound is multiplied</summary>
	private static readonly Dictionary<string, string> LoopBoundPasses = new() { ["Random Gems"] = "ExposedGems" };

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
			// Presets saved before this setting existed have no "Amounts" section
			if (OverhauledWorldGenConfigurator.Root?["Amounts"]?[key] is JValue value)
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
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcR8(out double value) && isAmount(value)))
		{
			cursor.EmitLdcI4(id);
			cursor.EmitCall(rate);
			cursor.EmitMul();
		}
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

	public override void OnWorldUnload()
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
