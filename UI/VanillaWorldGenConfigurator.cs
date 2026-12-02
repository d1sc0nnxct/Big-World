namespace BigWorld.UI;

public class VanillaWorldGenConfigurator : SettingsScreen
{
	private static readonly FieldInfo[] Roots =
		typeof(WorldGenConfiguration).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);

	public readonly WorldGenConfiguration Configuration;
	private readonly JObject[] Original;

	public VanillaWorldGenConfigurator() : base("VanillaTitle")
	{
		Configuration =
			WorldGenConfiguration.FromEmbeddedPath("Terraria.GameContent.WorldBuilding.Configuration.json");
		WorldGen.Hooks.ProcessWorldGenConfig(ref Configuration);
		WorldGen.Hooks.OnWorldGenConfigProcess += SetConfig;

		Original = Roots.Select(root => (JObject)((JObject)root.GetValue(Configuration)!).DeepClone()).ToArray();
		foreach (JObject jObject in Roots.Select(root => (JObject)root.GetValue(Configuration)!))
			AddJson(jObject, "Mods.BigWorld.Vanilla", name => name == "CorruptionPitCount");
	}

	public void Dispose()
	{
		WorldGen.Hooks.OnWorldGenConfigProcess -= SetConfig;
	}

	/// <summary>Only the changed values: the others can be set by other mods when the world is generated</summary>
	private void SetConfig(ref WorldGenConfiguration configuration)
	{
		for (int i = 0; i < Roots.Length; i++)
			CopyChanges((JObject)Roots[i].GetValue(Configuration)!, Original[i], (JObject)Roots[i].GetValue(configuration)!);
	}

	private static void CopyChanges(JObject edited, JObject original, JObject target)
	{
		foreach ((string name, JToken? value) in edited)
			if (value is JObject child && original[name] is JObject originalChild && target[name] is JObject targetChild)
				CopyChanges(child, originalChild, targetChild);
			else if (!JToken.DeepEquals(value, original[name]))
				target[name] = value?.DeepClone();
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
