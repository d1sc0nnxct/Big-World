namespace BigWorld.CustomSized;

/// <summary>
/// Settling looks sideways for a lower place, across a whole lake, for each of its tiles: the time grew with the square of
/// the width, and the lava of the underworld never finished on worlds 60000 wide. Wider than Large, it looks no further
/// than <see cref="Reach" /> tiles.
/// </summary>
public class WideLiquids : ModSystem
{
	private const int Reach = 300;

	public override void Load()
	{
		try
		{
			IL_Liquid.SettleWaterAt += LimitReach;
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"Settling liquids stays slow on wide worlds: {exception.Message}");
		}
	}

	public static int Left(int edge, int x)
	{
		return Main.maxTilesX > 8400 ? Math.Max(edge, x - Reach) : edge;
	}

	public static int Right(int edge, int x)
	{
		return Main.maxTilesX > 8400 ? Math.Min(edge, x + Reach) : edge;
	}

	private static void LimitReach(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.GotoNext(MoveType.After, i => i.MatchAdd(), i => i.MatchLdcI4(5));
		cursor.EmitLdarg0();
		cursor.EmitCall(typeof(WideLiquids).GetMethod(nameof(Left))!);
		cursor.GotoNext(MoveType.After, i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)), i => i.MatchLdcI4(5), i => i.MatchSub());
		cursor.EmitLdarg0();
		cursor.EmitCall(typeof(WideLiquids).GetMethod(nameof(Right))!);
	}
}
