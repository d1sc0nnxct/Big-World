namespace BigWorld.CustomSized;

/// <summary>
/// In-game replacements (altar smashing, hardmode stripes) become the body of the vanilla methods once every mod is
/// loaded: other mods' detours on them run around ours, and a method another mod IL-edited stays vanilla.
/// </summary>
public class InGameMerges : ModSystem
{
	private static readonly List<ILHook> Hooks = new();

	private static bool Forced;

	public override void PostSetupContent()
	{
		Apply();
	}

	/// <summary>"Let other world generation mods win" can change without a reload</summary>
	public override void OnWorldLoad()
	{
		if (Forced != !WorldgenSettings.Instance.YieldToOtherMods)
		{
			Unload();
			Apply();
		}
	}

	private static void Apply()
	{
		bool force = Forced = !WorldgenSettings.Instance.YieldToOtherMods;

		MethodInfo smash = typeof(WorldGen).GetMethod(nameof(WorldGen.SmashAltar))!;
		AltarSmash.Vanilla = HookMerge.VanillaCopy<Action<int, int>>(smash);
		Add(HookMerge.ReplaceBody(smash, typeof(AltarSmash).GetMethod(nameof(AltarSmash.SmashAltar))!,
			"WorldGen.SmashAltar", force: force));

		MethodInfo runner = typeof(WorldGen).GetMethod(nameof(WorldGen.GERunner))!;
		HardmodeConversion.Vanilla = HookMerge.VanillaCopy<Action<int, int, double, double, bool>>(runner);
		Add(HookMerge.ReplaceBody(runner,
			typeof(HardmodeConversion).GetMethod(nameof(HardmodeConversion.ReplaceHardmodeConversion))!,
			"WorldGen.GERunner", force: force));
	}

	private static void Add(ILHook? hook)
	{
		if (hook != null)
			Hooks.Add(hook);
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		AltarSmash.Vanilla = null;
		HardmodeConversion.Vanilla = null;
	}
}
