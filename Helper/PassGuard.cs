namespace BigWorld.Helper;

/// <summary>
/// "Continue when another mod's step fails": the rest of the step is skipped. Also for steps that refuse to generate,
/// like the Safeguard of Remnants.
/// </summary>
public class PassGuard : ModSystem
{
	private static ILHook? Hook;

	public override void Load()
	{
		// Nobody is connected while a server generates its world. Structures placed then send their tiles, which fails when
		// they are too big for a packet (Remnants)
		MethodInfo? send = typeof(NetMessage).GetMethod(nameof(NetMessage.SendData));
		if (Main.dedServ && send != null)
			Hook = new ILHook(send, il =>
			{
				ILCursor cursor = new(il);
				ILLabel start = cursor.DefineLabel();
				// Not WorldGen.generatingWorld, only set by the world creation of the client
				cursor.EmitDelegate(() => WorldGenerator.CurrentGenerationProgress != null);
				cursor.EmitBrfalse(start);
				cursor.EmitRet();
				cursor.MarkLabel(start);
			});
	}

	public override void Unload()
	{
		Hook?.Dispose();
		Hook = null;
	}

	/// <summary>It stays when the generation failed</summary>
	public override void ClearWorld()
	{
		if (Main.dedServ)
			WorldGenerator.CurrentGenerationProgress = null;
	}

	public static void Apply(GenPass pass, GenerationProgress progress, GameConfiguration configuration)
	{
		TryApply(pass, progress, configuration);
	}

	/// <summary>False when the pass failed and was skipped</summary>
	public static bool TryApply(GenPass pass, GenerationProgress progress, GameConfiguration configuration)
	{
		try
		{
			pass.Apply(progress, configuration);
			return true;
		}
		catch (Exception exception) when (WorldgenSettings.Instance.SkipFailingSteps && !PassControl.IsSkip(exception) &&
		                                  !BigWorldMod.Instance.UIChanger.Aborting &&
		                                  Replacer.PassOwner(pass) is var owner && owner != "Terraria" &&
		                                  owner != BigWorldMod.Instance.DisplayNameClean)
		{
			BigWorldMod.Instance.Logger.Error($"Step \"{pass.Name}\" of {owner} failed and is skipped (mod config)", exception);
			return false;
		}
	}
}
