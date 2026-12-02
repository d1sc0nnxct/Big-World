namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Safety net for "minValue must be less than maxValue" (UnifiedRandom.Next(min, max) with min &gt; max).
/// <para/>
/// This was the most reported crash of the mod for years (Marble, Mushroom Patches, Jungle, Reset...), usually on
/// custom sizes, extreme layer positions or after an aborted generation, where some computed range ends up
/// backwards. During world generation only, such a range is swapped instead of failing the whole world, and the first
/// occurrence is logged with its stack trace so the real cause can still be found.
/// <para/>
/// It is the generator itself that swaps them: the world generator's random generators are created as
/// <see cref="Generator" />. A detour on UnifiedRandom.Next, called tens of millions of times, was measurable.
/// </summary>
public static class SafeRandom
{
	private static bool Applied;
	private static int Swaps;

	public static void Enable()
	{
		if (Applied)
			return;
		Swaps = 0;
		Applied = true;
		IL_WorldGenerator.GenerateWorld += UseGenerator;
	}

	public static void Disable()
	{
		if (!Applied)
			return;
		Applied = false;
		IL_WorldGenerator.GenerateWorld -= UseGenerator;
		if (Swaps > 0)
			BigWorldMod.Instance.Logger.Warn($"{Swaps} backwards random range(s) were corrected during world generation");
	}

	/// <summary>Vanilla creates WorldGen.genRand and Main.rand again before every pass</summary>
	private static void UseGenerator(ILContext il)
	{
		ILCursor cursor = new(il);
		int count = 0;
		while (cursor.TryGotoNext(MoveType.Before, i => i.MatchNewobj<UnifiedRandom>()))
		{
			cursor.Next!.Operand = il.Import(typeof(Generator).GetConstructor(new[] { typeof(int) })!);
			cursor.Index++;
			count++;
		}

		cursor.Index = 0;
		if (cursor.TryGotoNext(MoveType.Before,
			    i => i.MatchLdfld<GenPass>("Weight") || i.MatchCallvirt<GenPass>("get_Weight"),
			    i => i.MatchCallvirt<GenerationProgress>(nameof(GenerationProgress.Start))))
		{
			cursor.EmitDup();
			cursor.EmitDelegate(StuckWatch.Enter);
		}

		// Already replaced while the live viewer is used
		cursor.Index = 0;
		if (cursor.TryGotoNext(MoveType.Before, i => i.MatchCallvirt<GenPass>(nameof(GenPass.Apply))))
		{
			cursor.Remove();
			cursor.EmitDelegate(PassGuard.Apply);
		}

		if (count == 0)
			BigWorldMod.Instance.Logger.Warn("WorldGenerator.GenerateWorld changed, backwards random ranges are not corrected");
	}

	public sealed class Generator : UnifiedRandom
	{
		public Generator(int seed) : base(seed)
		{
		}

		public override double NextDouble()
		{
			if (StuckWatch.Wanted)
				StuckWatch.Capture();
			return base.NextDouble();
		}

		public override int Next(int maxValue)
		{
			if (StuckWatch.Wanted)
				StuckWatch.Capture();
			return base.Next(maxValue);
		}

		public override int Next(int minValue, int maxValue)
		{
			if (StuckWatch.Wanted)
				StuckWatch.Capture();
			return minValue <= maxValue ? base.Next(minValue, maxValue) : Swapped(minValue, maxValue);
		}

		private int Swapped(int minValue, int maxValue)
		{
			if (Interlocked.Increment(ref Swaps) == 1)
				BigWorldMod.Instance.Logger.Warn(
					$"Backwards random range ({minValue}, {maxValue}) during world generation, swapped instead of crashing:\n{Environment.StackTrace}");
			return base.Next(maxValue, minValue);
		}
	}
}
