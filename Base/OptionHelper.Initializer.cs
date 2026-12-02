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
			Option baseOption = new()
			{
				Children = new List<Option>(),
				Conflicts = option.Conflicts,
				Name = "Base"
			};
			option.Conflicts = new List<string>();
			option.Children.Insert(0, baseOption);
			foreach (Option optionChild in option.Children)
			{
				optionChild.Parent = option;
				OptionDict.Add(optionChild.FullName, optionChild);
			}
		}

		#region handle zenith

		if (WorldgenSettings.Instance.ZenithEnabler)
		{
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
		}

		#endregion
	}
}