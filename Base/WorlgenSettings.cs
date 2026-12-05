namespace BigWorld.Base;

public class WorldgenSettings : ModConfig
{
	static WorldgenSettings()
	{
		Legacy.CopyConfig();
	}

	[Header("$Mods.BigWorld.Config.Headers.Generation")]
	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.FasterWorldgen.Label")]
	[TooltipKey("$Mods.BigWorld.Config.FasterWorldgen.Tooltip")]
	public bool FasterWorldgen;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.TallerUnderworld.Label")]
	[TooltipKey("$Mods.BigWorld.Config.TallerUnderworld.Tooltip")]
	public bool TallerUnderworld = true;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.EvenBiomes.Label")]
	[TooltipKey("$Mods.BigWorld.Config.EvenBiomes.Tooltip")]
	public bool EvenBiomes = true;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.ProtectStructures.Label")]
	[TooltipKey("$Mods.BigWorld.Config.ProtectStructures.Tooltip")]
	public bool ProtectStructures = true;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.FartherFromSpawn.Label")]
	[TooltipKey("$Mods.BigWorld.Config.FartherFromSpawn.Tooltip")]
	public bool FartherFromSpawn = true;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.FlatterSpawn.Label")]
	[TooltipKey("$Mods.BigWorld.Config.FlatterSpawn.Tooltip")]
	public bool FlatterSpawn = true;

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.Multithreaded.Label")]
	[TooltipKey("$Mods.BigWorld.Config.Multithreaded.Tooltip")]
	public bool Multithreaded;

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.GiantWorlds.Label")]
	[TooltipKey("$Mods.BigWorld.Config.GiantWorlds.Tooltip")]
	public bool GiantWorlds;

	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.ZenithEnabler.Label")]
	[TooltipKey("$Mods.BigWorld.Config.ZenithEnabler.Tooltip")]
	public bool ZenithEnabler;

	[Header("$Mods.BigWorld.Config.Headers.Compatibility")]
	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.YieldToOtherMods.Label")]
	[TooltipKey("$Mods.BigWorld.Config.YieldToOtherMods.Tooltip")]
	public bool YieldToOtherMods = true;

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.IgnoreRefusals.Label")]
	[TooltipKey("$Mods.BigWorld.Config.IgnoreRefusals.Tooltip")]
	public bool IgnoreRefusals;

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.SkipFailingSteps.Label")]
	[TooltipKey("$Mods.BigWorld.Config.SkipFailingSteps.Tooltip")]
	public bool SkipFailingSteps;

	[LabelKey("$Mods.BigWorld.Config.KeepVanillaPasses.Label")]
	[TooltipKey("$Mods.BigWorld.Config.KeepVanillaPasses.Tooltip")]
	public List<string> KeepVanillaPasses = new();

	[Header("$Mods.BigWorld.Config.Headers.Progress")]
	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.LiveViewer.Label")]
	[TooltipKey("$Mods.BigWorld.Config.LiveViewer.Tooltip")]
	public bool LiveViewer;

	[DefaultValue(2)]
	[Range(1, 6)]
	[Slider]
	[LabelKey("$Mods.BigWorld.Config.ViewerSpeed.Label")]
	[TooltipKey("$Mods.BigWorld.Config.ViewerSpeed.Tooltip")]
	public int ViewerSpeed = 2;

	[LabelKey("$Mods.BigWorld.Config.HiddenWarnings.Label")]
	[TooltipKey("$Mods.BigWorld.Config.HiddenWarnings.Tooltip")]
	public List<string> HiddenWarnings = new();

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.AccurateTimePrediction.Label")]
	[TooltipKey("$Mods.BigWorld.Config.AccurateTimePrediction.Tooltip")]
	public bool AccurateTimePrediction;

	[DefaultValue(false)]
	[LabelKey("$Mods.BigWorld.Config.SaveOnFail.Label")]
	[TooltipKey("$Mods.BigWorld.Config.SaveOnFail.Tooltip")]
	public bool SaveOnFail;

	[Header("$Mods.BigWorld.Config.Headers.InGame")]
	[DefaultValue(true)]
	[LabelKey("$Mods.BigWorld.Config.NearPlayerUpdates.Label")]
	[TooltipKey("$Mods.BigWorld.Config.NearPlayerUpdates.Tooltip")]
	public bool NearPlayerUpdates = true;

	public static WorldgenSettings Instance => ModContent.GetInstance<WorldgenSettings>();

	public override ConfigScope Mode => ConfigScope.ServerSide;

	public override ModConfig Clone()
	{
		WorldgenSettings clone = (WorldgenSettings)base.Clone();
		clone.KeepVanillaPasses = new List<string>(KeepVanillaPasses);
		clone.HiddenWarnings = new List<string>(HiddenWarnings);
		return clone;
	}
}
