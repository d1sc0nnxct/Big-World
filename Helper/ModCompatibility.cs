using MonoMod.Utils;
namespace BigWorld.Helper;

/// <summary>
/// Finds out whether other mods changed a piece of vanilla world generation, so that the overhauled generator
/// can step aside instead of silently discarding their changes.
/// <para/>
/// Mods usually change world generation in one of three ways, all of which are detected here:
/// <list type="bullet">
/// <item><c>WorldGen.ModifyPass</c> / <c>WorldGen.DetourPass</c> on a vanilla <see cref="PassLegacy"/> (an IL hook or detour on the pass delegate)</item>
/// <item><c>IL_WorldGen.X</c> / <c>On_WorldGen.X</c> on a helper a pass calls (MakeDungeon, IslandHouse, AddBuriedChest...)</item>
/// <item>Replacing the pass itself in <c>ModifyWorldGenTasks</c> (handled by <see cref="IsVanillaPass"/>)</item>
/// </list>
/// </summary>
public static class ModCompatibility
{
	private static readonly FieldInfo? LegacyMethodField =
		typeof(PassLegacy).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static readonly Assembly OwnAssembly = typeof(ModCompatibility).Assembly;
	private static readonly Assembly TerrariaAssembly = typeof(Main).Assembly;

	/// <summary>
	/// Vanilla methods re-implemented by each overhauled pass. A hook from another mod on one of these means that mod
	/// expects its change to apply during that pass.
	/// </summary>
	private static readonly Dictionary<string, (Type type, string method)[]> RelatedMethods = new()
	{
		["Floating Islands"] = new[]
		{
			(typeof(WorldGen), "FloatingIsland"), (typeof(WorldGen), "CloudIsland"), (typeof(WorldGen), "CloudLake"),
			(typeof(WorldGen), "SnowCloudIsland"), (typeof(WorldGen), "DesertCloudIsland")
		},
		["Floating Island Houses"] = new[] { (typeof(WorldGen), "IslandHouse") },
		["Mushroom Patches"] = new[] { (typeof(WorldGen), "ShroomPatch") },
		["Corruption"] = new[]
		{
			(typeof(WorldGen), "CrimStart"), (typeof(WorldGen), "CrimEnt"), (typeof(WorldGen), "CrimPlaceHearts"),
			(typeof(WorldGen), "ChasmRunner"), (typeof(WorldGen), "ChasmRunnerSideways")
		},
		["Dungeon"] = new[]
		{
			(typeof(WorldGen), "MakeDungeon"), (typeof(WorldGen), "DungeonRoom"), (typeof(WorldGen), "DungeonHalls"),
			(typeof(WorldGen), "DungeonStairs"), (typeof(WorldGen), "DungeonEnt")
		},
		["Jungle Temple"] = new[] { (typeof(WorldGen), "makeTemple") },
		["Granite"] = new[] { (typeof(Terraria.GameContent.Biomes.GraniteBiome), "Place") },
		["Micro Biomes"] = new[]
		{
			(typeof(DeadMansChestBiome), "Place"), (typeof(ThinIceBiome), "Place"),
			(typeof(EnchantedSwordBiome), "Place"), (typeof(CampsiteBiome), "Place"),
			(typeof(MahoganyTreeBiome), "Place"), (typeof(TrackGenerator), "Place")
		}
	};

	/// <summary>True when the pass is still the one tModLoader created (no other mod replaced it).</summary>
	public static bool IsVanillaPass(GenPass pass)
	{
		// A mod's own code can also be in a vanilla PassLegacy
		return pass.GetType().Assembly == TerrariaAssembly && (pass is not PassLegacy || PassMethod(pass) is not { } method ||
		                                                       method.DeclaringType?.Assembly == TerrariaAssembly);
	}

	/// <summary>
	/// Names of the mods (assemblies) other than this one that hooked the given vanilla pass or one of the vanilla
	/// methods it relies on. Empty when nobody did.
	/// </summary>
	public static HashSet<string> ForeignHookOwners(GenPass vanillaPass)
	{
		HashSet<string> owners = new();
		if (PassMethod(vanillaPass) is { } passMethod)
			AddForeignOwners(passMethod, owners);
		owners.UnionWith(RelatedHookOwners(vanillaPass.Name));
		return owners;
	}

