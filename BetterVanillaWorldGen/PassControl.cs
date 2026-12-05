using System.Collections.Concurrent;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Pauses, skips and repeats generation passes for the live viewer's buttons. The flags are set by the main thread and
/// handled by the generation thread, between passes and whenever a pass reports its progress.
/// </summary>
public class PassControl : ModSystem
{
	public enum State
	{
		Waiting,
		Running,
		Done,
		Skipped
	}

	public class Entry
	{
		public readonly GenPass Pass;
		public volatile State State;

		/// <summary>Skipped when its turn comes</summary>
		public volatile bool Disabled;

		public double Seconds;
		public GameConfiguration Configuration = null!;

		public Entry(GenPass pass)
		{
			Pass = pass;
		}
	}

	private class SkipException : Exception
	{
	}

	/// <summary>Passes of the current generation, replaced as a whole</summary>
	public static volatile Entry[] Passes = Array.Empty<Entry>();

	public static volatile int Current = -1;
	public static volatile bool Paused;
	public static volatile bool PauseAfterEach;
	public static volatile bool PauseAfterLast;

	/// <summary>The generation thread is stopped at a pause (asking for one takes effect at the next stopping point)</summary>
	public static volatile bool Holding;

	private static volatile bool SkipRequested;
	private static readonly ConcurrentQueue<int> Repeats = new();

	/// <summary>Every pass before this one is skipped</summary>
	private static volatile int SkipTo = -1;

	private static volatile int LastRun = -1;

	private static volatile bool InPass;
	private static volatile bool IgnorePause;
	private static bool Installed;

	private static readonly FieldInfo PassesField =
		typeof(WorldGenerator).GetField("_passes", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

	private static Hook? ValueHook;

	private static UIChanger UIChanger => BigWorldMod.Instance.UIChanger;

	public override void Load()
	{
		if (Main.dedServ)
			return;
		MethodInfo? setter = typeof(GenerationProgress).GetProperty(nameof(GenerationProgress.Value))?.SetMethod;
		if (setter != null)
			ValueHook = new Hook(setter, OnProgress);
	}

	public override void Unload()
	{
		ValueHook?.Dispose();
		Install(false);
	}

	/// <summary>Only while the viewer is used: otherwise the mod is in no pass's stack trace</summary>
	public static void Install(bool install)
	{
		Paused = PauseAfterEach = PauseAfterLast = Holding = SkipRequested = InPass = IgnorePause = false;
		Repeats.Clear();
		SkipTo = LastRun = Current = -1;
		Passes = Array.Empty<Entry>();
		if (install == Installed)
			return;
		Installed = install;
		if (install)
			IL_WorldGenerator.GenerateWorld += EditPassLoop;
		else
			IL_WorldGenerator.GenerateWorld -= EditPassLoop;
	}

	public static void Skip()
	{
		SkipRequested = true;
	}

	public static void RepeatLast()
	{
		if (LastRun >= 0)
			Repeats.Enqueue(LastRun);
	}

	/// <summary>Skips to a pass that has not run yet, or runs a finished one again</summary>
	public static void Click(Entry entry)
	{
		int index = Array.IndexOf(Passes, entry);
		if (entry.State == State.Waiting)
			SkipTo = index;
		else if (entry.State != State.Running && index >= 0)
			Repeats.Enqueue(index);
	}

	private static void EditPassLoop(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.Before, i => i.MatchCallvirt<GenPass>(nameof(GenPass.Apply))))
		{
			BigWorldMod.Instance.Logger.Warn("WorldGenerator.GenerateWorld changed, the generation controls do not work");
			return;
		}

		cursor.Remove();
		cursor.EmitDelegate(RunPass);
		cursor.Goto(0);
		cursor.EmitLdarg0();
		cursor.EmitDelegate((WorldGenerator generator) =>
		{
			Passes = ((List<GenPass>)PassesField.GetValue(generator)!).Select(pass => new Entry(pass)).ToArray();
		});
	}

	private static void RunPass(GenPass pass, GenerationProgress progress, GameConfiguration configuration)
	{
		int index = Current + 1;
		Entry[] passes = Passes;
		if (index >= passes.Length || passes[index].Pass != pass)
		{
			index = Array.FindIndex(passes, entry => entry.Pass == pass);
			if (index < 0)
			{
				PassGuard.Apply(pass, progress, configuration);
				return;
			}
		}

		passes[index].Configuration = configuration;
		Current = index;
		if (Hold(index, progress))
			Run(passes[index], progress);
		else
			passes[index].State = State.Skipped;
		if (index != passes.Length - 1)
			return;
		if (PauseAfterLast)
			Paused = true;
		Hold(index, progress); // Last chance to repeat a pass
	}

	private static void Run(Entry entry, GenerationProgress progress)
	{
		entry.State = State.Running;
		TimeSpan start = UIChanger.Stopwatch.Elapsed; // Does not run during pauses
		State result = State.Done;
		InPass = true;
		StuckWatch.Enter(entry.Pass);
		CalamityFixes.Forget();
		try
		{
			if (!PassGuard.TryApply(entry.Pass, progress, entry.Configuration))
				result = State.Skipped;
		}
		catch (Exception exception) when (IsSkip(exception))
		{
			result = State.Skipped;
			BigWorldMod.Instance.Logger.Info($"Pass {entry.Pass.Name} was stopped by the player");
		}

		finally
		{
			InPass = false;
		}

		entry.Seconds = (UIChanger.Stopwatch.Elapsed - start).TotalSeconds;
		entry.State = result;
		SkipRequested = false;
		LastRun = Array.IndexOf(Passes, entry);
		if (PauseAfterEach)
			Paused = true;
	}

	public static bool IsSkip(Exception? exception)
	{
		for (; exception != null; exception = exception.InnerException)
			if (exception is SkipException)
				return true;
		return false;
	}

	/// <summary>Between two passes. False to skip the next one</summary>
	private static bool Hold(int index, GenerationProgress progress)
	{
		while (true)
		{
			CheckAbort();
			if (Repeats.TryDequeue(out int repeat))
			{
				// The random numbers continue: with the pass's own seed it would mostly place the same things again
				Resume();
				IgnorePause = true;
				Run(Passes[repeat], progress);
				IgnorePause = false;
				progress.Value = 0;
				continue;
			}

			if (SkipRequested || index < SkipTo || Passes[index] is { Disabled: true, State: State.Waiting })
			{
				SkipRequested = false;
				Resume();
				return false;
			}

			if (!Paused)
			{
				Resume();
				return true;
			}

			Wait();
		}
	}

	private static void OnProgress(Action<GenerationProgress, double> orig, GenerationProgress self, double value)
	{
		orig(self, value);
		if (Thread.CurrentThread != UIChanger.WorldgenThread)
			return;

		// Also without the viewer: else nothing stopped the generation, and Abort waited for it with the game frozen
		CheckAbort();
		if (!InPass)
			return;
		while (Paused && !IgnorePause && !SkipRequested && Current >= SkipTo)
		{
			CheckAbort();
			Wait();
		}

		Resume();
		if (!SkipRequested && Current >= SkipTo)
			return;
		throw new SkipException(); // Each time until the pass ends: it can catch exceptions
	}

	private static void Wait()
	{
		Holding = true;
		UIChanger.Stopwatch.Stop();
		Thread.Sleep(20);
	}

	private static void Resume()
	{
		if (!Holding)
			return;
		Holding = false;
		UIChanger.Stopwatch.Start();
	}

	private static void CheckAbort()
	{
		if (UIChanger.Aborting)
			throw new OperationCanceledException("World generation aborted");
	}
}
