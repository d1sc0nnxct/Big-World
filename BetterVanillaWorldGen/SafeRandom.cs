namespace AdvancedWorldGen.BetterVanillaWorldGen;

/// <summary>
/// Safety net for "minValue must be less than maxValue" (UnifiedRandom.Next(min, max) with min &gt; max).
/// <para/>
/// This was the most reported crash of the mod for years (Marble, Mushroom Patches, Jungle, Reset...), usually on
/// custom sizes, extreme layer positions or after an aborted generation, where some computed range ends up
/// backwards. During world generation only, such a range is swapped instead of failing the whole world, and the first
/// occurrence is logged with its stack trace so the real cause can still be found.
/// </summary>
public static class SafeRandom
{
	private delegate int OrigNext(UnifiedRandom self, int minValue, int maxValue);

	private static Hook? NextHook;
	private static int Swaps;

	public static void Enable()
	{
		if (NextHook != null)
			return;
		Swaps = 0;
		MethodInfo? next = typeof(UnifiedRandom).GetMethod(nameof(UnifiedRandom.Next), new[] { typeof(int), typeof(int) });
		if (next != null)
			NextHook = new Hook(next, SafeNext);
	}

	public static void Disable()
	{
		NextHook?.Dispose();
		NextHook = null;
		if (Swaps > 0)
			AdvancedWorldGenMod.Instance.Logger.Warn($"{Swaps} backwards random range(s) were corrected during world generation");
	}

	private static int SafeNext(OrigNext orig, UnifiedRandom self, int minValue, int maxValue)
	{
		if (minValue > maxValue && WorldGen.generatingWorld)
		{
			if (Interlocked.Increment(ref Swaps) == 1)
				AdvancedWorldGenMod.Instance.Logger.Warn(
					$"Backwards random range ({minValue}, {maxValue}) during world generation, swapped instead of crashing:\n{Environment.StackTrace}");
			(minValue, maxValue) = (maxValue, minValue);
		}

		return orig(self, minValue, maxValue);
	}
}
