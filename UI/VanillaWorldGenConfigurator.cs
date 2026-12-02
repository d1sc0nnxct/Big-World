namespace BigWorld.UI;

public class VanillaWorldGenConfigurator : SettingsScreen
{
	public readonly WorldGenConfiguration Configuration;

	public VanillaWorldGenConfigurator() : base("VanillaTitle")
	{
		Configuration =
			WorldGenConfiguration.FromEmbeddedPath("Terraria.GameContent.WorldBuilding.Configuration.json");
		WorldGen.Hooks.ProcessWorldGenConfig(ref Configuration);
		WorldGen.Hooks.OnWorldGenConfigProcess += SetConfig;

		foreach (JObject jObject in typeof(WorldGenConfiguration)
			         .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
			         .Select(fieldInfo => (JObject)fieldInfo.GetValue(Configuration)!))
			AddJson(jObject, "Mods.BigWorld.Vanilla", name => name == "CorruptionPitCount");
	}

	public void Dispose()
	{
		WorldGen.Hooks.OnWorldGenConfigProcess -= SetConfig;
	}

	// ReSharper disable once RedundantAssignment
	private void SetConfig(ref WorldGenConfiguration configuration)
	{
		configuration = Configuration;
	}

	protected override void Back()
	{
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	protected override void Reset()
	{
		Dispose();
		BigWorldMod.Instance.UIChanger.VanillaWorldGenConfigurator = new VanillaWorldGenConfigurator();
		Main.MenuUI.SetState(BigWorldMod.Instance.UIChanger.VanillaWorldGenConfigurator);
	}
}
