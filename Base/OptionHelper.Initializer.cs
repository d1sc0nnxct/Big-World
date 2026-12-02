namespace BigWorld.Base;

public partial class OptionHelper
{
	public static Dictionary<string, Option> OptionDict = null!;
	public static WorldSettings WorldSettings;

	public static void InitializeDict(Mod mod)
	{
		WorldSettings = new WorldSettings();
		OptionDict = JsonConvert.DeserializeObject<Dictionary<string, Option>>(
			Encoding.UTF8.GetString(mod.GetFileBytes("Options.json")));

		for (int index = 0; index < OptionDict.Count; index++)
		{
			(_, Option? option) = OptionDict.ElementAt(index);
			if (option.Children.Count == 0)
				continue;
			AddBase(option);
			foreach (Option optionChild in option.Children)
			{
				optionChild.Parent = option;
				OptionDict.Add(optionChild.FullName, optionChild);
			}
		}

		#region handle zenith

		if (!OptionDict.Remove("Zenith.Base", out Option? zenith))
			throw new Exception("Zenith option not found, who stole it ?");

		Option newZenith = new ZenithOption
		{
			Children = zenith.Children,
			Conflicts = zenith.Conflicts,
			Name = zenith.Name,
			Parent = zenith.Parent
		};
		OptionDict.Add("Zenith.Base", newZenith);
		// Same position: OptionsContains reads Children[0] as the base option. Adding it at the end made "Zenith"
		// mean "Star Game is on" (Zenith alone gave no zenith world, Star Game alone gave one)
		List<Option> siblings = zenith.Parent!.Children;
		siblings[siblings.IndexOf(zenith)] = newZenith;

		#endregion
	}

	/// <summary>An option with children is on when its first child is</summary>
	private static Option AddBase(Option option)
	{
		Option baseOption = new()
		{
			Children = new List<Option>(),
			Conflicts = option.Conflicts,
			Name = "Base"
		};
		option.Conflicts = new List<string>();
		option.Children.Insert(0, baseOption);
		return baseOption;
	}

	/// <summary>Adds another mod's option</summary>
	public static void Register(string modName, string name, bool hidden, string? parentName)
	{
		Option? parent = null;
		if (parentName != null && !OptionDict.TryGetValue(parentName, out parent))
		{
			BigWorldMod.Instance.Logger.Warn($"{modName} registered the option {name} in {parentName}, which does not exist");
			return;
		}

		Option option = new() { ModName = modName, Name = name, Hidden = hidden, Parent = parent };
		if (!OptionDict.TryAdd(option.FullName, option))
		{
			BigWorldMod.Instance.Logger.Warn($"{modName} registered the option {option.FullName}, which already exists");
			return;
		}

		if (parent == null)
			return;
		if (parent.Children.Count == 0)
		{
			Option baseOption = AddBase(parent);
			baseOption.ModName = parent.ModName;
			baseOption.Enabled = parent.Enabled;
			baseOption.Hidden = parent.Hidden;
			baseOption.Parent = parent;
			OptionDict.Add(baseOption.FullName, baseOption);
		}

		parent.Children.Add(option);
	}
}