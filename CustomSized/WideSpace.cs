namespace BigWorld.CustomSized;

/// <summary>
/// How low space goes (black sky, low gravity, music...) comes from the square of the world's width: on a wide world that
/// is not as tall, it reached below the surface. Wider than Large, the height limits it. Same on worlds shaped like vanilla's.
/// </summary>
public class WideSpace : ModSystem
{
	public override void Load()
	{
		Edit(() => IL_Player.Update += LimitToHeight);
		Edit(() => IL_NPC.UpdateNPC_UpdateGravity += LimitToHeight);
		Edit(() => IL_Projectile.FishingCheck += LimitToHeight);
		Edit(() => IL_Main.UpdateAtmosphereTransparencyToSkyColor += LimitToHeight);
		Edit(() => IL_Main.UpdateAudio_DecideOnNewMusic += LimitToHeight);
		Edit(() => IL_Main.UpdateAudio_DecideOnTOWMusic += LimitToHeight);
		Edit(() => IL_Main.DrawInfoAccs += LimitToHeight);
	}

	private void Edit(Action edit)
	{
		try
		{
			edit();
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"Space may reach the surface of wide worlds: {exception.Message}");
		}
	}

	public static float Limit(float scale)
	{
		return Main.maxTilesX > 8400 ? Math.Min(scale, Main.maxTilesY / 1200f) : scale;
	}

	private static void LimitToHeight(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)), i => i.MatchConvR4(),
			       i => i.MatchLdcR4(4200f), i => i.MatchDiv()))
			cursor.EmitCall(typeof(WideSpace).GetMethod(nameof(Limit))!);
	}
}
