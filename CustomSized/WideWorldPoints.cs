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
