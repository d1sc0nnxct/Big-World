namespace AdvancedWorldGen.ModHooks;

public class Spooky : ModSystem
{
	private ILHook? Hook;

	private static ILContext.Manipulator GetManipulator(ILContext.Manipulator self)
	{
		return self;
	}

	public override void Load()
	{
		if (ModLoader.TryGetMod("Spooky", out Mod mod) &&
		    mod.TryGetMethod("Spooky.Content.Generation.SpookyHell", "ClearArea",
			    BindingFlags.Public | BindingFlags.Instance,
			    out MethodInfo? methodInfo))
			try
			{
				Hook = new ILHook(methodInfo, GetManipulator(AvoidRight));
			}
			catch (Exception exception)
			{
				Mod.Logger.Warn("Could not apply the Spooky compatibility edit", exception);
			}
	}

	public override void Unload()
	{
		Hook?.Dispose();
	}

	private static void AvoidRight(ILContext ilContext) //Will have to remove when it is implemented
	{
		ILCursor cursor = new(ilContext);
		// Spooky changes over time: if the code isn't there anymore, leave it alone instead of failing to load
		if (!cursor.TryGotoNext(MoveType.Before,
			    instruction => instruction.OpCode == OpCodes.Ble_S && instruction.Next.MatchLdloc(0)))
		{
			AdvancedWorldGenMod.Instance.Logger.Info("Spooky's SpookyHell.ClearArea changed, its compatibility edit is skipped");
			return;
		}

		cursor.Remove();
		cursor.Emit(OpCodes.Blt);
	}
}