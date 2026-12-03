using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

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
/// their underworld is not stretched under them. The fixed distances from the bottom that other mods and the vanilla
/// gameplay write themselves (<c>maxTilesY - 200</c>) are moved with the underworld, see <see cref="ShiftConstants" />.
/// </summary>
public class Underworld : ModSystem
{
	public const int VanillaDepth = 200;
	private const int VanillaMaxHeight = 2400;

	/// <summary>Constants at least this far from the bottom are the hell ceiling / overall height, smaller ones terrain</summary>
	private const int CeilingDistance = 150;

	/// <summary>
	/// Distances from the bottom of the world in gameplay code and other mods: below Terrain they are the edge of the
	/// world, up to Roof the floor of the underworld, up to Max its roof or a place above it. Below Margin they can also
	/// be the edge of the world, in methods without a longer one.
	/// </summary>
	private const int TerrainDistance = 60, MarginDistance = 110, RoofDistance = 165, MaxDistance = 500;

	private const int VanillaMinDistance = 190, VanillaMaxDistance = 350;

	/// <summary>Underworld height of the world being generated or played</summary>
	public static int Depth
	{
		get => CurrentDepth;
		private set
		{
			CurrentDepth = value;
			RoofAdded = value - VanillaDepth;
			FloorAdded = RoofAdded / 4;
		}
	}

	private static int CurrentDepth = VanillaDepth;

	/// <summary>
	/// What <see cref="ShiftConstants" /> adds to the distances from the bottom: the roof moves by the added height, the
	/// floor by a quarter of it (the growth of the vanilla terrain 100 tiles from the bottom). Not a scale: what is built
	/// there keeps its size. Fields, as loops over the whole world read them for each tile.
	/// </summary>
	public static int RoofAdded, FloorAdded;

	private static readonly HashSet<MethodBase> Edited = new();

	/// <summary>Built on the floor of the underworld even with distances of its roof: these move with the floor</summary>
	private static readonly HashSet<string> FloorMethods = new()
	{
		"Remnants.Content.World.Prototypes.ApplyPass", // Its lab is 280 tiles from the bottom, its access shaft 160
		"RoA.Content.World.Generations.FenethStatueWorldGen.FenethStatueWorldGen_New" // On ash grass 140 to 170 tiles up
	};

	// Kept referenced: a hook that gets garbage collected is undone
	private static readonly List<IDisposable> Hooks = new();

	private static readonly FieldInfo? LegacyMethodField =
		typeof(PassLegacy).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static readonly FieldInfo Height = typeof(Main).GetField(nameof(Main.maxTilesY))!;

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
		ShiftMods(Getter);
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

	/// <summary>
	/// Before a world is generated or loaded. Not in OnWorldUnload: a world that was only generated is not unloaded, and
	/// LoadWorldData is not called for worlds without saved data. Clients receive the depth before the world is cleared.
	/// </summary>
	public override void ClearWorld()
	{
		if (Main.netMode != NetmodeID.MultiplayerClient)
			Depth = VanillaDepth;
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
	/// <see cref="Layer" />. Outside of world generation, their own distances (hell enemies, Wall of Flesh, background)
	/// are moved too.
	/// </summary>
	private static void RedirectVanillaCallers(MethodInfo getter)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		byte[] call = Instruction(0x28, getter.MetadataToken), height = Instruction(0x7E, Height.MetadataToken);
		List<MethodBase> callers = Find(typeof(Main).Assembly, (method, il) =>
			method != getter && (il.AsSpan().IndexOf(call) >= 0 ||
			                     ShiftedVanilla(method) &&
			                     HasDistance(il, height, VanillaMinDistance, VanillaMaxDistance)));
		long scanned = stopwatch.ElapsedMilliseconds;

		int count = HookAll(callers, (context, method) =>
			(ShiftedVanilla(method) && ShiftConstants(context, VanillaMinDistance, VanillaMaxDistance, method)) |
			RedirectCalls(context, getter));

		BigWorldMod.Instance.Logger.Info(
			$"Taller underworld: {count} vanilla methods use the underworld height (scan {scanned} ms, edits {stopwatch.ElapsedMilliseconds - scanned} ms)");
	}

	private static byte[] Instruction(byte code, int token)
	{
		return new[] { code, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
	}

	private static bool RedirectCalls(ILContext il, MethodInfo getter)
	{
		bool edited = false;
		MethodInfo layer = typeof(Underworld).GetProperty(nameof(Layer))!.GetGetMethod()!;
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.Before, i => i.MatchCall(getter)))
		{
			cursor.Next!.Operand = il.Import(layer);
			edited = true;
		}

