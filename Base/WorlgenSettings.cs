namespace AdvancedWorldGen.Base;

public class WorldgenSettings : ModConfig
{
	[DefaultValue(false)]
	[ReloadRequired]
	[LabelKey("$Mods.AdvancedWorldGen.Config.FasterWorldgen.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.FasterWorldgen.Tooltip")]
	public bool FasterWorldgen;

	[DefaultValue(false)]
	[LabelKey("$Mods.AdvancedWorldGen.Config.SaveOnFail.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.SaveOnFail.Tooltip")]
	public bool SaveOnFail;

	[DefaultValue(false)]
	[DefaultValue(false)]
	[LabelKey("$Mods.AdvancedWorldGen.Config.AccurateTimePrediction.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.AccurateTimePrediction.Tooltip")]
	public bool AccurateTimePrediction;

	[DefaultValue(true)]
	[LabelKey("$Mods.AdvancedWorldGen.Config.ZenithEnabler.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.ZenithEnabler.Tooltip")]
	public bool ZenithEnabler;

	[DefaultValue(true)]
	[LabelKey("$Mods.AdvancedWorldGen.Config.YieldToOtherMods.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.YieldToOtherMods.Tooltip")]
	public bool YieldToOtherMods = true;

	[LabelKey("$Mods.AdvancedWorldGen.Config.KeepVanillaPasses.Label")]
	[TooltipKey("$Mods.AdvancedWorldGen.Config.KeepVanillaPasses.Tooltip")]
	public List<string> KeepVanillaPasses = new();

	public static WorldgenSettings Instance => ModContent.GetInstance<WorldgenSettings>();

	public override ConfigScope Mode => ConfigScope.ServerSide;
}