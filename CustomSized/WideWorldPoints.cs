using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace BigWorld.CustomSized;

/// <summary>
/// Tile entities (pylons, item frames, training dummies, logic sensors...), wires and the other things vanilla stores as a
/// <see cref="Point16" /> on worlds wider (or taller) than 32767 tiles. Its fields are signed 16 bits: 40000 is read back
/// as -25536. The bits are right, so equality, dictionaries, saves and packets work; the vanilla methods that read the
/// fields are edited to read them unsigned.
/// <para />
/// Other mods that read the fields themselves still see negative positions.
/// </summary>
public class WideWorldPoints : ModSystem
{
	// Kept referenced: a hook that gets garbage collected is undone
	private static readonly List<ILHook> Hooks = new();
	private static bool Applied;

	/// <summary>IL bytes: the compiler does not inline bigger methods</summary>
	private const int SmallMethod = 100;

	/// <summary>
	/// Points can also be offsets (tile object origins...): small negative values are. The widest world, 65400 tiles, starts
	/// at -136 when its positions are read signed, so there is no overlap.
	/// </summary>
	public static int Fix(int value)
	{
		return value < -128 ? (ushort)value : value;
	}

	/// <summary>Only once a world needs it: the first time takes a few seconds</summary>
	public static void Check()
	{
		if (Applied || (Main.maxTilesX <= short.MaxValue && Main.maxTilesY <= short.MaxValue))
			return;
		Applied = true;
		Apply();
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Applied = false;
	}

	/// <summary>Not positions (shapes go past -128), or looked up for every tile framed</summary>
	private static bool Skipped(MethodBase method)
	{
		Type type = method.DeclaringType!;
		Type outer = type;
		while (outer.DeclaringType != null)
			outer = outer.DeclaringType;
		return outer.Namespace == "Terraria.WorldBuilding" || outer == typeof(WorldGen) ||
		       outer == typeof(TileObjectPreviewData) || outer.Name == "LiquidEdgeRenderer" ||
		       (outer == typeof(Framing) && method.Name != nameof(Framing.GetTileSafely)) ||
		       (outer == typeof(Point16) && method.Name != nameof(Point16.Max));
	}

	private static void Apply()
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		List<MethodBase> readers = Find(new[] { Token(0x7B, typeof(Point16).GetField(nameof(Point16.X))!),
			Token(0x7B, typeof(Point16).GetField(nameof(Point16.Y))!) }).Where(method => !Skipped(method)).ToList(); // ldfld

		// Already compiled code can have small methods inlined in it: their callers are compiled again too
		byte[][] calls = readers.Where(method => method.GetMethodBody()!.GetILAsByteArray()!.Length <= SmallMethod)
			.SelectMany(method => new[] { Token(0x28, method), Token(0x6F, method) }).ToArray(); // call, callvirt
		List<MethodBase> methods = readers.Union(Find(calls)).ToList();

		// A method that is hooked is never inlined again, but the first ones are compiled before the last ones are hooked
		foreach (MethodBase method in methods)
			Edit(method)?.Dispose();
		foreach (MethodBase method in methods)
			if (Edit(method) is { } hook)
				Hooks.Add(hook);

