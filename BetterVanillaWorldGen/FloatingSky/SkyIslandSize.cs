namespace BigWorld.BetterVanillaWorldGen.FloatingSky;

/// <summary>
/// "SkyIslands / Size" in the overhauled worldgen configuration: multiplies the size of sky islands and sky lakes.
/// Each vanilla island method starts by drawing its size and length (genRand.Next(100, 150), genRand.Next(20, 30) for
/// a normal island); both are multiplied. 1 leaves generation unchanged.
/// </summary>
public class SkyIslandSize : ModSystem
{
	public static double Scale = 1;

	private static readonly List<ILHook> Hooks = new();

	public override void Load()
	{
		foreach (string name in new[]
		         {
			         nameof(WorldGen.CloudIsland), nameof(WorldGen.CloudLake), nameof(WorldGen.SnowCloudIsland),
			         nameof(WorldGen.DesertCloudIsland)
		         })
			if (typeof(WorldGen).GetMethod(name) is { } method)
				try
				{
					Hooks.Add(new ILHook(method, ScaleSize));
				}
				catch (Exception exception)
				{
					Mod.Logger.Warn($"Sky island size: {name} keeps its vanilla size: {exception.Message}");
				}
	}

	public override void Unload()
	{
		foreach (ILHook hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	public override void PreWorldGen()
	{
		Scale = 1;
		try
		{
			if (OverhauledWorldGenConfigurator.Root?["SkyIslands"]?["Size"] is JValue value)
				Scale = Math.Max(0.1, value.Value<double>());
		}
		catch (Exception)
		{
			// Not a number: vanilla size
		}
	}

	public override void PostWorldGen()
	{
		Scale = 1;
	}

	private static void ScaleSize(ILContext il)
	{
		ILCursor cursor = new(il);
		FieldInfo scale = typeof(SkyIslandSize).GetField(nameof(Scale))!;
		for (int i = 0; i < 2; i++)
		{
			if (!cursor.TryGotoNext(MoveType.After,
				    instruction => instruction.MatchCallvirt<UnifiedRandom>(nameof(UnifiedRandom.Next)),
				    instruction => instruction.MatchConvR8()))
			{
				BigWorldMod.Instance.Logger.Warn($"Sky island size: {il.Method.Name} changed, keeps its vanilla size");
				return;
			}

			cursor.EmitLdsfld(scale);
			cursor.EmitMul();
		}
	}
}
