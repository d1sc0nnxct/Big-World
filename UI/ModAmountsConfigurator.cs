namespace BigWorld.UI;

/// <summary>
/// Amounts of the structures and biomes of other mods, like the vanilla ones: each is a multiplier of a number written in
/// the mod's code (1 = unchanged, 0 = none). Saved in ModConfigs/BigWorld_ModAmounts.json.
/// </summary>
public class ModAmountsConfigurator : SettingsScreen
{
	private static string FilePath => Path.Combine(Main.SavePath, "ModConfigs", "BigWorld_ModAmounts.json");

	private static JObject? Settings;

	public ModAmountsConfigurator() : base("ModAmountsTitle")
	{
		Add(new UIText(Text("ModAmountsHelp"))
			{ Width = new StyleDimension(0f, 1f), Height = new StyleDimension(60f, 0f), IsWrapped = true });
		JObject settings = Load();
		foreach (IGrouping<string, ModAmounts.Option> mod in ModAmounts.Options.GroupBy(option => option.Mod))
		{
			if (!ModLoader.TryGetMod(mod.Key, out Mod other))
				continue;
			AddSection(other.DisplayNameClean);
			if (settings[mod.Key] is not JObject values)
				settings[mod.Key] = values = new JObject();
			foreach (ModAmounts.Option option in mod)
			{
				if (values[option.Key] is not JValue value)
					values[option.Key] = value = new JValue(1.0);
				Add(new JsonNumberTextBox<double>(value, 0, 5, null));
			}
		}
	}

	public static JObject Load()
	{
		if (Settings != null)
			return Settings;
		try
		{
			Settings = File.Exists(FilePath) ? JObject.Parse(File.ReadAllText(FilePath)) : new JObject();
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Could not read the amounts of other mods", exception);
			Settings = new JObject();
		}

		return Settings;
	}

	private static void Save()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(FilePath, Load().ToString());
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Could not save the amounts of other mods", exception);
		}
	}

	protected override void Back()
	{
		Save();
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	protected override void Reset()
	{
		Settings = new JObject();
		Save();
		Main.MenuUI.SetState(new ModAmountsConfigurator());
	}
}

/// <summary>Edits, in the code of other mods, the numbers behind <see cref="ModAmountsConfigurator" /></summary>
public class ModAmounts : ModSystem
{
	/// <param name="Divisor">The amount is something divided by the number (Main.maxTilesX / 2100): it is divided instead</param>
	public record Option(string Mod, string Key, string Type, string Method, int Number, bool Divisor = false);

