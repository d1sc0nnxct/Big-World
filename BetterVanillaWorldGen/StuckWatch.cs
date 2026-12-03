using System.Text.RegularExpressions;
using Timer = System.Threading.Timer;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Notices when a generation pass reports no progress for a while and finds out why. Another thread's stack cannot be
/// read, so the generation thread is asked to note its own the next time it draws a random number.
/// </summary>
public class StuckWatch : ModSystem
{
	public record Report(string Title, string Reason);

	private const int StuckSeconds = 60, SampleSeconds = 2, Samples = 4;
	private const long LowMemoryBytes = 300L << 20;

	/// <summary>Null while the generation progresses</summary>
	public static volatile Report? Current;

	/// <summary>Read for every random number</summary>
	public static volatile bool Wanted;

	private static volatile GenPass? Pass;
	private static Thread? WorldgenThread;
	private static Timer? Timer;

	private static readonly Stopwatch Since = new();
	private static (GenPass?, double, string?) Last;
	private static volatile StackTrace? Sample;
	private static readonly List<StackTrace> Stacks = new();
	private static bool Logged;

	public static void Enter(GenPass pass)
	{
		Pass = pass;
	}

	public static void Capture()
	{
		if (Thread.CurrentThread != WorldgenThread)
			return;
		Wanted = false;
		Sample = new StackTrace(2);
	}

	public override void PreWorldGen()
	{
		Stop();
		WorldgenThread = Thread.CurrentThread;
		Timer = new Timer(_ => Check(), null, 1000, 1000);
	}

	public override void PostWorldGen()
	{
		Stop();
	}

	public override void Unload()
	{
		Stop();
	}

	private static void Stop()
	{
		lock (Stacks)
		{
			Timer?.Dispose();
			Timer = null;
			Reset();
			Pass = null;
			Last = default;
			WorldgenThread = null;
		}
	}

	private static void Reset()
	{
		Since.Restart();
		Wanted = false;
		Sample = null;
		Stacks.Clear();
		Logged = false;
		Current = null;
	}

	private static void Check()
	{
		try
		{
			LowMemory.Check();
			lock (Stacks)
				CheckLocked();
		}
		catch (Exception exception)
		{
			// Thrown on a timer thread, it would close the game
			BigWorldMod.Instance?.Logger.Debug("Stuck detection failed", exception);
		}
	}

	private static void CheckLocked()
	{
		if (Timer == null)
			return;
		if (WorldgenThread is not { IsAlive: true } thread ||
		    WorldGenerator.CurrentGenerationProgress is not { } progress)
		{
			Reset(); // Failed, aborted or finished
			return;
		}

		(GenPass?, double, string?) now = (Pass, progress.Value, progress.Message);
		if (now != Last || PassControl.Holding)
		{
			Last = now;
			Reset();
			return;
		}

		double seconds = Since.Elapsed.TotalSeconds;
		if (seconds < StuckSeconds)
			return;
		if (Sample is { } sample)
		{
			Stacks.Add(sample);
			if (Stacks.Count > Samples)
				Stacks.RemoveAt(0);
			Sample = null;
		}

		if ((int)seconds % SampleSeconds == 0)
		{
			if (Wanted) // No random number since: the old stacks are not where it is
				Stacks.Clear();
			Wanted = true;
		}

		if (seconds >= StuckSeconds + SampleSeconds * Samples)
			Tell(thread, seconds);
	}

	private static void Tell(Thread thread, double seconds)
	{
		string owner = Pass is { } pass ? Replacer.PassOwner(pass) : "?", name = Pass?.Name ?? "?";
		long free = KnownLimits.FreeBytes();
		string reason;
		if (free < LowMemoryBytes)
			reason = Text("Memory", Math.Max(0, free >> 20));
		else if ((thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0)
			reason = Text("Waiting");
		else if (Where(owner) is { } where)
		{
			reason = Text("Random", where);
			// Maybe only refused because of what Big World protects (slow steps of huge worlds are not released)
			StructureGuard.Release();
		}
		else
			reason = Text("Working");
		reason = Text("Pass", name, owner) + " " + reason;
		Current = new Report(Text("Title", TimeSpan.FromSeconds(seconds).Humanize(1, minUnit: TimeUnit.Second)), reason);
		if (Logged)
			return;
		Logged = true;
		BigWorldMod.Instance.Logger.Warn($"World generation may be stuck: no progress for {seconds:0} s. {reason}" +
		                                 (Stacks.Count > 0 ? $"\nThe generation is here:\n{Stacks[^1]}" : ""));
	}

	/// <summary>The innermost method that is in all the stacks and not part of the random generator, the pass's mod first</summary>
	private static string? Where(string owner)
	{
		if (Stacks.Count == 0)
			return null;
		Assembly? ownerCode = ModLoader.Mods.FirstOrDefault(mod => mod.DisplayNameClean == owner)?.Code;
		string? best = null;
		foreach (StackFrame frame in Stacks[^1].GetFrames())
		{
			if (Name(frame) is not { } name || !Stacks.All(stack => stack.GetFrames().Any(other => Name(other) == name)))
				continue;
			best ??= name;
			if (frame.GetMethod()?.DeclaringType?.Assembly is { } code && code == ownerCode)
				return name;
		}

		return best;
	}

	private static string? Name(StackFrame frame)
	{
		MethodBase? method = frame.GetMethod();
		Type? type = method?.DeclaringType;
		if (type == null) // A hooked method: "DMD<System.Void Mod.Type::Method(...)>"
		{
			Match hooked = Regex.Match(method?.Name ?? "", @"^DMD<.*?(\w+)::?(\w+)(\(|>)");
			return hooked.Success ? hooked.Groups[1].Value + "." + hooked.Groups[2].Value : null;
		}

		if (type == typeof(Replacer) || type == typeof(PassGuard) || type == typeof(PassControl) || typeof(UnifiedRandom).IsAssignableFrom(type) || type.Namespace?.StartsWith("System") == true)
			return null;
		return type.Name + "." + method!.Name;
	}

	private static string Text(string key, params object[] args)
	{
		return Language.GetTextValue("Mods.BigWorld.Stuck." + key, args);
	}

	/// <summary>Added to the remaining time while the generation may be stuck</summary>
	public static UITextPanel<string> LogButton(float top)
	{
		UITextPanel<string> button = new(Text("OpenLog"), 0.8f)
		{
			Top = new StyleDimension(top, 0f), Height = new StyleDimension(26f, 0f), MinHeight = StyleDimension.Empty,
			HAlign = 0.5f, PaddingTop = 4f, PaddingBottom = 4f
		};
		button.OnLeftClick += (_, _) =>
		{
			SoundEngine.PlaySound(SoundID.MenuOpen);
			Utils.OpenToURL(Path.GetFullPath(Logging.LogPath));
		};
		button.OnMouseOver += UIChanger.FadedMouseOver;
		button.OnMouseOut += UIChanger.FadedMouseOut;
		return button;
	}
}
