namespace BigWorld.UI;

/// <summary>
/// The generation steps of other mods, from the last world generated: how many times each one runs. 0 turns it off,
/// 1 is normal, more runs it again right after (more of what it places). Saved in ModConfigs/BigWorld_ModdedSteps.json.
/// </summary>
public class ModdedStepsConfigurator : SettingsScreen
{
	private static string FilePath => Path.Combine(Main.SavePath, "ModConfigs", "BigWorld_ModdedSteps.json");

	private static JObject? Steps;

	public ModdedStepsConfigurator() : base("ModdedTitle")
	{
		JObject steps = Load();
		Add(new UIText(Text(steps.Count == 0 ? "ModdedEmpty" : "ModdedHelp"))
			{ Width = new StyleDimension(0f, 1f), Height = new StyleDimension(60f, 0f), IsWrapped = true });
		foreach ((string mod, JToken? modSteps) in steps)
		{
			if (modSteps is not JObject { Count: > 0 } list)
				continue;
			AddSection(mod);
			foreach ((string _, JToken? runs) in list)
				if (runs is JValue value)
					Add(new JsonNumberTextBox<long>(value, 0, 10, null));
		}
	}

	private static JObject Load()
	{
		if (Steps != null)
			return Steps;
		try
		{
			Steps = File.Exists(FilePath) ? JObject.Parse(File.ReadAllText(FilePath)) : new JObject();
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Could not read the settings of other mods' steps", exception);
			Steps = new JObject();
		}

		return Steps;
	}

	private static void Save()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(FilePath, Load().ToString());
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Could not save the settings of other mods' steps", exception);
		}
	}

	protected override void Back()
	{
		Save();
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	protected override void Reset()
	{
		foreach (JValue runs in Load().Descendants().OfType<JValue>())
			runs.Value = 1L;
		Save();
		Main.MenuUI.SetState(new ModdedStepsConfigurator());
	}

	/// <summary>
	/// Before the steps run, once every mod has added its own: the new ones are listed, the ones set to 0 are turned off,
	/// the others run as many times as set
	/// </summary>
	public static void Apply(List<GenPass> passes)
	{
		JObject steps = Load();
		bool changed = false;
		for (int i = 0; i < passes.Count; i++)
		{
			GenPass pass = passes[i];
			string owner = Replacer.PassOwner(pass);
			if (pass.Name == "" || owner == "Terraria" || owner == BigWorldMod.Instance.DisplayNameClean)
				continue;
			if (steps[owner] is not JObject modSteps)
				steps[owner] = modSteps = new JObject();
			if (modSteps[pass.Name] is not JValue { Value: long runs })
			{
				modSteps[pass.Name] = 1L;
				changed = true;
				continue;
			}

			if (runs == 0)
			{
				pass.Disable();
				BigWorldMod.Instance.Logger.Info($"Step \"{pass.Name}\" of {owner} turned off (Big World settings)");
			}
			else if (runs > 1 && pass.Enabled)
			{
				for (int repeat = 1; repeat < runs; repeat++)
					passes.Insert(++i, pass);
				BigWorldMod.Instance.Logger.Info($"Step \"{pass.Name}\" of {owner} runs {runs} times (Big World settings)");
			}
		}

		if (changed)
			Save();
	}
}

/// <summary>Applies <see cref="ModdedStepsConfigurator" /> to every world generated</summary>
public class ModdedSteps : ModSystem
{
	private static readonly FieldInfo Passes =
		typeof(WorldGenerator).GetField("_passes", BindingFlags.Instance | BindingFlags.NonPublic)!;

	public override void Load()
	{
		On_WorldGenerator.GenerateWorld += Apply;
	}

	public override void Unload()
	{
		On_WorldGenerator.GenerateWorld -= Apply;
	}

	private static void Apply(On_WorldGenerator.orig_GenerateWorld orig, WorldGenerator self, GenerationProgress progress)
	{
		if (Passes.GetValue(self) is List<GenPass> passes)
			ModdedStepsConfigurator.Apply(passes);
		orig(self, progress);
	}
}
