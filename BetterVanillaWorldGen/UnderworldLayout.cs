using Mono.Cecil;
using Terraria.ModLoader.Core;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Mods place their underworld biomes and large structures without knowing each other: Calamity's Brimstone Crag (dungeon
/// side), Spooky's Eye Valley (an edge), The Stars Above's Neon Veil (from 3/4 of the width), Infernum's Providence arena
/// (1076 tiles at the right edge), SOTS's Sanctuary (1180 near an edge), over each other. With two of them or more, the
/// width is shared: each gets a part of it and fills it. The rest is for the ordinary underworld: Remnants' buildings,
/// Calamity's laboratory, Lunar Veil's ruins.
/// </summary>
public class UnderworldLayout : ModSystem
{
	private enum Zone { Crag, EyeValley, NeonVeil, Sanctuary, Open }

	// The arena is a fixed schematic, 42 tiles from the edge
	private const int ArenaWidth = 1076 + 42;

	private static readonly List<IDisposable> Hooks = new();
	private static Dictionary<Zone, (int Left, int Right)>? Zones;

	public override void PostSetupContent()
	{
		if (Passes != null)
			On_WorldGenerator.GenerateWorld += OrderPasses;
		const string crag = "CalamityMod.World.BrimstoneCrag";
		Edit("CalamityMod", crag, "GenCrags", PlaceCrag);
		Edit("CalamityMod", crag, "GenCragsAmbience", PlaceCrag);
		// Infernum replaces the body of Calamity's method
		if (ModLoader.TryGetMod("InfernumMode", out Mod infernum))
		{
			MethodInfo? lab = AssemblyManager.GetLoadableTypes(infernum.Code).Where(type => type.FullName!.Contains("MoveDraedonHellLabHook"))
				.SelectMany(type => type.GetMethods(Any)).FirstOrDefault(method => method.Name.StartsWith("<MoveDraedonHellLab_IL>"));
			Edit(lab, "InfernumMode's Hell Laboratory", PlaceLab);
		}
		else
		{
			Edit("CalamityMod", "CalamityMod.World.DraedonStructures", "PlaceHellLab", PlaceLab);
		}

		const string valley = "Spooky.Content.Generation.SpookyHell";
		Edit("Spooky", valley, "GenerateSpookyHell", PlaceValley);
		Edit("Spooky", valley, "GenerateNoseTemple", PlaceNoseTemple);
		Edit("Stellamod", "Stellamod.WorldG.StellaWorld", "WorldGenSylia", PlaceLab);
		const string sanctuary = "SOTS.WorldgenHelpers.SanctuaryWorldgenHelper";
		if (Method("SOTS", sanctuary, "GenerateSanctuary") is { } generate && Method("SOTS", sanctuary, "get_SideOfWorld") is { } center)
		{
			Hooks.Add(new Hook(generate, PlaceSanctuary));
			Hooks.Add(new Hook(center, (Func<int> orig) => SanctuaryCenter > 0 ? SanctuaryCenter : orig()));
		}
		Edit("Remnants", "Remnants.Content.World.Warrens", "ApplyPass", PlaceBuildings);
		Edit("Remnants", "Remnants.Content.World.Prototypes", "ApplyPass", PlaceBuildings);
		if (Method("StarsAbove", "StarsAbove.Systems.WorldGeneration.NeonVeilSurfacePass", "CreateNeonVeilStructure") is { } building &&
		    Dimensions(building) is { } dimensions)
		{
			GetDimensions = dimensions;
			Hooks.Add(new Hook(building, CollectBuildings));
		}
	}

	private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
	                                 BindingFlags.DeclaredOnly;

	private static MethodInfo? Method(string mod, string type, string name)
	{
		return ModLoader.TryGetMod(mod, out Mod other) ? other.Code.GetType(type)?.GetMethod(name, Any) : null;
	}

	private void Edit(string mod, string type, string name, Action<ILContext> edit)
	{
		if (ModLoader.HasMod(mod))
			Edit(Method(mod, type, name), $"{type}.{name}", edit);
	}