		return edited;
	}

	/// <summary>Vanilla generation is handled by <see cref="ScaleConstants" /> and the overhauled passes</summary>
	private static bool ShiftedVanilla(MethodBase method)
	{
		string type = method.DeclaringType!.FullName!;
		return method.Name == nameof(WorldGen.AddBuriedChest) ||
		       !type.StartsWith("Terraria.WorldGen") && !type.StartsWith("Terraria.WorldBuilding") &&
		       !type.StartsWith("Terraria.GameContent.Biomes") && !type.StartsWith("Terraria.GameContent.Generation");
	}

	/// <summary>
	/// Moves the distances written in other mods, in generation and in gameplay, and redirects their calls of
	/// Main.UnderworldLayer, which can be inlined too
	/// </summary>
	private static void ShiftMods(MethodInfo getter)
	{
		foreach (Mod mod in ModLoader.Mods)
		{
			if (mod is BigWorldMod || mod.Code == null || mod.Code == typeof(Main).Assembly)
				continue;
			Stopwatch stopwatch = Stopwatch.StartNew();
			(int callToken, int heightToken) = Tokens(mod);
			if (callToken == 0 && heightToken == 0)
				continue;
			byte[] call = Instruction(0x28, callToken), height = Instruction(0x7E, heightToken);
			int count = HookAll(
				Find(mod.Code, (_, il) => callToken != 0 && il.AsSpan().IndexOf(call) >= 0 ||
				                          heightToken != 0 && HasDistance(il, height, TerrainDistance, MaxDistance)),
				(context, method) => ShiftConstants(context, TerrainDistance, MaxDistance, method) | RedirectCalls(context, getter));
			if (count > 0)
				BigWorldMod.Instance.Logger.Info(
					$"Taller underworld: {count} methods of {mod.Name} follow it ({stopwatch.ElapsedMilliseconds} ms)");
		}
	}

	/// <summary>
	/// What the IL of another mod calls Main.UnderworldLayer and Main.maxTilesY, 0 when not used. Read from the metadata:
	/// resolving the tokens one by one fails for those of mods that are not enabled, and each failure is logged.
	/// </summary>
	private static (int call, int height) Tokens(Mod mod)
	{
		if (mod.GetFileBytes(mod.Name + ".dll") is not { } file)
			return default;
		using PEReader pe = new(new MemoryStream(file));
		MetadataReader reader = pe.GetMetadataReader();
		int call = 0, height = 0;
		foreach (MemberReferenceHandle handle in reader.MemberReferences)
		{
			MemberReference member = reader.GetMemberReference(handle);
			if (member.Parent.Kind != HandleKind.TypeReference)
				continue;
			TypeReference type = reader.GetTypeReference((TypeReferenceHandle)member.Parent);
			if (!reader.StringComparer.Equals(type.Name, nameof(Main)) ||
			    !reader.StringComparer.Equals(type.Namespace, nameof(Terraria)))
				continue;
			if (reader.StringComparer.Equals(member.Name, "get_" + nameof(Main.UnderworldLayer)))
				call = MetadataTokens.GetToken(handle);
			else if (reader.StringComparer.Equals(member.Name, nameof(Main.maxTilesY)))
				height = MetadataTokens.GetToken(handle);
		}

		return (call, height);
	}

	internal static List<MethodBase> Find(Assembly assembly, Func<MethodBase, byte[], bool> wanted)
	{
		Type?[] types;
		try
		{
			types = assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException exception)
		{
			types = exception.Types; // Types made for a mod that is not enabled are null
		}

		System.Collections.Concurrent.ConcurrentBag<MethodBase> found = new();
		System.Threading.Tasks.Parallel.ForEach(types, type =>
		{
			if (type == null || type.ContainsGenericParameters)
				return;
			try
			{
				foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
				                                              BindingFlags.Static | BindingFlags.Instance |
				                                              BindingFlags.DeclaredOnly))
				{
					if (method.ContainsGenericParameters || method.IsAbstract)
						continue;
					try
					{
						byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
						if (il != null && wanted(method, il))
							found.Add(method);
					}
					catch
					{
						// Methods without a readable body are not callers
					}
				}
			}
			catch
			{
				// The type uses a mod that is not enabled
			}
		});
		return found.ToList();
	}

	/// <summary>If the IL can contain what <see cref="ShiftConstants" /> edits</summary>
	private static bool HasDistance(byte[] il, byte[] height, int min, int max)
	{
		for (int i = 0; i + 10 <= il.Length; i++)
		{
			if (!il.AsSpan(i, height.Length).SequenceEqual(height))
				continue;
			bool possible = il[i + 5] switch
			{
				0x20 => BitConverter.ToInt32(il, i + 6) is var distance && distance >= min && distance <= max, // ldc.i4
				0x1F => il[i + 6] >= min, // ldc.i4.s
				0x6B or 0x6C => true, // conv.r4, conv.r8
				>= 0x0A and <= 0x0D or 0x13 or 0xFE => true, // stloc
				_ => false
			};
			if (possible)
				return true;
		}

		return false;
	}

	/// <summary>Methods where <paramref name="edit" /> finds nothing are not left hooked: hooks stop inlining</summary>
	private static int HookAll(List<MethodBase> methods, Func<ILContext, MethodBase, bool> edit)
	{
		int count = 0;
		foreach (MethodBase method in methods)
		{
			if (!Edited.Add(method))
				continue;
			try
			{
				bool edited = false;
				ILHook hook = new(method, context => edited = edit(context, method));
				if (!edited)
				{
					hook.Dispose();
					continue;
				}

				Hooks.Add(hook);
				count++;
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Debug(
					$"Taller underworld: {method.DeclaringType?.Name}.{method.Name} not edited: {exception.Message}");
			}
		}

		return count;
	}

	/// <summary>
	/// Adds <see cref="RoofAdded" /> or <see cref="FloorAdded" /> to the constant of each <c>Main.maxTilesY - C</c> (also
	/// read from a local, or as a float). Below <see cref="MarginDistance" /> only where the method has longer ones or
	/// reads the underworld height. A height written next to it (<c>new Rectangle(0, Main.maxTilesY - 500, w, 500)</c>)
	/// grows as much, so that the area still reaches the bottom.
	/// </summary>
	private static bool ShiftConstants(ILContext il, int min, int max, MethodBase method)
	{
		HashSet<int> heights = new(), others = new();
		foreach (Instruction instruction in il.Instrs)
			if (instruction.MatchStloc(out int stored))
				(instruction.Previous?.MatchLdsfld<Main>(nameof(Main.maxTilesY)) == true ? heights : others).Add(stored);
			else if (instruction.MatchLdloca(out int referenced))
				others.Add(referenced);
		heights.ExceptWith(others);

		List<(Instruction constant, double distance)> found = new();
		foreach (Instruction instruction in il.Instrs.ToArray())
		{
			if (!instruction.MatchLdsfld<Main>(nameof(Main.maxTilesY)) &&
			    !(instruction.MatchLdloc(out int loaded) && heights.Contains(loaded)))
				continue;
			Instruction? constant = instruction.Next;
			if (constant != null && (constant.MatchConvR4() || constant.MatchConvR8()))
				constant = constant.Next;
			if (constant?.Next?.MatchSub() != true)
				continue;

			double distance;
			if (constant.MatchLdcI4(out int whole))
				distance = whole;
			else if (constant.MatchLdcR4(out float single))
				distance = single;
			else if (!constant.MatchLdcR8(out distance))
				continue;
			if (distance < min || distance > max)
				continue;
			found.Add((constant, distance));
			// Up to the call or constructor that takes the position
			for (Instruction? next = constant.Next?.Next; next != null && next.OpCode.FlowControl == FlowControl.Next &&
			                                              next.OpCode.Code is not (Code.Newobj or Code.Stloc); next = next.Next)
				if (next.MatchLdcI4(out int size) && size == whole && whole != 0 && next.Next?.MatchSub() != true &&
				    next.Previous?.MatchLdsfld<Main>(nameof(Main.maxTilesY)) != true)
				{
					found.Add((next, distance));
					break;
				}
		}

		if (found.TrueForAll(constant => constant.distance < MarginDistance) &&
		    !il.Instrs.Any(i => i.MatchCall<Main>("get_" + nameof(Main.UnderworldLayer))))
			return false;

		bool floor = FloorMethods.Contains(method.DeclaringType?.FullName + "." + method.Name);
		ILCursor cursor = new(il);
		foreach ((Instruction constant, double distance) in found)
		{
			cursor.Goto(constant, MoveType.After);
			cursor.EmitLdsfld(typeof(Underworld).GetField(floor || distance < RoofDistance ? nameof(FloorAdded) : nameof(RoofAdded))!);
			if (constant.MatchLdcR8(out _))
				cursor.EmitConvR8();
			else if (constant.MatchLdcR4(out _))
				cursor.EmitConvR4();
			cursor.EmitAdd();
		}

		return found.Count > 0;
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
