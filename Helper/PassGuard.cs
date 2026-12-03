namespace BigWorld.Helper;

/// <summary>
/// "Continue when another mod's step fails" and "Ignore mods that refuse to generate" (the Safeguard of Remnants): the
/// rest of the step is skipped.
/// </summary>
public class PassGuard : ModSystem
{
	private static ILHook? Hook;
	private static Hook? PostWorldGenHook;

	private static readonly FieldInfo? Systems = typeof(SystemLoader).GetField("Systems", BindingFlags.Static | BindingFlags.NonPublic);

	public override void Load()
	{
		// Nobody is connected while a server generates or loads its world. Structures placed then send their tiles, which
		// fails when they are too big for a packet (Remnants); mods send world data on load before others can (VitalityMod
		// with Stellamod failed the load)
		MethodInfo? send = typeof(NetMessage).GetMethod(nameof(NetMessage.SendData));
		if (Main.dedServ && send != null)
			Hook = new ILHook(send, il =>
			{
				ILCursor cursor = new(il);
				ILLabel start = cursor.DefineLabel();
				// Not WorldGen.generatingWorld, only set by the world creation of the client
				cursor.EmitDelegate(() => WorldGenerator.CurrentGenerationProgress != null || !Netplay.HasClients);
				cursor.EmitBrfalse(start);
				cursor.EmitRet();
				cursor.MarkLabel(start);
			});
		if (Systems != null && typeof(SystemLoader).GetMethod(nameof(SystemLoader.PostWorldGen)) is { } postWorldGen)
			PostWorldGenHook = new Hook(postWorldGen, GuardPostWorldGen);
	}

	public override void Unload()
	{
		Hook?.Dispose();
		Hook = null;
		PostWorldGenHook?.Dispose();
		PostWorldGenHook = null;
	}

	/// <summary>
	/// What mods do after the generation is not a step: one failing lost the whole world (SOTS filling the chests of a
	/// village whose step failed). With "Continue when another mod's step fails", it is skipped like a step.
	/// </summary>
	private static void GuardPostWorldGen(Action orig)
	{
		if (!WorldgenSettings.Instance.SkipFailingSteps || Systems!.GetValue(null) is not List<ModSystem> systems)
		{
			orig();
			return;
		}

		foreach (ModSystem system in systems.ToArray())
			try
			{
				system.PostWorldGen();
			}
			catch (Exception exception) when (system.Mod != BigWorldMod.Instance && !BigWorldMod.Instance.UIChanger.Aborting)
			{
				BigWorldMod.Instance.Logger.Error(
					$"What {system.Mod.DisplayNameClean} does after the generation ({system.Name}) failed and is skipped (mod config)", exception);
			}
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
			int[]? before = StructureGuard.Before(pass);
			pass.Apply(progress, configuration);
			StructureGuard.After(pass, before);
			SpawnArea.AfterTerrain(pass);
			return true;
		}
		catch (Exception exception) when ((Refused(pass, exception)
			                                  ? WorldgenSettings.Instance.IgnoreRefusals
			                                  : WorldgenSettings.Instance.SkipFailingSteps) &&
		                                  !PassControl.IsSkip(exception) && !BigWorldMod.Instance.UIChanger.Aborting &&
		                                  Replacer.PassOwner(pass) is var owner && owner != "Terraria" &&
		                                  owner != BigWorldMod.Instance.DisplayNameClean)
		{
			BigWorldMod.Instance.Logger.Error(
				$"Step \"{pass.Name}\" of {owner} {(Refused(pass, exception) ? "refused to generate" : "failed")} and is skipped (mod config)",
				exception);
			return false;
		}
	}

	/// <summary>Thrown on purpose by the mod of the pass: not one of the errors of the game or of .NET</summary>
	private static bool Refused(GenPass pass, Exception exception)
	{
		Assembly? owner = pass is PassLegacy
			? ModCompatibility.PassMethod(pass)?.DeclaringType?.Assembly
			: pass.GetType().Assembly;
		return exception.GetType().Assembly == owner ||
		       exception.GetType() == typeof(Exception) && exception.TargetSite?.DeclaringType?.Assembly == owner;
	}
}
