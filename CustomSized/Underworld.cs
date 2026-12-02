namespace BigWorld.CustomSized;

/// <summary>
/// "Taller underworld": on worlds taller than Large, the underworld grows with the world height instead of staying 200
/// tiles tall (300 at 3600, 400 at 4800...). Worlds up to 2400 tall are unchanged.
/// <para />
/// The game asks <see cref="Main.UnderworldLayer" /> where the underworld starts (biome, music, spawns, the cave
/// passes that stop above it); every vanilla caller is redirected to <see cref="Layer" />. Vanilla hell generation
/// instead subtracts constants from <c>maxTilesY</c>: the ceiling (150+ tiles from the bottom) follows the full height,
/// the lava and ash terrain below it grow by half as much (<see cref="ScaleTerrain" />), and so do the hell buildings'
/// rooms. Each world saves its depth, so changing the setting never alters existing worlds.
/// <para />
/// When another mod replaces or hooks the vanilla underworld generation, the world keeps the vanilla 200 tiles so
/// their underworld is not stretched under them. Mods that write <c>maxTilesY - 200</c> themselves still use the vanilla
/// band.
/// </summary>
public class Underworld : ModSystem
{
	public const int VanillaDepth = 200;
	private const int VanillaMaxHeight = 2400;

	/// <summary>Constants at least this far from the bottom are the hell ceiling / overall height, smaller ones terrain</summary>
	private const int CeilingDistance = 150;

	/// <summary>Underworld height of the world being generated or played</summary>
	public static int Depth = VanillaDepth;

	private static readonly HashSet<MethodBase> Edited = new();

	// Kept referenced: a hook that gets garbage collected is undone
	private static readonly List<IDisposable> Hooks = new();

	private static readonly FieldInfo? LegacyMethodField =
		typeof(PassLegacy).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static MethodInfo? Getter;
	private static bool Redirected;

	/// <summary>Sets <see cref="Depth" />; the vanilla callers are edited (~4 s) only once a world needs it</summary>
	private static void SetDepth(int depth)
	{
		Depth = depth;
		if (depth == VanillaDepth || Redirected || Getter == null)
			return;
		Redirected = true;
		RedirectVanillaCallers(Getter);
	}

	public static int DepthFor(int maxTilesY)
	{
		return WorldgenSettings.Instance.TallerUnderworld && maxTilesY > VanillaMaxHeight
			? VanillaDepth * maxTilesY / VanillaMaxHeight
			: VanillaDepth;
	}

	/// <summary>Where the underworld starts in the current world (Main.UnderworldLayer is maxTilesY - 200)</summary>
	public static int Layer => Main.maxTilesY - Depth;

	/// <summary>A height in a vanilla 200 tiles underworld, at the current underworld's full scale</summary>
	public static int Scale(int distance)
	{
		return distance * Depth / VanillaDepth;
	}

	/// <summary>Half of <see cref="Scale" />'s growth (1.5x when the underworld is twice as tall): lava, terrain, rooms</summary>
	public static int ScaleTerrain(int distance)
	{
		return distance * (Depth + VanillaDepth) / (2 * VanillaDepth);
	}

	public override void Load()
	{
		MethodInfo? getter = typeof(Main).GetProperty(nameof(Main.UnderworldLayer))?.GetGetMethod();
		if (getter != null)
		{
			// Still detoured for code compiled later (other mods), but the getter is tiny and gets inlined into
			// precompiled callers, which the detour cannot reach: every vanilla caller is edited to read Layer instead
			Hooks.Add(new Hook(getter, (Func<Func<int>, int>)(_ => Layer)));
			Getter = getter;
		}

		Edit(typeof(WorldGen).GetMethod(nameof(WorldGen.AddHellHouses)), true);
		Edit(typeof(WorldGen).GetMethod(nameof(WorldGen.placeLavaTrap)), true);

		MethodInfo? hellFort = typeof(WorldGen).GetMethod(nameof(WorldGen.HellFort));
		if (hellFort != null)
			Hooks.Add(new ILHook(hellFort, ScaleRooms));
	}

