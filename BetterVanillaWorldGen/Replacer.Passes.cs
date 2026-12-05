namespace BigWorld.BetterVanillaWorldGen;

public static partial class Replacer
{
	public static VanillaInterface VanillaInterface = null!;

	public static void ReplaceGenPasses(List<GenPass> genPasses)
	{
		VanillaInterface = new VanillaInterface();
		Originals.Clear();
		foreach (GenPass pass in genPasses)
			Originals.TryAdd(pass.Name, pass);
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
		TryOverhaulPass(genPasses, "Remove Broken Traps", vanilla => new RemoveBrokenTraps((float)(vanilla?.Weight ?? 1)));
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
		var logger = BigWorldMod.Instance.Logger;

		if (!ModCompatibility.IsVanillaPass(vanilla))
		{
			logger.Info($"Pass \"{passName}\" was replaced by {PassOwner(vanilla)}, keeping theirs");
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
				else if (TryMergePass(vanilla, factory))
				{
					// Logged by HookMerge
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

	private static readonly List<GenPass> MergedPasses = new();

	/// <summary>The passes before the overhaul, by name</summary>
	private static readonly Dictionary<string, GenPass> Originals = new();

	/// <summary>Names of the mods that change a pass, other than the one it is from: its code or a method it calls</summary>
	public static List<string> PassEditors(GenPass pass)
	{
		HashSet<string> owners = ModCompatibility.RelatedHookOwners(pass.Name);
		// The overhauled "Reset" runs the original
		GenPass? original = WorldgenSettings.Instance.YieldToOtherMods ? Originals.GetValueOrDefault(pass.Name) : null;
		foreach (GenPass? part in new[] { pass, original })
			if (part != null && ModCompatibility.PassMethod(part) is { } method)
				owners.UnionWith(ModCompatibility.CodeOwners(method));
		string owner = PassOwner(pass);
		return owners.Select(name => ModLoader.TryGetMod(name, out Mod mod) ? mod.DisplayNameClean : name)
			.Where(name => name != owner).Distinct().Order().ToList();
	}


	/// <summary>Name of the mod a pass is from</summary>
	public static string PassOwner(GenPass pass)
	{
		Assembly assembly = pass is PassLegacy
			? ModCompatibility.PassMethod(pass)?.DeclaringType?.Assembly ?? pass.GetType().Assembly
			: pass.GetType().Assembly;
		if (MergedPasses.Any(merged => merged.Name == pass.Name))
			assembly = typeof(Replacer).Assembly;
		return ModLoader.Mods.FirstOrDefault(mod => mod.Name != "ModLoader" && mod.Code == assembly)?.DisplayNameClean ?? "Terraria";
	}
	private static readonly List<ILHook> MergedPassHooks = new();

	/// <summary>
	/// Other mods only detoured the pass itself (WorldGen.DetourPass, On_XPass.ApplyPass): the vanilla pass stays in the
	/// list with its body replaced by the overhauled pass, so their detours run around it. Not possible when they
	/// IL-edited the pass or hooked a vanilla method the overhauled pass re-implements.
	/// </summary>
	private static bool TryMergePass(GenPass vanilla, Func<GenPass?, GenPass> factory)
	{
		MethodInfo? passMethod = ModCompatibility.PassMethod(vanilla);
		if (passMethod == null || passMethod.IsStatic || ModCompatibility.RelatedHookOwners(vanilla.Name).Count > 0)
			return false;
		int id = MergedPasses.Count;
		MergedPasses.Add(factory(null));
		ILHook? hook = HookMerge.ReplaceBody(passMethod, typeof(Replacer).GetMethod(nameof(RunMergedPass))!,
			$"Pass \"{vanilla.Name}\"", id);
		if (hook == null)
		{
			MergedPasses.RemoveAt(id);
			return false;
		}

		MergedPassHooks.Add(hook);
		return true;
	}

	public static void RunMergedPass(int id, object self, GenerationProgress progress, GameConfiguration configuration)
	{
		MergedPasses[id].Apply(progress, configuration);
	}

	private static void UnmergePasses()
	{
		foreach (ILHook hook in MergedPassHooks)
			hook.Dispose();
		MergedPassHooks.Clear();
		MergedPasses.Clear();
	}
}
