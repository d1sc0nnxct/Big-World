namespace BigWorld.SpecialOptions;

/// <summary>
/// "Opposite" option: swaps the world's biomes for their opposite once generation is done. Sand and snow, Corruption
/// and Crimson, Jungle and Glowing Mushroom (so the mushroom patches become small jungle patches), and the sky islands
/// get underworld blocks, lava lakes and Shadow Chest loot.
/// </summary>
public class OppositeReplacer : TileReplacer
{
	private static readonly int[] UnderworldLoot =
		{ ItemID.Sunfury, ItemID.FlowerofFire, ItemID.DarkLance, ItemID.HellwingBow, ItemID.Flamelash };

	public OppositeReplacer() : base("Opposite")
	{
		Dictionary<int, int> sandSnow = Swaps(
			(TileID.Sand, TileID.SnowBlock), (TileID.Sandstone, TileID.IceBlock), (TileID.HardenedSand, TileID.Slush),
			(TileID.Ebonsand, TileID.CorruptIce), (TileID.Crimsand, TileID.FleshIce), (TileID.Pearlsand, TileID.HallowedIce));
		sandSnow[TileID.CorruptSandstone] = TileID.CorruptIce;
		sandSnow[TileID.CorruptHardenedSand] = TileID.CorruptIce;
		sandSnow[TileID.CrimsonSandstone] = TileID.FleshIce;
		sandSnow[TileID.CrimsonHardenedSand] = TileID.FleshIce;
		sandSnow[TileID.HallowSandstone] = TileID.HallowedIce;
		sandSnow[TileID.HallowHardenedSand] = TileID.HallowedIce;

		Dictionary<int, int> evil = Swaps(
			(TileID.Ebonstone, TileID.Crimstone), (TileID.CorruptGrass, TileID.CrimsonGrass),
			(TileID.Ebonsand, TileID.Crimsand), (TileID.CorruptIce, TileID.FleshIce),
			(TileID.CorruptSandstone, TileID.CrimsonSandstone), (TileID.CorruptHardenedSand, TileID.CrimsonHardenedSand),
			(TileID.CorruptJungleGrass, TileID.CrimsonJungleGrass), (TileID.CorruptPlants, TileID.CrimsonPlants),
			(TileID.CorruptThorns, TileID.CrimsonThorns));

		Dictionary<int, int> jungle = Swaps((TileID.JungleGrass, TileID.MushroomGrass));
		foreach (int plant in new[]
		         {
			         TileID.JunglePlants, TileID.JunglePlants2, TileID.JungleVines, TileID.JungleThorns,
			         TileID.MushroomPlants
		         })
			jungle[plant] = None;

		// Both swaps apply to the same tile (corrupt sand becomes crimson ice)
		foreach (int from in sandSnow.Keys.Union(evil.Keys).Union(jungle.Keys))
		{
			int to = Apply(jungle, Apply(evil, Apply(sandSnow, from)));
			if (to != from)
				UpdateDictionary(to, from);
		}

		// Sky islands: underworld blocks and lava instead of clouds and water
		foreach ((int from, int to) in new[]
		         {
			         (TileID.Cloud, TileID.Ash), (TileID.RainCloud, TileID.Ash),
			         (TileID.SnowCloud, TileID.Ash), (TileID.Sunplate, TileID.HellstoneBrick),
			         (TileID.Grass, TileID.AshGrass), (TileID.Dirt, TileID.Ash)
		         })
			SpecialCases.Add(from, new SpecialCase(to, (_, y, _) => y < SkyLimit));
		SpecialCases.Add(Water, new SpecialCase(Lava, (_, y, _) => y < SkyLimit));
	}

	/// <summary>Above this, only sky islands (worldSurface is only known once the terrain is generated)</summary>
	private static int SkyLimit => (int)(Main.worldSurface * 0.35);

	private static Dictionary<int, int> Swaps(params (int a, int b)[] pairs)
	{
		Dictionary<int, int> swaps = new();
		foreach ((int a, int b) in pairs)
		{
			swaps[a] = b;
			swaps[b] = a;
		}

		return swaps;
	}

	private static int Apply(Dictionary<int, int> swaps, int type)
	{
		return type != None && swaps.TryGetValue(type, out int to) ? to : type;
	}

	protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
	{
		base.ApplyPass(progress, configuration);

		// Snow ceilings turned into sand would collapse in game: unsupported sand becomes hardened sand
		Dictionary<int, int> hardened = new()
		{
			[TileID.Sand] = TileID.HardenedSand, [TileID.Ebonsand] = TileID.CorruptHardenedSand,
			[TileID.Crimsand] = TileID.CrimsonHardenedSand, [TileID.Pearlsand] = TileID.HallowHardenedSand
		};
		for (int x = 0; x < Main.maxTilesX; x++)
		for (int y = 0; y < Main.maxTilesY - 1; y++)
		{
			Tile tile = Main.tile[x, y];
			if (tile.HasTile && hardened.TryGetValue(tile.TileType, out int type) &&
			    !WorldGen.SolidTile(x, y + 1))
				tile.TileType = (ushort)type;
		}

		// The world's evil flips too (orbs and hearts, altars), except with both evils
		if (!OptionHelper.OptionsContains("Drunk.Crimruption"))
		{
			WorldGen.crimson = !WorldGen.crimson;
			for (int x = 0; x < Main.maxTilesX; x++)
			for (int y = 0; y < Main.maxTilesY; y++)
			{
				Tile tile = Main.tile[x, y];
				if (!tile.HasTile)
					continue;
				if (tile.TileType == TileID.ShadowOrbs)
					tile.TileFrameX = (short)((tile.TileFrameX + 36) % 72);
				else if (tile.TileType == TileID.DemonAltar)
					tile.TileFrameX = (short)((tile.TileFrameX + 54) % 108);
			}
		}

		// Skyware Chests become Shadow Chests with underworld loot
		foreach (Chest? chest in Main.chest)
		{
			if (chest == null || chest.y >= SkyLimit)
				continue;
			Tile tile = Main.tile[chest.x, chest.y];
			if (tile.TileType != TileID.Containers || tile.TileFrameX / 36 != 13)
				continue;
			for (int dx = 0; dx < 2; dx++)
			for (int dy = 0; dy < 2; dy++)
				Main.tile[chest.x + dx, chest.y + dy].TileFrameX = (short)(36 * 4 + 18 * dx);
			chest.item[0].SetDefaults(WorldGen.genRand.Next(UnderworldLoot));
		}
	}
}