	public override void Unload()
	{
		Depth = VanillaDepth;
		Getter = null;
		Redirected = false;
		Edited.Clear();
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	public override void PreWorldGen()
	{
		SetDepth(DepthFor(Main.maxTilesY));
	}

	public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
	{
		if (Depth != VanillaDepth && OtherModsUnderworld(tasks) is { } reason)
		{
			Mod.Logger.Info($"Taller underworld not used for this world: {reason}");
			Depth = VanillaDepth;
		}
		else if (Depth != VanillaDepth)
		{
			Mod.Logger.Info($"Taller underworld: {Depth} tiles");
		}

		// The pass delegates are the same methods every world, so each is edited once (a no-op while Depth is 200)
		foreach (GenPass pass in tasks)
		{
			bool hell = pass.Name == "Underworld";
			if (!hell && pass.Name is not ("Spreading Grass" or "Vines" or "Water Plants" or "Traps"))
				continue;
			// A pass another mod replaced is theirs to place
			if (pass is PassLegacy && ModCompatibility.IsVanillaPass(pass) &&
			    LegacyMethodField?.GetValue(pass) is Delegate method)
				Edit(method.Method, hell);
		}
	}

	/// <summary>Why another mod's underworld generation should keep the vanilla height, null when nothing does</summary>
	private static string? OtherModsUnderworld(List<GenPass> tasks)
	{
		if (WorldgenSettings.Instance.KeepVanillaPasses.Contains("Underworld"))
			return "\"Underworld\" is in \"Never overhaul these passes\"";
		if (!WorldgenSettings.Instance.YieldToOtherMods)
			return null;

		GenPass? underworld = tasks.Find(pass => pass.Name == "Underworld");
		if (underworld == null)
			return "another mod removed the Underworld pass";
		if (!ModCompatibility.IsVanillaPass(underworld))
			return $"the Underworld pass was replaced ({underworld.GetType().FullName})";

		// Detours (On_WorldGen.HellFort, WorldGen.DetourPass...) run around our edits and are kept. IL edits work on the
		// same constants ours scale, so the two could clash: those keep the vanilla height
		List<MethodBase> methods = new();
		if (ModCompatibility.PassMethod(underworld) is { } passMethod)
			methods.Add(passMethod);
		foreach (string name in new[] { nameof(WorldGen.AddHellHouses), nameof(WorldGen.HellFort) })
			if (typeof(WorldGen).GetMethod(name) is { } method)
				methods.Add(method);
		HashSet<string> editors = new(), detours = new();
		foreach (MethodBase method in methods)
		{
			editors.UnionWith(ModCompatibility.ForeignILHookOwners(method));
			detours.UnionWith(ModCompatibility.ForeignHookOwners(method));
		}

		detours.ExceptWith(editors);
		if (editors.Count > 0)
			return $"its generation is IL-edited by {string.Join(", ", editors)}";
		if (detours.Count > 0)
			BigWorldMod.Instance.Logger.Info(
				$"Taller underworld: hooks from {string.Join(", ", detours)} on the underworld generation are kept");
		return null;
	}

	public override void OnWorldUnload()
	{
		Depth = VanillaDepth;
	}

	public override void SaveWorldData(TagCompound tag)
	{
		if (Depth != VanillaDepth)
			tag["underworldDepth"] = Depth;
	}

	public override void LoadWorldData(TagCompound tag)
	{
		SetDepth(tag.TryGet("underworldDepth", out int depth) ? depth : VanillaDepth);
	}

	public override void NetSend(BinaryWriter writer)
	{
		writer.Write(Depth);
	}

	public override void NetReceive(BinaryReader reader)
	{
		SetDepth(reader.ReadInt32());
	}

	/// <summary>
	/// Finds the vanilla methods that call Main.UnderworldLayer by scanning their IL for that call, and makes them call
	/// <see cref="Layer" />.
	/// </summary>
	private static void RedirectVanillaCallers(MethodInfo getter)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		int token = getter.MetadataToken;
		byte[] pattern = { 0x28, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
		MethodInfo layer = typeof(Underworld).GetProperty(nameof(Layer))!.GetGetMethod()!;
		System.Collections.Concurrent.ConcurrentBag<MethodInfo> callers = new();
		System.Threading.Tasks.Parallel.ForEach(typeof(Main).Assembly.GetTypes(), type =>
		{
			if (type.ContainsGenericParameters)
				return;
			foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
			                                              BindingFlags.Static | BindingFlags.Instance |
			                                              BindingFlags.DeclaredOnly))
			{
				if (method == getter || method.ContainsGenericParameters || method.IsAbstract)
					continue;
				try
				{
					byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
					if (il != null && il.AsSpan().IndexOf(pattern) >= 0)
						callers.Add(method);
				}
				catch
				{
					// Methods without a readable body are not callers
				}
			}
		});
		long scanned = stopwatch.ElapsedMilliseconds;