	/// <summary>
	/// The method holding a pass's code: the delegate of a <see cref="PassLegacy" />, or the ApplyPass override of a
	/// class based pass (TerrainPass, JunglePass...). Hooks on it are what <c>WorldGen.ModifyPass</c> / <c>DetourPass</c> add.
	/// </summary>
	public static MethodInfo? PassMethod(GenPass pass)
	{
		if (pass is PassLegacy)
			return (LegacyMethodField?.GetValue(pass) as Delegate)?.Method;
		return pass.GetType().GetMethod("ApplyPass",
			BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
	}

	/// <summary>Mods with any hook on the vanilla methods the overhauled version of the pass re-implements.</summary>
	public static HashSet<string> RelatedHookOwners(string passName)
	{
		HashSet<string> owners = new();
		if (RelatedMethods.TryGetValue(passName, out (Type type, string method)[]? related))
			foreach ((Type type, string methodName) in related)
				foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
				                                               BindingFlags.Static | BindingFlags.Instance |
				                                               BindingFlags.DeclaredOnly))
					if (method.Name == methodName)
						AddForeignOwners(method, owners);
		return owners;
	}

	private static readonly Dictionary<MethodBase, bool> HookedCache = new();

	/// <summary>
	/// Cached check for in-game replacements (altar smashing, hardmode stripes): true when
	/// <see cref="WorldgenSettings.YieldToOtherMods"/> is on and another mod hooked the vanilla method, in which
	/// case our replacement should call orig so their behaviour (e.g. Calamity's hardmode changes) is kept.
	/// </summary>
	public static bool ShouldYield(Type type, string methodName)
	{
		if (!WorldgenSettings.Instance.YieldToOtherMods)
			return false;
		MethodInfo? method = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
		                                     BindingFlags.Instance)
			.FirstOrDefault(m => m.Name == methodName);
		if (method == null)
			return false;
		lock (HookedCache)
		{
			if (!HookedCache.TryGetValue(method, out bool hooked))
			{
				HashSet<string> owners = ForeignHookOwners(method);
				hooked = owners.Count > 0;
				HookedCache[method] = hooked;
				if (hooked)
					BigWorldMod.Instance.Logger.Info(
						$"{type.Name}.{methodName} is modified by {string.Join(", ", owners)}, using the vanilla version so their changes apply");
			}

			return hooked;
		}
	}

	/// <summary>Names of the mods other than this one with a detour or IL hook on the method.</summary>
	public static HashSet<string> ForeignHookOwners(MethodBase method)
	{
		HashSet<string> owners = new();
		AddForeignOwners(method, owners);
		return owners;
	}

	/// <summary>Names of the mods other than this one with an IL hook on the method (detours not included).</summary>
	public static HashSet<string> ForeignILHookOwners(MethodBase method)
	{
		HashSet<string> owners = new();
		AddForeignOwners(method, owners, false);
		return owners;
	}

	/// <summary>Mods with a hook on the method or on a method it calls, and this one for its own IL edits of the method</summary>
	public static HashSet<string> CodeOwners(MethodInfo method)
	{
		HashSet<string> owners = ForeignHookOwners(method);
		try
		{
			if (DetourManager.GetDetourInfo(method).ILHooks.Any(hook =>
				    hook.IsApplied && hook.ManipulatorMethod.DeclaringType?.Assembly == OwnAssembly))
				owners.Add(nameof(BigWorld));
			using DynamicMethodDefinition copy = new(method);
			HashSet<MethodBase> called = new();
			foreach (Instruction instruction in copy.Definition.Body.Instructions)
				if (instruction.Operand is Mono.Cecil.MethodReference reference)
					try
					{
						called.Add(reference.ResolveReflection());
					}
					catch
					{
						// From a mod that is not enabled
					}

			foreach (MethodBase target in called)
				if (target.DeclaringType is { ContainsGenericParameters: false } type &&
				    type.Namespace?.StartsWith("System") != true && !target.ContainsGenericParameters && !target.IsAbstract)
					AddForeignOwners(target, owners);
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Debug($"Could not inspect {method.Name}: {exception.Message}");
		}

		return owners;
	}

	private static void AddForeignOwners(MethodBase method, HashSet<string> owners, bool detours = true)
	{
		try
		{
			MethodDetourInfo info = DetourManager.GetDetourInfo(method);
			if (detours)
				foreach (DetourInfo detour in info.Detours)
					if (detour.IsApplied)
						AddOwner(detour.Entry.DeclaringType?.Assembly, owners);

			foreach (ILHookInfo ilHook in info.ILHooks)
				if (ilHook.IsApplied)
					AddOwner(ilHook.ManipulatorMethod.DeclaringType?.Assembly, owners);
		}
		catch (Exception exception)
		{
			// Never let compatibility probing break world generation
			BigWorldMod.Instance.Logger.Debug($"Could not inspect hooks on {method.Name}: {exception.Message}");
		}
	}

	private static void AddOwner(Assembly? assembly, HashSet<string> owners)
	{
		if (assembly == null || assembly == OwnAssembly || assembly == TerrariaAssembly)
			return;
		string? name = assembly.GetName().Name;
		// Mod assemblies are loaded under their mod name; tML may suffix them with a version/hash after an underscore
		if (name != null)
			owners.Add(name.Split('_')[0]);
	}
}
