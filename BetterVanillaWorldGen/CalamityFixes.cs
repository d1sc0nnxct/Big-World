namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// For Calamity's world generation.
/// <para />
/// It removes stray tiles of the Sulphurous Sea and the Abyss by walking, from every tile, all the tiles connected
/// to it, up to a limit (432 tiles in the sea): minutes on wide worlds. The tiles already found to be in an area bigger
/// than the limit are remembered here, so each area is walked about once. Same result, except that the Abyss can keep
/// an area that was a little over the limit before its own cleanup removed some of its tiles.
/// <para />
/// Its Brimstone Crags stop 25 tiles before the edge of the world: these columns are filled.
/// </summary>
public class CalamityFixes : ModSystem
{
	private static readonly List<IDisposable> Hooks = new();

	/// <summary>One bit per tile, for each edited method</summary>
	private static readonly List<ulong[]?> Big = new();

	private static int Depth;
	private static bool Found;

	public override void PostSetupContent()
	{
		if (!ModLoader.TryGetMod("CalamityMod", out Mod calamity))
			return;
		// The last step. Not GenAllCragsStuff, small enough to be inlined where a hook does not reach
		MethodInfo? crags = calamity.Code.GetType("CalamityMod.World.BrimstoneCrag")?.GetMethod("GenCragsAmbience",
			BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
		if (crags != null)
			Hooks.Add(new Hook(crags, FillCragsEdge));
		MethodInfo? cleanup = calamity.Code.GetType("CalamityMod.World.Abyss")?.GetMethod("AbyssCleanup",
			BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
		AbyssBlocks = new[] { "SulphurousShale", "AbyssGravel", "PyreMantle", "Voidstone" }
			.Select(name => calamity.TryFind(name, out ModTile tile) ? tile.Type : -1).ToArray();
		if (cleanup != null && AbyssBlocks.All(type => type >= 0))
			try
			{
				Hooks.Add(new ILHook(cleanup, OnlyAbyssBlocks));
			}
			catch (Exception exception)
			{
				Mod.Logger.Warn($"Abyss.AbyssCleanup is not sped up: {exception.Message}");
			}

		// Infernum has its own Abyss, with the same cleanup
		Type?[] types =
		{
			calamity.Code.GetType("CalamityMod.World.SulphurousSea"), calamity.Code.GetType("CalamityMod.World.Abyss"),
			ModLoader.TryGetMod("InfernumMode", out Mod infernum) ? infernum.Code.GetType("InfernumMode.Content.WorldGeneration.CustomAbyss") : null
		};
		foreach (Type? type in types)
		foreach (MethodInfo method in type?.GetMethods(
			         BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) ?? Array.Empty<MethodInfo>())
		{
			Type[] parameters = method.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
			if (!method.Name.Contains("g__getAttachedPoints") || parameters.Length < 3 || parameters[0] != typeof(int) ||
			    parameters[1] != typeof(int) || parameters[2] != typeof(List<Point>))
				continue;
			try
			{
				Hooks.Add(new ILHook(method, Edit));
			}
			catch (Exception exception)
			{
				Mod.Logger.Warn($"{type!.Name}.{method.Name} is not sped up: {exception.Message}");
			}
		}
	}

	public override void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Big.Clear();
	}

	public override void ClearWorld()
	{
		Forget();
	}

	/// <summary>Also before a pass, which can be repeated</summary>
	public static void Forget()
	{
		for (int i = 0; i < Big.Count; i++)
			Big[i] = null;
	}

	public override void PostWorldGen()
	{
		Forget();
	}

	private void Edit(ILContext il)
	{
		ILCursor cursor = new(il);
		int limit = 0;
		if (!cursor.TryGotoNext(i => i.MatchCallvirt<List<Point>>("get_Count"), i => i.MatchLdcI4(out limit)))
		{
			Mod.Logger.Info($"{il.Method.Name} changed, it is not sped up");
			return;
		}

		int index = Big.Count;
		Big.Add(null);
		cursor.Goto(0);
		ILLabel start = cursor.DefineLabel();
		cursor.EmitLdarg0();
		cursor.EmitLdarg1();
		cursor.EmitLdarg2();
		cursor.EmitLdcI4(index);
		cursor.EmitDelegate(Skip);
		cursor.EmitBrfalse(start);
		cursor.EmitRet();
		cursor.MarkLabel(start);
		while (cursor.TryGotoNext(MoveType.AfterLabel, i => i.MatchRet()))
		{
			cursor.EmitLdarg2();
			cursor.EmitLdcI4(index);
			cursor.EmitLdcI4(limit);
			cursor.EmitDelegate(Leave);
			cursor.Index++;
		}
	}

	private static int[] AbyssBlocks = Array.Empty<int>();
	private static readonly List<Point> NoPoints = new();

	/// <summary>
	/// The Abyss's cleanup walks the tiles attached to every tile of the world (382 million on 32000x12000), through the
	/// hook above: a quarter of an hour. Only its 4 Abyss blocks start a walk; for any other tile it finds nothing and does
	/// nothing, so it is not called for them (same result)
	/// </summary>
	private void OnlyAbyssBlocks(ILContext il)
	{
		ILCursor cursor = new(il);
		int list = 0, x = 0, y = 0;
		if (!cursor.TryGotoNext(MoveType.Before, i => i.MatchNewobj<List<Point>>(), i => i.MatchStloc(out list),
			    i => i.MatchLdloc(out x), i => i.MatchLdloc(out y), i => i.MatchLdloc(list), i => i.MatchLdloca(out _),
			    i => i.MatchCall(out Mono.Cecil.MethodReference method) && method.Name.Contains("getAttachedPoints")))
		{
			Mod.Logger.Info("Abyss.AbyssCleanup changed, it is not sped up");
			return;
		}

		ILLabel walk = cursor.DefineLabel(), after = cursor.DefineLabel();
		cursor.EmitLdloc(x);
		cursor.EmitLdloc(y);
		cursor.EmitDelegate(IsAbyssBlock);
		cursor.EmitBrtrue(walk);
		cursor.EmitDelegate(() => NoPoints); // Only its Count is read
		cursor.EmitStloc(list);
		cursor.EmitBr(after);
		cursor.MarkLabel(walk);
		cursor.Index += 7;
		cursor.MarkLabel(after);
	}

	private static bool IsAbyssBlock(int x, int y)
	{
		Tile tile = Main.tile[x, y];
		return tile.HasTile && Array.IndexOf(AbyssBlocks, (int)tile.TileType) >= 0;
	}

	private static void FillCragsEdge(Action orig)
	{
		orig();
		const int margin = 25;
		bool left = GenVars.dungeonX < Main.maxTilesX / 2; // Like Calamity
		if (!UnderworldLayout.CragAtEdge(left))
			return;
		for (int i = 0; i < margin; i++)
		for (int y = Underworld.Layer; y < Main.maxTilesY; y++)
		{
			int to = left ? i : Main.maxTilesX - 1 - i, from = left ? 2 * margin - i : Main.maxTilesX - 1 - 2 * margin + i;
			Tile tile = Main.tile[to, y];
			tile.CopyFrom(Main.tile[from, y]);
			if (Main.tileFrameImportant[tile.TileType])
				tile.HasTile = false; // Parts of objects
			tile.Slope = SlopeType.Solid;
			tile.IsHalfBlock = false;
		}
	}

	/// <summary>The first call for a tile has an empty list, the calls made by that one do not</summary>
	private static bool Skip(int x, int y, List<Point> points, int index)
	{
		if (points.Count == 0)
		{
			Depth = 0;
			Found = false;
		}

		if (!Found && WorldGen.InWorld(x, y) && Big[index] is { } big)
		{
			long bit = (long)y * Main.maxTilesX + x;
			Found = (big[bit >> 6] & 1UL << (int)(bit & 63)) != 0;
		}

		if (Found)
			return true;
		Depth++;
		return false;
	}

	private static void Leave(List<Point> points, int index, int limit)
	{
		if (--Depth != 0 || !Found && points.Count <= limit)
			return;
		ulong[] big = Big[index] ??= new ulong[((long)Main.maxTilesX * Main.maxTilesY + 63) / 64];
		foreach (Point point in points)
		{
			if (!WorldGen.InWorld(point.X, point.Y))
				continue;
			long bit = (long)point.Y * Main.maxTilesX + point.X;
			big[bit >> 6] |= 1UL << (int)(bit & 63);
		}

		// Callers ignore an empty list like one over the limit
		if (Found)
			points.Clear();
	}
}
