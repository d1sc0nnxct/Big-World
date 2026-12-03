using Mono.Cecil;
using Mono.Collections.Generic;

namespace BigWorld.CustomSized;

/// <summary>
/// Multiplayer on worlds wider (or taller) than 32767 tiles. Vanilla sends tile coordinates as 16 bit values and reads
/// them back signed, so x = 40000 arrived as -25536: the client got a negative world width and never finished joining.
/// The bytes sent are already right (40000 fits in 16 unsigned bits); only the reads are edited, so servers and
/// clients without the fix exchange exactly the same data as before.
/// <para />
/// A coordinate read is a ReadInt16 whose value (directly or through a local) ends up in a coordinate field
/// (maxTilesX, spawnTileX, homeTileX, x, y...) or in a parameter named x, y, i, j, tileX... (Main.tile[x, y],
/// Sign.ReadSign(i, j), WorldGen.PlaceTile(i, j)...). Other values (types, styles, ids) are left signed.
/// </summary>
public class WideWorldNetwork : ModSystem
{
	private static readonly HashSet<string> CoordinateFields = new()
	{
		"maxTilesX", "maxTilesY", "spawnTileX", "spawnTileY", "SpawnX", "SpawnY", "homeTileX", "homeTileY",
		"x", "y", "X", "Y"
	};

	private static readonly HashSet<string> CoordinateNames = new()
	{
		"x", "y", "i", "j", "X", "Y", "tileX", "tileY", "startX", "startY", "endX", "endY", "x1", "y1", "x2", "y2"
	};

	private static readonly List<IDisposable> Hooks = new();

	/// <summary>The value read as signed 16 bits, back to unsigned. -1 (0xFFFF) stays the "none" marker.</summary>
	public static int Fix(int value)
	{
		return value == -1 ? -1 : (ushort)value;
	}

	public override void Load()
	{
		Add(typeof(MessageBuffer).GetMethod(nameof(MessageBuffer.GetData)));
		Add(typeof(NetMessage).GetMethod(nameof(NetMessage.DecompressTileBlock_Inner)));
		// Gem locks, trip wires and trapped chests
		if (ModLoader.TryGetMod("ThoriumMod", out Mod thorium) && thorium.Code.GetType("ThoriumMod.ThoriumNetHandler") is { } handler)
			foreach (string name in new[] { "ToggleGemLockAction", "TripWireGemLockAction", "TriggerTrappedChestAction" })
				Add(handler.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
	}

	public override void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	private void Add(MethodBase? method)
	{
		if (method == null)
			return;
		try
		{
			Hooks.Add(new ILHook(method, il => FixCoordinateReads(il, method.Name)));
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"Worlds wider than 32767: {method.Name} not edited, joining them may fail: {exception.Message}");
		}
	}

	private void FixCoordinateReads(ILContext il, string name)
	{
		MethodInfo readInt16 = typeof(BinaryReader).GetMethod(nameof(BinaryReader.ReadInt16))!;
		MethodInfo fix = typeof(WideWorldNetwork).GetMethod(nameof(Fix))!;
		Collection<Instruction> body = il.Instrs;

		List<Instruction> reads = new();
		HashSet<int> shortLocals = new();
		List<string> found = new();
		foreach (Instruction read in body.Where(i => i.MatchCallOrCallvirt(readInt16)).ToList())
		{
			string? use = CoordinateUse(body, body.IndexOf(read) + 1, out int local);
			if (use == null && local >= 0)
				// Stored in a local: a coordinate if any load of it is used as one
				for (int i = 0; i < body.Count && use == null; i++)
					if (body[i].MatchLdloc(local))
						use = CoordinateUse(body, i + 1, out _);
			if (use == null)
				continue;
			reads.Add(read);
			found.Add(use);
			if (local >= 0 && il.Body.Variables[local].VariableType.MetadataType == MetadataType.Int16)
				shortLocals.Add(local);
		}

		ILCursor cursor = new(il);
		foreach (Instruction read in reads)
		{
			cursor.Goto(read, MoveType.After);
			cursor.EmitCall(fix);
		}

		// A short local truncates the value again: fix it on every load too
		foreach (int local in shortLocals)
		{
			cursor.Index = 0;
			while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdloc(local)))
				cursor.EmitCall(fix);
		}

		BigWorldMod.Instance.Logger.Debug(
			$"Worlds wider than 32767: {reads.Count} coordinate reads fixed in {name} ({string.Join(", ", found)})");
	}

	/// <summary>
	/// Follows the value on top of the stack at <paramref name="start" /> to the instruction that consumes it. Returns
	/// the parameter or field name when that is a coordinate, null otherwise; <paramref name="local" /> is the local it
	/// is stored into, -1 if none.
	/// </summary>
	private static string? CoordinateUse(Collection<Instruction> body, int start, out int local)
	{
		local = -1;
		int depth = 0; // values pushed above ours
		for (int i = start; i < body.Count; i++)
		{
			Instruction instruction = body[i];
			if (instruction.OpCode.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return
			    or FlowControl.Throw)
				return null;
			int pops = Pops(instruction);
			if (pops < 0)
				return null;
			if (pops <= depth)
			{
				depth += Pushes(instruction) - pops;
				continue;
			}

			// Consumed by this instruction, as its (pops - 1 - depth)th operand
			if (instruction.MatchStloc(out int stored))
			{
				local = stored;
				return null;
			}

			if (instruction.OpCode.Code is Code.Conv_I2 or Code.Conv_I4 or Code.Conv_U2 or Code.Conv_U4 or Code.Dup && depth == 0)
				continue;
			if (instruction.Operand is FieldReference field && instruction.OpCode.Code is Code.Stfld or Code.Stsfld)
				return CoordinateFields.Contains(field.Name) ? field.Name : null;
			if (instruction.Operand is MethodReference method &&
			    instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj)
			{
				int argument = pops - 1 - depth - (method.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0);
				if (argument < 0 || argument >= method.Parameters.Count)
					return null;
				string parameter = method.Parameters[argument].Name;
				return CoordinateNames.Contains(parameter) ? $"{method.Name}({parameter})" : null;
			}

			return null;
		}

		return null;
	}

	private static int Pops(Instruction instruction)
	{
		if (instruction.Operand is MethodReference method &&
		    instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj)
			return method.Parameters.Count + (method.HasThis && instruction.OpCode.Code != Code.Newobj ? 1 : 0);
		return instruction.OpCode.StackBehaviourPop switch
		{
			StackBehaviour.Pop0 => 0,
			StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
			StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8
				or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1
				or StackBehaviour.Popref_popi => 2,
			StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8
				or StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8
				or StackBehaviour.Popref_popi_popref => 3,
			_ => -1
		};
	}

	private static int Pushes(Instruction instruction)
	{
		if (instruction.Operand is MethodReference method &&
		    instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj)
			return instruction.OpCode.Code == Code.Newobj || method.ReturnType.MetadataType != MetadataType.Void ? 1 : 0;
		return instruction.OpCode.StackBehaviourPush switch
		{
			StackBehaviour.Push0 => 0,
			StackBehaviour.Push1_push1 => 2,
			_ => 1
		};
	}
}