	private void Edit(MethodInfo? method, string name, Action<ILContext> edit)
	{
		try
		{
			if (method == null)
				Mod.Logger.Info($"{name} is not there, the underworld may overlap");
			else
				Hooks.Add(new ILHook(method, il => edit(il)));
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"{name} is not edited, the underworld may overlap: {exception.Message}");
		}
	}

	public override void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Buildings.Clear();
		Zones = null;
		GetDimensions = null;
	}

	public override void ClearWorld()
	{
		Zones = null;
	}

	/// <summary>The columns of a biome, null when mods keep their own places</summary>
	private static (int Left, int Right)? Columns(Zone zone)
	{
		Zones ??= Share(Main.maxTilesX, GenVars.dungeonSide < 0, ModLoader.HasMod("CalamityMod"), ModLoader.HasMod("Spooky"),
			ModLoader.HasMod("StarsAbove"), ModLoader.HasMod("InfernumMode"), ModLoader.HasMod("Remnants"), ModLoader.HasMod("SOTS"));
		return Zones.TryGetValue(zone, out (int, int) columns) ? columns : null;
	}

	private static Dictionary<Zone, (int Left, int Right)> Share(int width, bool dungeonLeft, bool crag, bool valley, bool veil,
		bool arena, bool remnants, bool sanctuary)
	{
		Dictionary<Zone, (int, int)> zones = new();
		int right = arena ? width - ArenaWidth : width;
		// From the side of the dungeon. The smallest ones are what their structures need
		(Zone Zone, bool Present, int Smallest, int Part)[] all =
		{
			(Zone.Crag, crag, 860, 21), (Zone.Open, true, 300, remnants ? 41 : 25), (Zone.NeonVeil, veil, 650, 20),
			(Zone.Sanctuary, sanctuary, 1200, 0), (Zone.EyeValley, valley, 860, 18)
		};
		all = all.Where(zone => zone.Present).ToArray();
		int free = right - all.Sum(zone => zone.Smallest);
		if (free < 0 && sanctuary) // It keeps its own place, over others
			return Share(width, dungeonLeft, crag, valley, veil, arena, remnants, false);
		if (all.Length - 1 + (arena ? 1 : 0) < 2 || free < 0)
			return zones;

		// What is left after the smallest sizes goes to those below their part
		int parts = all.Sum(zone => zone.Part);
		int[] more = all.Select(zone => Math.Max(0, right * zone.Part / parts - zone.Smallest)).ToArray();
		int wanted = Math.Max(1, more.Sum());
		int x = 0;
		for (int i = 0; i < all.Length; i++)
		{
			int index = dungeonLeft ? i : all.Length - 1 - i;
			int end = i == all.Length - 1 ? right : x + all[index].Smallest + (int)((long)free * more[index] / wanted);
			zones[all[index].Zone] = (x, end);
			x = end;
		}

		BigWorldMod.Instance.Logger.Info("Underworld: " + string.Join(", ", zones.Select(zone => $"{zone.Key} {zone.Value.Item1}-{zone.Value.Item2}")) +
		                                 (arena ? $", Providence arena {right}-{width}" : ""));
		return zones;
	}

	/// <summary>It starts 25 tiles from the edge of the world and is a fifth of it wide</summary>
	private static void PlaceCrag(ILContext il)
	{
		ILCursor cursor = new(il);
		if (cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Stsfld && i.Operand is FieldReference { Name: "StartX" }))
			cursor.EmitDelegate((int x) => Columns(Zone.Crag) is { } zone ? zone.Left + 25 : x);
		cursor.Index = 0;
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld(typeof(Main), nameof(Main.maxTilesX)), i => i.MatchLdcI4(5), i => i.MatchDiv()))
			cursor.EmitDelegate((int width) => Columns(Zone.Crag) is { } zone ? zone.Right - zone.Left - 50 : width);
	}

	/// <summary>Where the crag touches an edge of the world</summary>
	public static bool CragAtEdge(bool left)
	{
		return Columns(Zone.Crag) is not { } zone || (left ? zone.Left == 0 : zone.Right == Main.maxTilesX);
	}

	/// <summary>Remnants adds its buildings before the underworld of The Depths, which covers them</summary>
	private static void OrderPasses(On_WorldGenerator.orig_GenerateWorld orig, WorldGenerator self, GenerationProgress progress)
	{
		List<GenPass> passes = (List<GenPass>)Passes!.GetValue(self)!;
		int underworld = passes.FindIndex(pass => pass.Name == "Underworld");
		int building = passes.FindIndex(pass => pass.Name is "[R] Warrens" or "[R] Prototypes");
		if (building >= 0 && underworld > building)
		{
			GenPass pass = passes[underworld];
			passes.RemoveAt(underworld);
			passes.Insert(building, pass);
		}

		orig(self, progress);
	}

	private static readonly FieldInfo? Passes = typeof(WorldGenerator).GetField("_passes", BindingFlags.Instance | BindingFlags.NonPublic);

	private static int ValleyStart, ValleyEnd;

	private static void PlaceValley(ILContext il)
	{
		ILCursor cursor = new(il);

		if (!cursor.TryGotoNext(i => i.OpCode == OpCodes.Stsfld && i.Operand is FieldReference { Name: "StartPosition" }))
			return;
		FieldReference start = (FieldReference)cursor.Next!.Operand;
		if (!cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Stsfld && i.Operand is FieldReference { Name: "BiomeEdge" }))
			return;
		// It goes up to 75 tiles past both
		cursor.EmitLdsfld(start);
		cursor.EmitDelegate((int end, int position) =>
		{
			(ValleyStart, ValleyEnd) = Columns(Zone.EyeValley) is { } zone ? (zone.Left + 80, zone.Right - 80) : (position, end);
			return ValleyEnd;
		});
		cursor.Index++;
		cursor.EmitDelegate(() => ValleyStart);
		cursor.EmitStsfld(start);
		// On the right it fills what is left up to the edge of the world: up to the arena
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld(typeof(Main), nameof(Main.maxTilesX)),
			       i => i.MatchLdcI4(180) || i.MatchLdcI4(20), i => i.MatchSub()))
		{
			cursor.Index -= 2;
			cursor.EmitDelegate((int width) => Columns(Zone.EyeValley)?.Right ?? width);
			cursor.Index += 2;
		}
	}

	/// <summary>Its entrance is 250 tiles from the edge of the world, 180 in the biome</summary>
	private static void PlaceNoseTemple(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(250)))
			cursor.EmitDelegate((int distance) => Columns(Zone.EyeValley) == null ? distance
				: ValleyStart < Main.maxTilesX / 2 ? ValleyStart + 180 : Main.maxTilesX - ValleyEnd + 170);
	}

	private static int SanctuaryCenter;

	/// <summary>Its position is saved with the world, and only chosen here when it is made</summary>
	private static void PlaceSanctuary(Action orig)
	{
		SanctuaryCenter = Columns(Zone.Sanctuary) is { } zone ? (zone.Left + zone.Right) / 2 : 0;
		try
		{
			orig();
			if (SanctuaryCenter > 0)
				SpawnPos?.SetValue(null, SanctuaryCenter);
		}
		finally
		{
			SanctuaryCenter = 0;
		}
	}

	private static FieldInfo? SpawnPos => ModLoader.GetMod("SOTS").Code.GetType("SOTS.WorldgenHelpers.SanctuaryWorldgenHelper")?.GetField("SpawnPos");

	// Calamity's laboratory and Lunar Veil's ruins, made after Remnants filled the open part with buildings
	private const int LabWidth = 160;

	private static int Random(int width)
	{
		(int left, int right) = Columns(Zone.Open)!.Value;
		return WorldGen.genRand.Next(left + 20, Math.Max(left + 21, right - 20 - width));
	}

	/// <summary>All its Next(min, max) but the last one, the height (if there is another)</summary>
	private static void PlaceLab(ILContext il)
	{
		List<Instruction> draws = il.Instrs.Where(i => i.Operand is MethodReference { Name: "Next", Parameters.Count: 2 }).ToList();
		foreach (Instruction draw in draws.Take(Math.Max(1, draws.Count - 1)))
			new ILCursor(il).Goto(draw, MoveType.After).EmitDelegate((int x) =>
			{
				if (Columns(Zone.Open) == null)
					return x;
				// Infernum's does not look at the other structures
				// First the places kept for them at the end of the open part
				for (int tries = 1; tries < 200; tries++)
				{
					x = tries <= 2 ? Columns(Zone.Open)!.Value.Right - 10 - tries * (LabWidth + 10) : Random(LabWidth);
					if (GenVars.structures.CanPlace(new Rectangle(x, Main.maxTilesY - 150, LabWidth, 100)))
						break;
				}

				return x;
			});
	}

	private static int Tries, Left;

	/// <summary>
	/// Remnants looks for a free place in fixed parts of the width, forever, away from where Calamity and The Stars Above
	/// would be: in the open part instead, and it stops when that is full.
	/// </summary>
	private static void PlaceBuildings(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference { Name: "X", DeclaringType.Name: "Rectangle" }))
			throw new InvalidOperationException("no position");
		int position = cursor.Index;
		// while (left > 0): the loop the position is in
		ILCursor loop = new(il);
		int left = -1;
		while (left < 0 && loop.TryGotoNext(i => i.MatchLdloc(out _), i => i.MatchLdcI4(0), i => i.MatchBgt(out _)))
		{
			loop.Next!.Next.Next.MatchBgt(out ILLabel? start);
			if (loop.Index > position && il.Instrs.IndexOf(start!.Target) <= position)
				loop.Next.MatchLdloc(out left);
		}

		if (left < 0)
			throw new InvalidOperationException("no loop");
		cursor.Emit(OpCodes.Ldloca, il.Body.Variables[left]);
		cursor.EmitDelegate(OpenPlace);
		while (cursor.TryGotoNext(MoveType.After, i => i.Operand is MethodReference { Name: "get_calamityEnabled" or "get_starsAboveEnabled" }))
			cursor.EmitDelegate((bool enabled) => enabled && Columns(Zone.Open) == null);
	}

	private delegate int OpenPlaceDelegate(int x, ref int left);

	private static int OpenPlace(int x, ref int left)
	{
		if (Columns(Zone.Open) == null)
			return x;
		if (left != Left)
			Tries = 0;
		Left = left;
		if (++Tries < 20_000)
			return Random(200 + Math.Min(2 * LabWidth + 40, (Columns(Zone.Open)!.Value.Right - Columns(Zone.Open)!.Value.Left) / 4));
		BigWorldMod.Instance.Logger.Info($"Underworld: no place for {left} more buildings of Remnants");
		Tries = left = 0;
		return -1000; // Out of the world: not placed, and the loop ends
	}

	private delegate void CreateBuilding(ref Point16 size, ref int offset, List<string> pool, string name);

	private static readonly List<string> Buildings = new();
	private static MethodInfo? GetDimensions;

	/// <summary>The StructureHelper method it calls: that mod can be loaded, or inside The Stars Above</summary>
	private static MethodInfo? Dimensions(MethodInfo method)
	{
		byte[] il = method.GetMethodBody()!.GetILAsByteArray()!;
		for (int i = 0; i + 5 <= il.Length; i++)
			if (il[i] == 0x28) // call
				try
				{
					if (method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)) is MethodInfo { Name: "GetDimensions" } found)
						return found;
				}
				catch (Exception)
				{
					// The bytes were the middle of another instruction
				}

		return null;
	}

	private static int Width(string building)
	{
		object[] arguments = { "Structures/NeonVeil/" + building, ModLoader.GetMod("StarsAbove"), Point16.Zero, false };
		GetDimensions!.Invoke(null, arguments);
		return ((Point16)arguments[2]).X;
	}

	/// <summary>
	/// The row of buildings is collected, then placed: without some of the ordinary ones when it is too long for its place,
	/// with more of them when there is room left
	/// </summary>
	private static void CollectBuildings(CreateBuilding orig, ref Point16 size, ref int offset, List<string> pool, string name)
	{
		if (Columns(Zone.NeonVeil) is not { } zone)
		{
			orig(ref size, ref offset, pool, name);
			return;
		}

		if (name == "NeonVeilEntranceL")
			Buildings.Clear();
		Buildings.Add(name);
		pool.Remove(name);
		if (name != "NeonVeilEntranceR")
			return;

		int room = zone.Right - zone.Left - 20;
		Dictionary<string, int> widths = Buildings.Distinct().ToDictionary(building => building, Width);
		List<string> ordinary = widths.Keys.Where(building => building.StartsWith("NeonVeilBuilding") || building.StartsWith("NeonVeilSub")).ToList();
		int length = Buildings.Sum(building => widths[building]);
		while (length > room && Buildings.Any(ordinary.Contains))
		{
			string removed = WorldGen.genRand.Next(Buildings.Where(ordinary.Contains).ToList());
			Buildings.RemoveAt(Buildings.LastIndexOf(removed));
			length -= widths[removed];
		}

		// The least used first
		while (ordinary.Where(building => widths[building] <= room - length).OrderBy(building => Buildings.Count(other => other == building))
			       .FirstOrDefault() is { } added)
		{
			Buildings.Insert(WorldGen.genRand.Next(1, Buildings.Count), added);
			length += widths[added];
		}

		offset = zone.Left + 10 + Math.Max(0, (room - length) / 2) - Main.maxTilesX / 2;
		foreach (string building in Buildings)
			orig(ref size, ref offset, pool, building);
		Buildings.Clear();
	}
}
