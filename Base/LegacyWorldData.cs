namespace BigWorld.Base;

/// <summary>Worlds made before the mod was renamed: their data is read as this mod's</summary>
public class LegacyWorldData : ModSystem
{
	private Hook? Hook;

	public override void Load()
	{
		MethodInfo? load = LowMemory.TmlType("IO.WorldIO").GetMethod("LoadModData", BindingFlags.Static | BindingFlags.NonPublic);
		if (load != null)
			Hook = new Hook(load, LoadModData);
		else
			Mod.Logger.Warn("WorldIO.LoadModData changed, the options of worlds made before the mod was renamed are not loaded");
	}

	public override void Unload()
	{
		Hook?.Dispose();
	}

	private static void LoadModData(Action<IList<TagCompound>> orig, IList<TagCompound> list)
	{
		foreach (TagCompound item in list)
			if (item.GetString("mod") == Legacy.OldName)
				item["mod"] = nameof(BigWorld);
		orig(list);
	}
}