	public static readonly Option[] Options =
	{
		new("CalamityMod", "Grass sky planetoids", "CalamityMod.World.Planets.Planetoid", "GenerateAllBasePlanetoids", 750, true),
		new("CalamityMod", "Life crystal (heart) planetoids", "CalamityMod.World.Planets.Planetoid", "GenerateAllBasePlanetoids", 1500, true),
		new("CalamityMod", "Mud sky planetoids", "CalamityMod.World.Planets.Planetoid", "GenerateAllBasePlanetoids", 1000, true),
		new("CalamityMod", "Luminite planetoids (post-Moon Lord)", "CalamityMod.World.Planets.LuminitePlanet", "GenerateLuminitePlanetoids", 1200, true),
		new("InfernumMode", "Hidden egg sword shrines", "InfernumMode.Content.WorldGeneration.EggShrineGeneration", "Generate", 8),
		new("CatalystMod", "Metanova ore galaxies (post-Astrageldon)", "CatalystMod.Common.World.MetanovaGenerator", "Generate", 200, true),
		new("CalamityFables", "Corruption vanity trees", "CalamityFables.Core.FablesWorld", "GenerateExtraVanityTrees", 60, true),
		new("CalamityFables", "Crimson vanity trees", "CalamityFables.Core.FablesWorld", "GenerateExtraVanityTrees", 62, true),
		new("CalamityFables", "Snow/ice vanity trees", "CalamityFables.Core.FablesWorld", "GenerateExtraVanityTrees", 18, true),
		new("NoxusBoss", "Solyn statues hidden in chests", "NoxusBoss.Core.World.WorldGeneration.XenqiterthralyensyrPlacer", "AddXenqiterthralyensyrAndStatueToChests", 8),
		new("StarlightRiver", "Ankh chests (desert)", "StarlightRiver.Core.StarlightWorld", "AnkhChestPass", 5),
		new("StarlightRiver", "Desert archaeology artifacts", "StarlightRiver.Core.StarlightWorld", "PlaceDesertArtifacts", 12, true),
		new("StarlightRiver", "Underground archaeology artifacts", "StarlightRiver.Core.StarlightWorld", "PlaceUndergroundArtifacts", 7, true),
		new("StarlightRiver", "Jungle archaeology artifacts", "StarlightRiver.Core.StarlightWorld", "PlaceJungleArtifacts", 16, true),
		new("StarlightRiver", "Snow archaeology artifacts", "StarlightRiver.Core.StarlightWorld", "PlaceSnowArtifacts", 24, true),
		new("StarlightRiver", "Ocean archaeology artifacts", "StarlightRiver.Core.StarlightWorld", "PlaceOceanArtifacts", 5),
		new("SOTS", "Vibrant geodes", "SOTS.SOTSWorld", "GenSOTSGeodes", 120),
		new("SOTS", "Evostone patches (mushroom biome)", "SOTS.WorldgenHelpers.SOTSWorldgenHelper", "GenerateEvostoneInMushroomBiome", 13, true),
		new("Stellamod", "Gintze sky houses (large)", "Stellamod.WorldG.StellaWorld", "WorldGenBig", 5),
		new("Stellamod", "Virulent biome pits", "Stellamod.WorldG.StellaWorld", "WorldGenVirulent", 20),
		new("Stellamod", "Cinderspark patches (underworld)", "Stellamod.WorldG.StellaWorld", "WorldGenCinderspark", 20000),
		new("WombatQOL", "Underworld hanging cages", "WombatQOL.HellCages", "ApplyPass", 100, true),
		new("WombatQOL", "Dungeon hanging chains", "WombatQOL.DungeonChains", "ApplyPass", 105, true),
		new("SpiritMod", "Asteroid field density (small asteroids)", "SpiritMod.World.SpiritGenPasses", "PlaceAsteroids", 33),
		new("SpiritReforged", "Pottery structures", "SpiritReforged.Common.WorldGeneration.Micropasses.Passes.PotteryStructureMicropass", "Run", 4200, true),
		new("SpiritReforged", "Butterfly shrines", "SpiritReforged.Common.WorldGeneration.Micropasses.Passes.ButterflyMicropass", "Run", 4200, true),
		new("SpiritReforged", "Abandoned ore carts in caves", "SpiritReforged.Common.WorldGeneration.Micropasses.Passes.CaveDecorMicropass", "Run", 17),
		new("SpiritReforged", "Enchanted mirrors", "SpiritReforged.Common.WorldGeneration.Micropasses.Passes.CaveDecorMicropass", "Run", 10),
		new("SpiritReforged", "Desert ruins around the ziggurat", "SpiritReforged.Common.WorldGeneration.Micropasses.Passes.Ziggurat.ZigguratMicropass", "Run", 3),
		new("RoA", "Backwoods loot rooms", "RoA.Content.World.Generations.BackwoodsBiomePass", "BackwoodsLootRooms", 5),
		new("Remnants", "Enchanted sword shrines", "Remnants.Content.World.SwordShrines", "ApplyPass", 4200, true),
		new("Remnants", "Lava moss patches", "Remnants.Content.World.Grass", "ApplyPass", 100000, true),
		new("Remnants", "Cavern moss patches", "Remnants.Content.World.Grass", "ApplyPass", 40000, true),
		new("Remnants", "Oasis palm trees", "Remnants.Content.World.SpecialTrees", "ApplyPass", 8),
		new("Verdant", "Mysteria trees (hardmode)", "Verdant.World.HardmodeGen", "GenerateMysteria", 4),
	};

	private static readonly List<ILHook> Hooks = new();

	public override void PostSetupContent()
	{
		for (int index = 0; index < Options.Length; index++)
		{
			Option option = Options[index];
			if (!ModLoader.TryGetMod(option.Mod, out Mod other))
				continue;
			// Every method of that name: some have overloads, the number is only in one
			MethodInfo[] methods = other.Code.GetType(option.Type)?.GetMethods(BindingFlags.Static | BindingFlags.Instance |
				BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => m.Name == option.Method).ToArray() ?? Array.Empty<MethodInfo>();
			int which = index, found = 0;
			foreach (MethodInfo method in methods)
				try
				{
					Hooks.Add(new ILHook(method, il =>
					{
						ILCursor cursor = new(il);
						while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(option.Number)))
						{
							cursor.EmitLdcI4(which);
							cursor.EmitCall(typeof(ModAmounts).GetMethod(nameof(Amount), BindingFlags.Static | BindingFlags.NonPublic)!);
							found++;
						}
					}));
				}
				catch (Exception exception)
				{
					Mod.Logger.Warn($"The amount \"{option.Key}\" of {option.Mod} cannot be set", exception);
				}

			if (found == 0)
				Mod.Logger.Info($"{option.Mod} changed, its amount \"{option.Key}\" cannot be set");
		}
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	private static int Amount(int number, int index)
	{
		Option option = Options[index];
		if (ModAmountsConfigurator.Load()[option.Mod]?[option.Key] is not JValue { Value: not null } value)
			return number;
		double multiplier = Math.Clamp(value.ToObject<double>(), 0, 5);
		if (multiplier == 1)
			return number;
		if (option.Divisor)
			return multiplier == 0 ? int.MaxValue : Math.Max(1, (int)Math.Round(number / multiplier));
		return (int)Math.Round(number * multiplier);
	}
}
