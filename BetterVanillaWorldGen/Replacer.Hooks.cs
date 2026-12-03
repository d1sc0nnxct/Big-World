using System.Runtime;
using BigWorld.SpecialOptions._100kSpecial;

namespace BigWorld.BetterVanillaWorldGen;

public static partial class Replacer
{
	private static List<GenPass>? GenPasses;
	public static List<Hook>? TimerHooks;

	private static bool OverhaulHooksApplied;
	private static bool TimingApplied;
	private static bool GcModeChanged;
	private static GCLatencyMode PreviousGcMode;
	private static bool YieldTraps;
	public static bool YieldTrapsToOtherMods => YieldTraps;

	private static MethodInfo? FindStatic(Type type, string name)
	{
		return type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			.FirstOrDefault(method => method.Name == name);
	}

	public static void WorldgenReplace()
	{
		WorldgenUnreplace(); // If the last generation failed before its end
		MapRelated.CheckBounds(false);
		VanillaArrays.MakeRoom();
		if (GameVersion.OverhaulActive)
		{
			OverhaulHooksApplied = true;
			// Our versions become the body of the vanilla methods: other mods' detours on them still run around ours.
			// A method another mod IL-edited stays vanilla (null hook).
			MergeHelper(FindStatic(typeof(DesertHive), "Place"), nameof(ModifiedDesertHive.Place), typeof(ModifiedDesertHive), "DesertHive.Place");
			MergeHelper(typeof(WorldGen).GetMethod(nameof(WorldGen.AddBuriedChest),
					new[] { typeof(int), typeof(int), typeof(int), typeof(bool), typeof(int), typeof(bool), typeof(ushort) }),
				nameof(BuriedChest), typeof(Replacer), "WorldGen.AddBuriedChest");
			YieldTraps = !MergeHelper(FindStatic(typeof(WorldGen), "placeTrap"), nameof(PlaceTraps.ReplaceTraps), typeof(PlaceTraps), "WorldGen.placeTrap");
			MergeHelper(FindStatic(typeof(DesertDescription), "CreateFromPlacement"), nameof(Desert.CreateFromPlacement), typeof(Desert),
				"DesertDescription.CreateFromPlacement");
			On_WorldGen.TuneOceanDepth += StretchOceanDepth;
		}

		// Timing every pass means hooking every mod's ApplyPass, which puts this mod in every world generation stack
		// trace and adds overhead to all of them. It is now opt-in.
		TimingApplied = WorldgenSettings.Instance.AccurateTimePrediction;
		if (TimingApplied)
			On_WorldGenerator.GenerateWorld += ChangeWeights;

		SafeRandom.Enable();
		FastTileRunner.Enable();
		FastFraming.Enable();
		FastScans.Enable();
		Multithreaded.Enable();
		OtherModsFixes.WorldgenReplace();

		// World generation allocates a lot and nobody is playing yet: favour throughput over short GC pauses
		if (!GcModeChanged)
		{
			PreviousGcMode = GCSettings.LatencyMode;
			GCSettings.LatencyMode = GCLatencyMode.Batch;
			GcModeChanged = true;
		}

		_100kWorld.WorldgenReplace();

		IL_WorldGen.AddGenPasses += ILReplace;
	}

	public static void WorldgenUnreplace()
	{
		MapRelated.CheckBounds(true);
		if (OverhaulHooksApplied)
		{
			OverhaulHooksApplied = false;
			foreach (ILHook hook in HelperHooks)
				hook.Dispose();
			HelperHooks.Clear();
			On_WorldGen.TuneOceanDepth -= StretchOceanDepth;
		}

		if (TimingApplied)
		{
			On_WorldGenerator.GenerateWorld -= ChangeWeights;
			TimingApplied = false;
		}

		if (TimerHooks != null)
		{
			foreach (Hook timerHook in TimerHooks)
				timerHook.Dispose();
			TimerHooks = null;
		}

		SafeRandom.Disable();
		FastTileRunner.Disable();
		FastFraming.Disable();
		FastScans.Disable();
		Multithreaded.Disable();
		OtherModsFixes.WorldgenUnreplace();

		if (GcModeChanged)
		{
			GCSettings.LatencyMode = PreviousGcMode;
			GcModeChanged = false;
		}

		_100kWorld.WorldgenUnreplace();

		ILUnreplace();
		UnmergePasses();
	}

	/// <summary>
	/// Vanilla deepens the ocean column by column with a curve made for its ~250 tiles wide oceans: past ~175 columns it
	/// stops getting deeper. With a bigger beach multiplier (or "Scale Beaches") oceans came out long, flat and shallow,
	/// even shallower than vanilla at 3x. The curve is stretched over the wider ocean instead, so it keeps the vanilla
	/// shape at a bigger size. Same single random draw per column; vanilla-sized oceans are unchanged.
	/// </summary>
	private static double StretchOceanDepth(On_WorldGen.orig_TuneOceanDepth orig, int count, double depth, bool floridaStyle)
	{
		float scale = ResetPass.OceanScale;
		return scale > 1f ? orig(Math.Max(1, (int)(count / scale)), depth, floridaStyle) : orig(count, depth, floridaStyle);
	}