		BigWorldMod.Instance.Logger.Info(
			$"Worlds wider than 32767: {Hooks.Count} vanilla methods read points unsigned ({stopwatch.ElapsedMilliseconds} ms)");
		stopwatch.Restart();
		int edited = Hooks.Count;
		foreach (Mod mod in ModLoader.Mods)
			if (mod.Code != null)
				FixTileReads(mod);
		BigWorldMod.Instance.Logger.Info(
			$"Worlds wider than 32767: {Hooks.Count - edited} methods of mods read tiles with 32 bit positions ({stopwatch.ElapsedMilliseconds} ms)");
	}

	/// <summary>
	/// Mods read the tile under a position with <c>Main.tile[position.ToTileCoordinates16()]</c>: a position past 32767 does
	/// not fit in 16 bits (past 65535 not even unsigned). Both calls are swapped for their 32 bit versions.
	/// </summary>
	private static void FixTileReads(Mod mod)
	{
		MethodInfo to16 = typeof(Utils).GetMethod(nameof(Utils.ToTileCoordinates16), new[] { typeof(Vector2) })!;
		MethodInfo to32 = typeof(Utils).GetMethod(nameof(Utils.ToTileCoordinates), new[] { typeof(Vector2) })!;
		(MethodInfo from, MethodInfo to)[] reads =
		{
			(typeof(Tilemap).GetMethod("get_Item", new[] { typeof(Point16) })!, typeof(Tilemap).GetMethod("get_Item", new[] { typeof(Point) })!),
			(typeof(Framing).GetMethod(nameof(Framing.GetTileSafely), new[] { typeof(Point16) })!,
				typeof(Framing).GetMethod(nameof(Framing.GetTileSafely), new[] { typeof(Point) })!)
		};

		// The mod calls the game's methods through its own tokens
		Module module = mod.Code.ManifestModule;
		Dictionary<MethodBase, int> tokens = new();
		for (int row = 1;; row++)
		{
			try
			{
				if (module.ResolveMember(0x0A000000 | row) is MethodBase member)
					tokens.TryAdd(member, 0x0A000000 | row);
			}
			catch (ArgumentOutOfRangeException)
			{
				break; // Past the last reference
			}
			catch (Exception)
			{
				// A reference to a mod that is not loaded
			}
		}

		if (!tokens.TryGetValue(to16, out int to16Token))
			return;
		byte[][] patterns = reads.Where(read => tokens.ContainsKey(read.from))
			.Select(read => Call(to16Token).Concat(Call(tokens[read.from])).ToArray()).ToArray();
		if (patterns.Length == 0)
			return;

		foreach (MethodBase method in Underworld.Find(mod.Code, (_, il) => patterns.Any(pattern => il.AsSpan().IndexOf(pattern) >= 0)))
		{
			try
			{
				Hooks.Add(new ILHook(method, il =>
				{
					ILCursor cursor = new(il);
					foreach ((MethodInfo from, MethodInfo to) in reads)
					{
						cursor.Index = 0;
						while (cursor.TryGotoNext(i => i.MatchCall(to16), i => i.MatchCall(from)))
						{
							cursor.Next!.Operand = il.Import(to32);
							cursor.Next.Next.Operand = il.Import(to);
						}
					}
				}));
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Warn($"{mod.Name}: {method.DeclaringType?.Name}.{method.Name} not edited: {exception.Message}");
			}
		}
	}

	private static byte[] Call(int token)
	{
		return new byte[] { 0x28, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
	}

	private static ILHook? Edit(MethodBase method)
	{
		try
		{
			return new ILHook(method, FixReads);
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn(
				$"Worlds wider than 32767: {method.DeclaringType?.Name}.{method.Name} not edited: {exception.Message}");
			return null;
		}
	}

	private static byte[] Token(byte opCode, MemberInfo member)
	{
		int token = member.MetadataToken;
		return new[] { opCode, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
	}

	/// <summary>The vanilla methods whose IL has one of these instructions</summary>
	private static List<MethodBase> Find(byte[][] instructions)
	{
		ConcurrentBag<MethodBase> found = new();
		Parallel.ForEach(typeof(Main).Assembly.GetTypes(), type =>
		{
			if (type.ContainsGenericParameters)
				return;
			const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
			                           BindingFlags.Instance | BindingFlags.DeclaredOnly;
			foreach (MethodBase method in type.GetMethods(flags).Concat<MethodBase>(type.GetConstructors(flags)))
			{
				if (method.ContainsGenericParameters || method.IsAbstract)
					continue;
				try
				{
					byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
					if (il != null && instructions.Any(instruction => il.AsSpan().IndexOf(instruction) >= 0))
						found.Add(method);
				}
				catch (Exception)
				{
					// Methods without a readable body do not read anything
				}
			}
		});
		return found.ToList();
	}

	private static void FixReads(ILContext il)
	{
		MethodInfo fix = typeof(WideWorldPoints).GetMethod(nameof(Fix))!;
		ILCursor cursor = new(il);
		HashSet<int> shortLocals = new();
		while (cursor.TryGotoNext(MoveType.After,
			       i => i.MatchLdfld<Point16>(nameof(Point16.X)) || i.MatchLdfld<Point16>(nameof(Point16.Y))))
		{
			if (cursor.Next.MatchStloc(out int local) &&
			    il.Body.Variables[local].VariableType.MetadataType == Mono.Cecil.MetadataType.Int16)
				shortLocals.Add(local);
			cursor.EmitCall(fix);
		}

		// A short local makes the value signed again: fixed every time it is read too
		foreach (int local in shortLocals)
		{
			cursor.Index = 0;
			while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdloc(local)))
				cursor.EmitCall(fix);
		}
	}
}
