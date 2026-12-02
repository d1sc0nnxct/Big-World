namespace BigWorld.UI;

/// <summary>Labels for settings that have no translation: "Evil.BiomeAmount.Min" becomes "Biome Amount (minimum)"</summary>
public static class InputLabels
{
	public static string Humanize(string path)
	{
		string[] parts = path.Replace("['", ".").Replace("']", "").Split('.', StringSplitOptions.RemoveEmptyEntries);
		string last = parts[^1];
		string? suffix = last switch
		{
			"Min" => "minimum",
			"Max" => "maximum",
			"ScaleWith" => "scales with",
			_ => null
		};
		return suffix != null && parts.Length > 1 ? $"{Words(parts[^2])} ({suffix})" : Words(last);
	}

	private static string Words(string name)
	{
		return System.Text.RegularExpressions.Regex.Replace(name.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ");
	}
}
