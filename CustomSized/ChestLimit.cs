using Emit = System.Reflection.Emit;

namespace BigWorld.CustomSized;

/// <summary>
/// A world holds at most 8000 chests, a number written in the code of the game and of every mod. Huge worlds need more:
/// mods then fail to place theirs (Calamity's shrines, Draedon labs...). The array of chests is made bigger, and every
/// method of the game and of the mods that has the number 8000 and uses chests gets the new limit instead.
/// Worlds are saved with a 16 bits count of chests: at most 32767. A world with more than 8000 chests needs this mod to
/// load.
/// </summary>
public class ChestLimit : ModSystem
{
	public const int Vanilla = 8000;
	public const int Limit = 32000;

	private static readonly List<ILHook> Hooks = new();

	public override void Load()
	{
		FieldInfo chest = typeof(Main).GetField(nameof(Main.chest))!;
		FieldInfo maxChests = typeof(Main).GetField(nameof(Main.maxChests))!;
		List<MethodBase> methods = new();
		foreach (Assembly assembly in ModLoader.Mods.Select(mod => mod.Code).Prepend(typeof(Main).Assembly)
			         .Where(assembly => assembly != null).Distinct())
			methods.AddRange(Underworld.Find(assembly, (method, il) => UsesChestLimit(method, il, chest, maxChests)));

		int count = 0;
		foreach (MethodBase method in methods)
			try
			{
				int edited = 0;
				ILHook hook = new(method, il =>
				{
					ILCursor cursor = new(il);
					while (cursor.TryGotoNext(i => i.MatchLdcI4(Vanilla) || i.MatchLdsfld(typeof(Main), nameof(Main.maxChests))))
					{
						// Main.maxChests is readonly: its reads become the number
						cursor.Next!.OpCode = OpCodes.Ldc_I4;
						cursor.Next.Operand = Limit;
						edited++;
					}
				});
				if (edited == 0)
				{
					hook.Dispose();
					continue;
				}

				Hooks.Add(hook);
				count++;
			}
			catch (Exception exception)
			{
				Mod.Logger.Debug($"Chest limit: {method.DeclaringType?.FullName}.{method.Name} not edited: {exception.Message}");
			}

		Array.Resize(ref Main.chest, Limit);
		Mod.Logger.Info($"Chest limit: {Limit} instead of {Vanilla}, in {count} methods of the game and of the mods");
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		Array.Resize(ref Main.chest, Vanilla);
	}

	/// <summary>Operand size of each opcode, for walking IL instruction by instruction</summary>
	private static readonly Dictionary<short, Emit.OpCode> Codes = typeof(Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
		.Select(field => (Emit.OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

	/// <summary>Main.maxChests, or ldc.i4 8000 in a method that reads Main.chest or uses the Chest type</summary>
	private static bool UsesChestLimit(MethodBase method, byte[] il, FieldInfo chest, FieldInfo maxChests)
	{
		bool limit = false, chests = method.DeclaringType == typeof(Chest);
		for (int i = 0; i < il.Length;)
		{
			short value = il[i] == 0xFE && i + 1 < il.Length ? (short)(0xFE00 | il[i + 1]) : il[i];
			if (!Codes.TryGetValue(value, out Emit.OpCode code))
				return false; // Not IL this walker understands
			i += code.Size;
			int size = code.OperandType switch
			{
				Emit.OperandType.InlineNone => 0,
				Emit.OperandType.ShortInlineBrTarget or Emit.OperandType.ShortInlineI or Emit.OperandType.ShortInlineVar => 1,
				Emit.OperandType.InlineVar => 2,
				Emit.OperandType.InlineI8 or Emit.OperandType.InlineR => 8,
				Emit.OperandType.InlineSwitch when i + 4 <= il.Length => 4 + 4 * BitConverter.ToInt32(il, i),
				_ => 4,
			};
			if (i + size > il.Length)
				return false;
			if (code == Emit.OpCodes.Ldc_I4 && BitConverter.ToInt32(il, i) == Vanilla)
				limit = true;
			// Fields always (Main.maxChests), methods only to know if it uses chests
			else if (code.OperandType == Emit.OperandType.InlineField || code.OperandType == Emit.OperandType.InlineMethod && !chests)
				try
				{
					MemberInfo? member = method.Module.ResolveMember(BitConverter.ToInt32(il, i),
						method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null,
						method.IsGenericMethod ? method.GetGenericArguments() : null);
					if (member == maxChests)
						return true;
					if (member == chest || member?.DeclaringType == typeof(Chest))
						chests = true;
				}
				catch
				{
					// A member of a mod that is not enabled
				}

			i += size;
		}

		return limit && chests;
	}
}
