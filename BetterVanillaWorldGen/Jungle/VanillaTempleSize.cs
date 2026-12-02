namespace BigWorld.BetterVanillaWorldGen.Jungle;

/// <summary>
/// Jungle temple size for the vanilla temple (overhauled worldgen off, or left to another mod). Also makes room for more
/// than the 100 rooms vanilla can hold, which For The Worthy worlds wider than Large exceed even at the normal size.
/// </summary>
public class VanillaTempleSize : ModSystem
{
	public override void Load()
	{
		IL_WorldGen.makeTemple += EditRooms;
	}

	private static void EditRooms(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.Before, i => i.MatchNewarr<Rectangle>()))
		{
			Warn();
			return;
		}

		cursor.EmitDelegate((int vanilla) => Math.Max(vanilla, (int)Math.Ceiling(16 * Scale(Main.maxTilesX / 4200.0)) * JungleTemple.SeedFactor));

		if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdcR8(4200), i => i.MatchDiv()))
		{
			Warn();
			return;
		}

		cursor.EmitDelegate(Scale);
		cursor.EmitLdarg0();
		cursor.EmitDelegate(FitX);
		cursor.EmitStarg(0);
		cursor.EmitLdarg1();
		cursor.EmitDelegate(FitY);
		cursor.EmitStarg(1);
	}

	private static void Warn()
	{
		BigWorldMod.Instance.Logger.Warn("WorldGen.makeTemple changed, the temple size only applies to the overhauled temple");
	}

	private static double Scale(double worldSize)
	{
		if (Params.TempleMultiplier == 1)
			return worldSize;
		return Math.Clamp(worldSize * Params.TempleMultiplier, 0.1, Math.Max(0.1, JungleTemple.MaxRooms() / (16.0 * JungleTemple.SeedFactor)));
	}

	private static double Side()
	{
		return Math.Sqrt(16 * JungleTemple.SeedFactor * Scale(Main.maxTilesX / 4200.0));
	}

	// Rooms are laid out in a triangle about 70 tiles wide and 50 high per square root of the room count
	private static int FitX(int x)
	{
		int half = (int)(35 * Side()) + 100;
		return Params.TempleMultiplier <= 1 || half * 2 > Main.maxTilesX ? x : Math.Clamp(x, half, Main.maxTilesX - half);
	}

	private static int FitY(int y)
	{
		return Params.TempleMultiplier <= 1 ? y : Math.Max(100, Math.Min(y, Underworld.Layer - (int)(50 * Side())));
	}
}
