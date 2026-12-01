using Mono.Cecil;
using MonoMod.Utils;

namespace AdvancedWorldGen.BetterVanillaWorldGen;

public static partial class Replacer
{
	private static List<ILHook>? Hooks;

	private static void ILReplace(ILContext il)
	{
		ILCursor cursor = new(il);

		Hooks = new List<ILHook>();

		// These edits look for vanilla code shapes; if another mod already rewrote them, skip the edit instead of
		// failing the whole world generation.
		try
		{
			if (OptionHelper.OptionsContains("Celebrationmk10.Painted"))
			{
				cursor.GotoNext(MoveType.After, instruction => instruction.MatchLdstr("Final Cleanup"));
				WorldGenLegacyMethod finalCleanup =
					(WorldGenLegacyMethod)((FieldReference)cursor.Next.Operand).ResolveReflection().GetValue(null);
				Hooks.Add(new ILHook(finalCleanup.Method, CelebrationFinisher));
			}
		}
		catch (Exception exception)
		{
			AdvancedWorldGenMod.Instance.Logger.Warn("Could not apply the Celebrationmk10.Painted edit, another mod probably changed Final Cleanup", exception);
		}

		try
		{
			Hooks.Add(new ILHook(
				typeof(WorldGen).GetMethod("FinishTenthAnniversaryWorld", BindingFlags.NonPublic | BindingFlags.Static),
				CelebrationPaint));
		}
		catch (Exception exception)
		{
			AdvancedWorldGenMod.Instance.Logger.Warn("Could not apply the Celebrationmk10 paint edit", exception);
		}
	}

	private static void ILUnreplace()
	{
		if (Hooks != null)
			foreach (ILHook ilHook in Hooks)
				ilHook.Dispose();

		IL_WorldGen.AddGenPasses -= ILReplace;
		Hooks = null;
	}

	private static void CelebrationFinisher(ILContext il)
	{
		if (WorldGen.tenthAnniversaryWorldGen)
			return;
		ILCursor cursor = new(il);
		cursor.GotoNext(instruction => instruction.MatchCall(typeof(WorldGen), "FinishTenthAnniversaryWorld"));
		List<ILLabel> ilLabels = new();
		while (!cursor.Prev.MatchCall(typeof(WorldGen), "FinishNoTraps"))
		{
			cursor.GotoPrev();
			ilLabels.AddRange(cursor.IncomingLabels);
			cursor.Remove();
		}

		foreach (ILLabel ilLabel in ilLabels)
		{
			cursor.MarkLabel(ilLabel);
		}
	}

	private static void CelebrationPaint(ILContext il)
	{
		ILCursor cursor = new(il);
		bool celebration = OptionHelper.OptionsContains("Celebrationmk10");
		bool painting = OptionHelper.OptionsContains("Celebrationmk10.Painted");
		if (!(painting ^ celebration))
			return;

		if (celebration)
		{
			cursor.GotoNext(instruction => instruction.MatchLdcI4(24));
			cursor.DeleteUntil(instruction => instruction.MatchLdsfld(typeof(WorldGen), nameof(WorldGen.getGoodWorldGen)));
		}
		else
		{
			cursor.GotoNext(instruction => instruction.MatchLdsfld(typeof(WorldGen), nameof(WorldGen.getGoodWorldGen)));
			cursor.DeleteUntil(instruction => instruction.MatchLdcI4(24));
			cursor.GotoNext(instruction => instruction.MatchLdsfld(typeof(WorldGen), nameof(WorldGen.getGoodWorldGen)));
			cursor.DeleteUntil(instruction => instruction.MatchRet());
		}
	}
}