		int count = 0;
		foreach (MethodInfo method in callers)
		{
			if (!Edited.Add(method))
				continue;
			try
			{
				Hooks.Add(new ILHook(method, context =>
				{
					ILCursor cursor = new(context);
					while (cursor.TryGotoNext(MoveType.Before, i => i.MatchCall(getter)))
						cursor.Next!.Operand = context.Import(layer);
				}));
				count++;
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Debug(
					$"Taller underworld: {method.DeclaringType?.Name}.{method.Name} not redirected: {exception.Message}");
			}
		}

		BigWorldMod.Instance.Logger.Info(
			$"Taller underworld: {count} vanilla methods read the underworld height (scan {scanned} ms, edits {stopwatch.ElapsedMilliseconds - scanned} ms)");
	}

	private static void Edit(MethodBase? method, bool hell)
	{
		if (method == null || !Edited.Add(method))
			return;
		try
		{
			Hooks.Add(new ILHook(method, il => ScaleConstants(il, hell)));
		}
		catch (Exception exception)
		{
			// Never let this break generation: the underworld just keeps its vanilla height there
			BigWorldMod.Instance.Logger.Warn($"Taller underworld skipped in {method.Name}: {exception.Message}");
		}
	}

	/// <summary>
	/// Wraps the constant of each <c>Main.maxTilesY - C</c> and <c>Main.maxTilesY - genRand.Next(A, B)</c> in
	/// <see cref="Scale" /> (ceiling, 150+) or <see cref="ScaleTerrain" /> (lava, ash). Outside hell generation, only
	/// the 190-250 constants (the top of the underworld) are, with the full scale.
	/// </summary>
	private static void ScaleConstants(ILContext il, bool hell)
	{
		ILCursor cursor = new(il);
		MethodInfo scale = typeof(Underworld).GetMethod(nameof(Scale))!;
		MethodInfo scaleTerrain = typeof(Underworld).GetMethod(nameof(ScaleTerrain))!;
		MethodInfo genRand = typeof(WorldGen).GetProperty(nameof(WorldGen.genRand))!.GetGetMethod()!;
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld<Main>(nameof(Main.maxTilesY))))
		{
			Instruction next = cursor.Next!;
			if (next.MatchLdcI4(out int value) && next.Next.MatchSub())
			{
				if (hell || value is >= 190 and <= 250)
				{
					cursor.Index++;
					cursor.EmitCall(hell && value < CeilingDistance ? scaleTerrain : scale);
				}

				continue;
			}

			if (hell && next.MatchCall(genRand) &&
			    next.Next.MatchLdcI4(out int min) && next.Next.Next.MatchLdcI4(out int max) &&
			    next.Next.Next.Next.MatchCallvirt<UnifiedRandom>(nameof(UnifiedRandom.Next)) &&
			    next.Next.Next.Next.Next.MatchSub())
			{
				cursor.Index += 2;
				cursor.EmitCall(min < CeilingDistance ? scaleTerrain : scale);
				cursor.Index++;
				cursor.EmitCall(max < CeilingDistance ? scaleTerrain : scale);
			}
		}
	}

	/// <summary>
	/// Hell buildings: HellFort picks its room widths in 8-20 and heights in 6-12 tiles; they grow like the terrain.
	/// Left vanilla if the method no longer has those four constants.
	/// </summary>
	private static void ScaleRooms(ILContext il)
	{
		ILCursor cursor = new(il);
		MethodInfo scaleTerrain = typeof(Underworld).GetMethod(nameof(ScaleTerrain))!;
		foreach (int size in new[] { 8, 20, 6, 12 })
		{
			if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(size), i => i.MatchStloc(out _)))
			{
				BigWorldMod.Instance.Logger.Warn("Taller underworld: WorldGen.HellFort changed, hell buildings keep their vanilla size");
				return;
			}

			cursor.Index--; // before the stloc: the constant is on the stack
			cursor.EmitCall(scaleTerrain);
		}
	}
}
