namespace BigWorld.UI;

public class OverhauledWorldGenConfigurator : SettingsScreen
{
	public static GameConfiguration Configuration = null!;
	public static JObject? Root;

	public OverhauledWorldGenConfigurator() : base("OverhauledTitle")
	{
		LoadDefaults();
		AddJson(Root!, "Mods.BigWorld.Overhauled");
	}

	/// <summary>Loads the default overhauled settings without building any UI (dedicated servers never open it).</summary>
	public static void LoadDefaults()
	{
		Root = JsonConvert.DeserializeObject<JObject>(
			Encoding.UTF8.GetString(BigWorldMod.Instance.GetFileBytes("Configuration.json")));
		Configuration = new GameConfiguration(Root);
	}

	protected override void Back()
	{
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	protected override void Reset()
	{
		BigWorldMod.Instance.UIChanger.OverhauledWorldGenConfigurator = new OverhauledWorldGenConfigurator();
		Main.MenuUI.SetState(BigWorldMod.Instance.UIChanger.OverhauledWorldGenConfigurator);
	}
}
