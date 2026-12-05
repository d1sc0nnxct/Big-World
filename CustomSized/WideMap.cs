namespace BigWorld.CustomSized;

/// <summary>
/// The tiles whose color changed wait for the map to be drawn as 16 bit numbers: one changing past 32767 closed the game
/// (IndexOutOfRangeException in DrawToMap). Also how far the map zooms out.
/// </summary>
public class WideMap : ModSystem
{
	public static readonly int[] X = new int[MapHelper.maxUpdateTile];
	public static readonly int[] Y = new int[MapHelper.maxUpdateTile];

	public override void Load()
	{
		if (Main.dedServ)
			return;
		// Both or none: one writes what the other reads
		ILContext.Manipulator edit = UseInts;
		try
		{
			IL_WorldGen.UpdateMapTile += edit;
			IL_Main.DrawToMap += edit;
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"Worlds wider than 32767: their map may close the game: {exception.Message}");
			IL_WorldGen.UpdateMapTile -= edit;
		}

		try
		{
			IL_Main.DrawMap += ZoomOutFarther;
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"The map keeps its zoom limit: {exception.Message}");
		}
	}

	/// <summary>
	/// The full screen map stopped zooming out at 60% of the screen's width, whatever the world's height. It goes to a quarter
	/// of where the whole world, height included, takes 60% of the screen.
	/// </summary>
	private static void ZoomOutFarther(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.GotoNext(MoveType.After, i => i.MatchLdcR4(0.599f), i => i.MatchMul());
		cursor.EmitDelegate((float limit) => Math.Min(limit, (float)Main.screenHeight / Main.maxTilesY * 0.599f) / 4);
	}

	private static void UseInts(ILContext il)
	{
		foreach ((string name, string ours) in new[] { (nameof(MapHelper.updateTileX), nameof(X)), (nameof(MapHelper.updateTileY), nameof(Y)) })
		{
			ILCursor cursor = new(il);
			cursor.GotoNext(i => i.MatchLdsfld(typeof(MapHelper), name));
			cursor.Next!.Operand = il.Import(typeof(WideMap).GetField(ours)!);
			cursor.GotoNext(i => i.MatchLdelemI2() || i.MatchConvI2());
			if (cursor.Next!.MatchLdelemI2())
			{
				cursor.Next.OpCode = OpCodes.Ldelem_I4;
				continue;
			}

			cursor.Remove();
			cursor.Next!.OpCode = OpCodes.Stelem_I4;
		}
	}
}
