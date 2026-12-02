namespace BigWorld.UI;

/// <summary>
/// Labels for settings that have no text of their own: "Evil.BiomeAmount.Min" becomes "Biome amount (minimum)", from the
/// Labels texts, or from the name itself (settings of other mods)
/// </summary>
public static class InputLabels
{
	public static string Humanize(string path)
	{
		string[] parts = path.Replace("['", ".").Replace("']", "").Split('.', StringSplitOptions.RemoveEmptyEntries);
		string last = parts[^1];
		string? suffix = last switch
		{
			"Min" or "Max" or "ScaleWith" => "Mods.BigWorld.Labels." + last,
			_ => null
		};
		return suffix != null && parts.Length > 1 ? Language.GetTextValue(suffix, Words(parts[^2])) : Words(last);
	}

	private static string Words(string name)
	{
		string key = "Mods.BigWorld.Labels." + name.Replace(' ', '_');
		if (Language.Exists(key))
			return Language.GetTextValue(key);
		return System.Text.RegularExpressions.Regex.Replace(name.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ");
	}

	/// <summary>A choice of a list: "PeaksAndRifts", "Random", "Copper"...</summary>
	public static string Choice(string value)
	{
		string key = "Mods.BigWorld.Values." + value;
		return Language.Exists(key) ? Language.GetTextValue(key) : value;
	}
}
