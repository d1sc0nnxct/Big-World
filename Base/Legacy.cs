namespace BigWorld.Base;

public class Legacy
{
	/// <summary>Internal name of the mod this one was forked from, and of this one up to 3.2</summary>
	public const string OldName = "AdvancedWorldGen";

	/// <summary>Called before the config is first loaded</summary>
	public static void CopyConfig()
	{
		string path = Path.Combine(ConfigManager.ModConfigPath, $"BigWorld_{nameof(WorldgenSettings)}.json");
		string oldPath = Path.Combine(ConfigManager.ModConfigPath, $"{OldName}_{nameof(WorldgenSettings)}.json");
		if (!File.Exists(path) && File.Exists(oldPath))
			File.Copy(oldPath, path);
	}

	public static void MoveFiles()
	{
		#region 2.9, 30/03/2023

		string advancedWorldGenPassesDataPath = Path.Combine(Main.SavePath, "AdvancedWorldGenPassesData.json");
		if (File.Exists(advancedWorldGenPassesDataPath))
			if (File.Exists(ModifiedWorld.DataPath))
				File.Delete(advancedWorldGenPassesDataPath);
			else
				File.Move(advancedWorldGenPassesDataPath, ModifiedWorld.DataPath);

		#endregion

		#region 3.1, 04/04/2023

		string presetDataPath = Path.Combine(BigWorldMod.FolderPath, "Presets.json");
		if (File.Exists(presetDataPath))
			if (File.Exists(PresetUI.DataPath))
				File.Delete(presetDataPath);
			else
				File.Move(presetDataPath, PresetUI.DataPath);

		#endregion
	}
}