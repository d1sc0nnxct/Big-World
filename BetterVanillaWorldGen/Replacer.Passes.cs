namespace AdvancedWorldGen.BetterVanillaWorldGen;

public static partial class Replacer
{
	public static VanillaInterface VanillaInterface = null!;

	public static void ReplaceGenPasses(List<GenPass> genPasses)
	{
		VanillaInterface = new VanillaInterface();
		GenPasses = genPasses; // Also needed for pass timing without the overhaul
		if (!GameVersion.OverhaulActive)
			return;

		// "Reset" picks the dungeon side, beaches and ores. The vanilla pass always runs first inside the overhauled one:
		// the same seed then gives the same sides as vanilla (it used to come out mirrored), and other mods' changes
		// to Reset (forced dungeon side...) are kept instead of discarded.
		GenPass? vanillaReset = genPasses.Find(pass => pass.Name == "Reset");
		TryOverhaulPass(genPasses, "Reset", _ => new ResetPass(vanillaReset), true);
		TryOverhaulPass(genPasses, "Terrain", _ => new TerrainPass());
		TryOverhaulPass(genPasses, "Generate Ice Biome", _ => new GenerateIceBiome());
		TryOverhaulPass(genPasses, "Jungle", _ => new ModifiedJunglePass());
		TryOverhaulPass(genPasses, "Floating Islands", _ => new FloatingIslands());
		TryOverhaulPass(genPasses, "Mushroom Patches", _ => new MushroomPatches());
		TryOverhaulPass(genPasses, "Corruption", _ => new Corruption());
		TryOverhaulPass(genPasses, "Dungeon", _ => new DungeonPass());
		TryOverhaulPass(genPasses, "Gems", _ => new Gems());
		TryOverhaulPass(genPasses, "Granite", _ => new Granite());
		TryOverhaulPass(genPasses, "Jungle Temple", _ => new JungleTemple());
		TryOverhaulPass(genPasses, "Jungle Chests", _ => new JungleChests());
		TryOverhaulPass(genPasses, "Shell Piles", _ => new ShellPiles());
		TryOverhaulPass(genPasses, "Floating Island Houses", _ => new FloatingHouses());
		TryOverhaulPass(genPasses, "Surface Ore and Stone", _ => new SurfaceOreAndStone());
		TryOverhaulPass(genPasses, "Micro Biomes", _ => new MicroBiomes());
	}

	/// <summary>
	/// Replaces a vanilla pass by its overhauled version, unless doing so would throw away another mod's work:
	/// the pass was already replaced by another mod, the user asked to keep it vanilla, or (when
	/// <see cref="WorldgenSettings.YieldToOtherMods"/> is on) another mod hooked it or a vanilla method it uses.
	/// </summary>
	/// <param name="mergeable">The overhauled pass knows how to run the hooked vanilla pass itself, so it is used anyway.</param>
	public static void TryOverhaulPass(List<GenPass> genPasses, string passName, Func<GenPass?, GenPass> factory,
		bool mergeable = false)
	{
		int index = genPasses.FindIndex(pass => pass.Name == passName);
		if (index == -1)
			return;

		GenPass vanilla = genPasses[index];
		var logger = AdvancedWorldGenMod.Instance.Logger;

		if (!ModCompatibility.IsVanillaPass(vanilla))
		{
			logger.Info($"Pass \"{passName}\" was replaced by {vanilla.GetType().Assembly.GetName().Name}, keeping theirs");
			return;
		}

		if (!vanilla.Enabled)
		{
			logger.Info($"Pass \"{passName}\" was disabled by another mod, leaving it disabled");
			return;
		}

		if (WorldgenSettings.Instance.KeepVanillaPasses.Any(name =>
			    string.Equals(name.Trim(), passName, StringComparison.OrdinalIgnoreCase)))
		{
			logger.Info($"Pass \"{passName}\" kept vanilla (config)");
			return;
		}

		if (WorldgenSettings.Instance.YieldToOtherMods)
		{
			HashSet<string> owners = ModCompatibility.ForeignHookOwners(vanilla);
			if (owners.Count > 0)
			{
				string ownerList = string.Join(", ", owners);
				if (mergeable)
				{
					logger.Info($"Pass \"{passName}\" is modified by {ownerList}, running their version inside the overhauled one");
					genPasses[index] = factory(vanilla);
				}
				else
				{
					logger.Info($"Pass \"{passName}\" is modified by {ownerList}, keeping the vanilla pass so their changes apply");
					if (Main.maxTilesX > KnownLimits.NormalMaxX)
						logger.Warn($"The vanilla \"{passName}\" pass is not made for {Main.maxTilesX} wide worlds and may fail. " +
						            "If it does, disable \"Let other world generation mods win\" in the mod config.");
				}

				return;
			}
		}

		genPasses[index] = factory(null);
	}
}
