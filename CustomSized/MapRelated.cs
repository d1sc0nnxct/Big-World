namespace BigWorld.CustomSized;

public static class MapRelated
{
	private static bool ChecksBounds;

	/// <summary>
	/// Not during generation, where the method does nothing but is called for every framed tile: the hook alone took
	/// 9% of the generation. Never on servers, which have no map.
	/// </summary>
	public static void CheckBounds(bool check)
	{
		if (Main.dedServ || check == ChecksBounds)
			return;
		ChecksBounds = check;
		if (check)
			On_WorldGen.UpdateMapTile += UpdateMapTileInBounds;
		else
			On_WorldGen.UpdateMapTile -= UpdateMapTileInBounds;
	}

	public static bool UpdateMapTileInBounds(On_WorldGen.orig_UpdateMapTile orig, int i, int j, bool addtolist)
	{
		return WorldGen.InWorld(i, j) && orig(i, j, addtolist);
	}

	/// <summary>
	/// The map file stores runs of identical tiles on a row as a count that is written as two bytes but read back as a
	/// signed Int16. Vanilla runs never exceed a row (at most 8400), but on worlds wider than 32767 tiles an unexplored
	/// row is one run of more than 32767: it loads as a negative count, the read desyncs and the map is renamed
	/// map.bad, so the explored map was never kept on those worlds. Each run is capped at 32767 here, which splits
	/// long runs in the same file format and changes nothing on narrower worlds.
	/// </summary>
	public static void CapMapRunLengths(ILContext il)
	{
		ILCursor cursor = new(il);
		int count = 0;
		while (cursor.TryGotoNext(MoveType.After,
			       i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)),
			       i => i.MatchLdloc(out _),
			       i => i.MatchSub(),
			       i => i.MatchLdcI4(1),
			       i => i.MatchSub()))
		{
			cursor.EmitLdcI4(short.MaxValue);
			cursor.EmitCall(typeof(Math).GetMethod(nameof(Math.Min), new[] { typeof(int), typeof(int) })!);
			count++;
		}

		if (count != 3)
			BigWorldMod.Instance.Logger.Warn(
				$"Map run length cap: expected 3 places in MapHelper.InternalSaveMap, found {count}; maps of worlds wider than 32767 may not save");
	}
}