	public static void IngameReplace()
	{
		_100kWorld.IngameReplace();
	}
	
	public static void IngameUnreplace()
	{
		_100kWorld.IngameUnreplace();
	}

	private static readonly List<ILHook> HelperHooks = new();

	/// <summary>Our static <paramref name="name" /> in <paramref name="type" /> becomes the body of the vanilla method</summary>
	private static bool MergeHelper(MethodBase? vanilla, string name, Type type, string description)
	{
		MethodInfo? replacement = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
			.FirstOrDefault(method => method.Name == name && vanilla != null &&
			                          method.GetParameters().Select(p => p.ParameterType)
				                          .SequenceEqual(vanilla.GetParameters().Select(p => p.ParameterType)));
		if (vanilla == null || replacement == null)
			return false;
		// "Let other world generation mods win" off: ours is used even over their IL edits, like older versions
		ILHook? hook = HookMerge.ReplaceBody(vanilla, replacement, description,
			force: !WorldgenSettings.Instance.YieldToOtherMods);
		if (hook == null)
			return false;
		HelperHooks.Add(hook);
		return true;
	}

	private static bool BuriedChest(int i, int j, int contain, bool notNearOtherChests, int style, bool trySlope,
		ushort chestTileType)
	{
		return GenerationChests.AddBuriedChest(i, j, contain, notNearOtherChests, style, chestTileType);
	}

	private static void ChangeWeights(On_WorldGenerator.orig_GenerateWorld orig, WorldGenerator self,
		GenerationProgress progress)
	{
		if (GenPasses != null)
		{
			Dictionary<string, (double weight, int found)> weights = new();
			double originalWeights = 0;
			foreach (GenPass pass in GenPasses)
			{
				weights.TryAdd(pass.Name, (0, 0));
				originalWeights += pass.Weight;
			}

			foreach (Dictionary<string, double> instanceWeight in ModifiedWorld.Instance.Weights)
			{
				double totalWeight = 0;
				double passWeights = originalWeights;
				foreach (GenPass genPass in GenPasses)
					if (instanceWeight.TryGetValue(genPass.Name, out double weight))
						totalWeight += weight;
					else
						passWeights -= genPass.Weight;

				totalWeight /= passWeights;

				foreach (GenPass genPass in GenPasses)
					if (instanceWeight.TryGetValue(genPass.Name, out double weight))
					{
						(double currentWeight, int found) = weights[genPass.Name];
						weights[genPass.Name] = (currentWeight + weight / totalWeight, found + 1);
					}
			}

			HashSet<MethodInfo> methodInfos = new();
			TimerHooks = new List<Hook>();
			foreach (GenPass genPass in GenPasses)
			{
				(double weight, int found) = weights[genPass.Name];
				if (weight != 0) genPass.Weight = weight / found;
				Type type = genPass.GetType();
				MethodInfo? methodInfo =
					type.GetMethod("ApplyPass", BindingFlags.Instance | BindingFlags.NonPublic,
						new[] { typeof(GenerationProgress), typeof(GameConfiguration) });
				if (methodInfo != null)
				{
					if (!methodInfos.Contains(methodInfo) &&
					    methodInfos.All(info => info.DeclaringType != methodInfo.DeclaringType))
					{
						TimerHooks.Add(new Hook(methodInfo, Timer));
						methodInfos.Add(methodInfo);
					}
				}
				else
				{
					BigWorldMod.Instance.Logger.Debug("Methodinfo not found for genpass " + genPass.Name +
					                                          "(Mod : " + type.Assembly.FullName + ")");
				}
			}

			ModifiedWorld.Instance.Times = new Dictionary<string, TimeSpan>();
			ModifiedWorld.Instance.PassOwners = new Dictionary<string, string>();
		}

		orig(self, progress);
	}

	public static void Timer(On_GenPass.orig_Apply orig, GenPass self, GenerationProgress progress,
		GameConfiguration configuration)
	{
		if (ModifiedWorld.Instance.Times != null)
		{
			Stopwatch stopwatch = new();
			if (self is ControlledWorldGenPass controlledWorldGenPass)
				controlledWorldGenPass.Stopwatch = stopwatch;
			stopwatch.Start();
			orig(self, progress, configuration);
			stopwatch.Stop();
			ModifiedWorld.Instance.Times.TryAdd(self.Name, stopwatch.Elapsed);
			ModifiedWorld.Instance.PassOwners?.TryAdd(self.Name, self.GetType().Assembly.GetName().Name ?? "?");
		}
		else
		{
			orig(self, progress, configuration);
		}
	}
}