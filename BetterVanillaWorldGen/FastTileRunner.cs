using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using BigWorld.Helper;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Faster copy of <see cref="WorldGen.TileRunner" /> (Terraria 1.4.4), the "brush" behind most world generation passes
/// (jungle, rocks, dirt, holes, caves, ores...).
/// <para />
/// It does exactly what vanilla does, drawing the same random numbers in the same order, so a seed gives the same
/// world. The difference is the random number generator: vanilla calls <c>genRand.Next(-10, 11)</c> for nearly every
/// tile under the brush, and each call goes through a virtual call. Here the
/// generator's state is read directly and its algorithm inlined.
/// <para />
/// Only used during world generation, on Terraria 1.4.4, when <c>genRand</c> is a plain <see cref="UnifiedRandom" /> and
/// no other mod hooks TileRunner or the generator (their hook would otherwise be skipped).
/// </summary>
public static class FastTileRunner
{
	private static bool Applied;

	/// <summary>Set when another mod hooks TileRunner or the random generator during generation: vanilla from then on</summary>
	private static volatile bool Bypass;

	private static HashSet<MethodBase> Watched = new();

	public static void Enable()
	{
		if (Applied || !GameVersion.OverhaulMatchesGame)
			return;
		MethodInfo? tileRunner = typeof(WorldGen).GetMethod(nameof(WorldGen.TileRunner));
		if (tileRunner == null)
			return;

		// The copy skips vanilla's TileRunner body (and IL edits to it) and reads the generator directly (skipping hooks
		// on UnifiedRandom), so any other mod hooking either one gets the vanilla path
		Watched = new HashSet<MethodBase>(typeof(UnifiedRandom).GetMethods(
				BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{ tileRunner };
		HashSet<string> owners = new();
		foreach (MethodBase method in Watched)
			owners.UnionWith(ModCompatibility.ForeignHookOwners(method));
		if (owners.Count > 0)
		{
			BigWorldMod.Instance.Logger.Info(
				$"WorldGen.TileRunner or the world generation random generator is modified by {string.Join(", ", owners)}, using the vanilla TileRunner so their changes apply");
			return;
		}

		try
		{
			// Fails here, not mid-generation, if a tModLoader update renamed the generator's fields
			UnifiedRandom probe = new(1);
			_ = SeedArray(probe);
			_ = INext(probe);
			_ = INextP(probe);
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn($"Fast TileRunner disabled: {exception.Message}");
			return;
		}

		Bypass = false;
		DetourManager.DetourApplied += OnDetourApplied;
		DetourManager.ILHookApplied += OnILHookApplied;
		On_WorldGen.TileRunner += Run;
		Applied = true;
	}

	public static void Disable()
	{
		if (!Applied)
			return;
		On_WorldGen.TileRunner -= Run;
		DetourManager.DetourApplied -= OnDetourApplied;
		DetourManager.ILHookApplied -= OnILHookApplied;
		Applied = false;
	}

	private static void OnDetourApplied(DetourInfo info)
	{
		CheckLateHook(info.Method.Method, info.Entry.DeclaringType?.Assembly);
	}

	private static void OnILHookApplied(ILHookInfo info)
	{
		CheckLateHook(info.Method.Method, info.ManipulatorMethod.DeclaringType?.Assembly);
	}

	/// <summary>A mod hooking TileRunner or the generator mid-generation (in its own pass) still gets its change</summary>
	private static void CheckLateHook(MethodBase method, Assembly? owner)
	{
		if (Bypass || owner == typeof(FastTileRunner).Assembly || !Watched.Contains(method))
			return;
		Bypass = true;
		BigWorldMod.Instance.Logger.Info(
			$"{method.DeclaringType?.Name}.{method.Name} was hooked by {owner?.GetName().Name} during world generation, using the vanilla TileRunner from now on");
	}

	private static void Run(On_WorldGen.orig_TileRunner orig, int i, int j, double strength, int steps, int type,
		bool addTile, double speedX, double speedY, bool noYChange, bool overRide, int ignoreTileType)
	{
		// Only hooked between PreWorldGen and PostWorldGen. WorldGen.generatingWorld can't be used: dedicated servers
		// generate without setting it.
		UnifiedRandom rand = WorldGen.genRand;
		Type generator = rand.GetType();
		if (Bypass || (generator != typeof(UnifiedRandom) && generator != typeof(SafeRandom.Generator)))
			orig(i, j, strength, steps, type, addTile, speedX, speedY, noYChange, overRide, ignoreTileType);
		else
			TileRunner(rand, i, j, strength, steps, type, addTile, speedX, speedY, noYChange, overRide,
				ignoreTileType);
	}

	#region UnifiedRandom internals

	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "SeedArray")]
	private static extern ref int[] SeedArray(UnifiedRandom rand);

	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "inext")]
	private static extern ref int INext(UnifiedRandom rand);

	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "inextp")]
	private static extern ref int INextP(UnifiedRandom rand);

	/// <summary>
	/// The generator's state in local variables: its fields would be read and written again for every draw. Written back
	/// (<see cref="Save" />) before any call that could draw, and at the end.
	/// </summary>
	private struct Generator
	{
		private readonly UnifiedRandom Rand;
		private readonly int[] Seeds;
		private int Next;
		private int NextP;

		public Generator(UnifiedRandom rand)
		{
			Rand = rand;
			Seeds = SeedArray(rand);
			Next = INext(rand);
			NextP = INextP(rand);
		}

		public void Save()
		{
			INext(Rand) = Next;
			INextP(Rand) = NextP;
		}

		public void Load()
		{
			Next = INext(Rand);
			NextP = INextP(Rand);
		}

		/// <summary>UnifiedRandom.InternalSample</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int Sample()
		{
			int num = Next + 1;
			if (num >= 56)
				num = 1;
			int num2 = NextP + 1;
			if (num2 >= 56)
				num2 = 1;
			ref int seeds = ref MemoryMarshal.GetArrayDataReference(Seeds); // 56 long, both indices are 1 to 55
			int num3 = Unsafe.Add(ref seeds, num) - Unsafe.Add(ref seeds, num2);
			if (num3 == int.MaxValue)
				num3--;
			if (num3 < 0)
				num3 += int.MaxValue;
			Unsafe.Add(ref seeds, num) = num3;
			Next = num;
			NextP = num2;
			return num3;
		}

		/// <summary>Draws <paramref name="count" /> numbers without using them</summary>
		public void Skip(int count)
		{
			int num = Next, num2 = NextP;
			int[] seeds = Seeds;
			while (count > 0)
			{
				if (++num >= 56)
					num = 1;
				if (++num2 >= 56)
					num2 = 1;
				// As many as fit before either index wraps
				int run = Math.Min(count, 56 - Math.Max(num, num2));
				int k = 0;
				// The two indices are 21 or 34 apart: 8 lanes never read what they write
				if (Vector256.IsHardwareAccelerated)
					for (; k + 8 <= run; k += 8)
					{
						Vector256<int> value = Vector256.LoadUnsafe(ref seeds[num + k]) -
						                       Vector256.LoadUnsafe(ref seeds[num2 + k]);
						value += Vector256.Equals(value, Vector256.Create(int.MaxValue)); // -1 where equal
						value += Vector256.ShiftRightArithmetic(value, 31) & Vector256.Create(int.MaxValue);
						value.StoreUnsafe(ref seeds[num + k]);
					}

				for (; k < run; k++)
				{
					int num3 = seeds[num + k] - seeds[num2 + k];
					if (num3 == int.MaxValue)
						num3--;
					if (num3 < 0)
						num3 += int.MaxValue;
					seeds[num + k] = num3;
				}

				num += run - 1;
				num2 += run - 1;
				count -= run;
			}

			Next = num;
			NextP = num2;
		}
	}

	/// <summary>UnifiedRandom.Next(minValue, maxValue) for the small constant ranges TileRunner uses</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static int Next(ref Generator rand, int minValue, int maxValue)
	{
		return (int)((double)rand.Sample() * 4.656612875245797E-10 * (double)((long)maxValue - minValue)) + minValue;
	}

	/// <summary>UnifiedRandom.Next(maxValue)</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static int Next(ref Generator rand, int maxValue)
	{
		return (int)((double)rand.Sample() * 4.656612875245797E-10 * (double)maxValue);
	}

	#endregion

	/// <summary>Tile.lava(bool) (internal in tModLoader)</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static void SetLava(Tile tile, bool lava)
	{
		if (lava)
			tile.LiquidType = LiquidID.Lava;
		else if (tile.LiquidType == LiquidID.Lava)
			tile.LiquidType = LiquidID.Water;
	}

	// Kept as close to the decompiled vanilla method as possible (same statements, same order of random draws), so it
	// can be diffed against it when tModLoader updates. Only the random generator calls and tile accessors differ.
	private static void TileRunner(UnifiedRandom unifiedRandom, int i, int j, double strength, int steps, int type,
		bool addTile, double speedX, double speedY, bool noYChange, bool overRide, int ignoreTileType)
	{
		Generator rand = new(unifiedRandom);
		bool drunkWorldGen = WorldGen.drunkWorldGen;
		bool remixWorldGen = WorldGen.remixWorldGen;
		bool getGoodWorldGen = WorldGen.getGoodWorldGen;
		if (!GenVars.mudWall)
		{
			if (drunkWorldGen)
			{
				strength *= 1.0 + (double)Next(ref rand, -80, 81) * 0.01;
				steps = (int)((double)steps * (1.0 + (double)Next(ref rand, -80, 81) * 0.01));
			}
			else if (remixWorldGen)
			{
				strength *= 1.0 + (double)Next(ref rand, -50, 51) * 0.01;
			}
			else if (getGoodWorldGen && type != 57)
			{
				strength *= 1.0 + (double)Next(ref rand, -80, 81) * 0.015;
				steps += Next(ref rand, 3);
			}
		}

		double num = strength;
		double num2 = steps;
		Vector2D val = default;
		val.X = i;
		val.Y = j;
		Vector2D val2 = default;
		val2.X = (double)Next(ref rand, -10, 11) * 0.1;
		val2.Y = (double)Next(ref rand, -10, 11) * 0.1;
		if (speedX != 0.0 || speedY != 0.0)
		{
			val2.X = speedX;
			val2.Y = speedY;
		}

		bool flag = type == 368;
		bool flag2 = type == 367;
		bool lava = false;
		if (getGoodWorldGen && Next(ref rand, 4) == 0)
			lava = true;

		Tilemap tiles = Main.tile;
		int maxTilesX = Main.maxTilesX;
		int maxTilesY = Main.maxTilesY;
		int beachDistance = WorldGen.beachDistance;
		double worldSurface = Main.worldSurface;
		bool[] tileStone = Main.tileStone;
		bool[] canBeCleared = TileID.Sets.CanBeClearedDuringGeneration;
		bool typeIsOre = type >= 0 && TileID.Sets.Ore[type];
		bool typeIsStone = type >= 0 && tileStone[type];
		double halfStrength = strength * 0.5;
		double reach = halfStrength * (1.0 + (double)10 * 0.015);
		bool skipOutside = ignoreTileType < 0 && !(drunkWorldGen && type == 57);
		while (num > 0.0 && num2 > 0.0)
		{
			if (drunkWorldGen && Next(ref rand, 30) == 0)
			{
				val.X += (double)Next(ref rand, -100, 101) * 0.05;
				val.Y += (double)Next(ref rand, -100, 101) * 0.05;
			}

			if (val.Y < 0.0 && num2 > 0.0 && type == 59)
				num2 = 0.0;
			num = strength * (num2 / (double)steps);
			num2 -= 1.0;
			int num3 = (int)(val.X - num * 0.5);
			int num4 = (int)(val.X + num * 0.5);
			int num5 = (int)(val.Y - num * 0.5);
			int num6 = (int)(val.Y + num * 0.5);
			if (num3 < 1)
				num3 = 1;
			if (num4 > maxTilesX - 1)
				num4 = maxTilesX - 1;
			if (num5 < 1)
				num5 = 1;
			if (num6 > maxTilesY - 1)
				num6 = maxTilesY - 1;
			for (int k = num3; k < num4; k++)
			{
				if (k < beachDistance + 50 || k >= maxTilesX - beachDistance - 50)
					lava = false;
				double dx = Math.Abs((double)k - val.X);
				int first = num5, last = num6;
				if (skipOutside)
				{
					// Tiles the biggest brush cannot reach: their random number is drawn, nothing else
					while (first < last && !(dx + Math.Abs((double)first - val.Y) < reach))
						first++;
					while (last > first && !(dx + Math.Abs((double)(last - 1) - val.Y) < reach))
						last--;
					rand.Skip(first - num5);
				}

				for (int l = first; l < last; l++)
				{
					if ((drunkWorldGen && l < maxTilesY - 300 && type == 57) ||
					    (ignoreTileType >= 0 && tiles[k, l].HasTile && tiles[k, l].TileType == ignoreTileType) ||
					    !(dx + Math.Abs((double)l - val.Y) <
					      halfStrength * (1.0 + (double)Next(ref rand, -10, 11) * 0.015)))
						continue;

					if (GenVars.mudWall && (double)l > worldSurface && tiles[k, l - 1].WallType != 2 &&
					    l < maxTilesY - 210 - Next(ref rand, 3) &&
					    dx + Math.Abs((double)l - val.Y) < strength * 0.45 * (1.0 + (double)Next(ref rand, -10, 11) * 0.01))
					{
						if (l > GenVars.lavaLine - Next(ref rand, 0, 4) - 50)
						{
							if (tiles[k, l - 1].WallType != 64 && tiles[k, l + 1].WallType != 64 &&
							    tiles[k - 1, l].WallType != 64 && tiles[k + 1, l].WallType != 64)
								PlaceWall(ref rand, k, l, 15);
						}
						else if (tiles[k, l - 1].WallType != 15 && tiles[k, l + 1].WallType != 15 &&
						         tiles[k - 1, l].WallType != 15 && tiles[k + 1, l].WallType != 15)
						{
							PlaceWall(ref rand, k, l, 64);
						}
					}

					Tile tile = tiles[k, l];
					if (type < 0)
					{
						if (tile.TileType == 53)
							continue;
						if (type == -2 && tile.HasTile && (l < GenVars.waterLine || l > GenVars.lavaLine))
						{
							tile.LiquidAmount = byte.MaxValue;
							SetLava(tile, lava);
							if (remixWorldGen)
							{
								if (l > GenVars.lavaLine && ((double)l < Main.rockLayer - 80.0 || l > maxTilesY - 350) &&
								    !WorldGen.oceanDepths(k, l))
									SetLava(tile, true);
							}
							else if (l > GenVars.lavaLine)
							{
								SetLava(tile, true);
							}
						}

						tile.HasTile = false;
						continue;
					}

					if (flag && dx + Math.Abs((double)l - val.Y) <
					    strength * 0.3 * (1.0 + (double)Next(ref rand, -10, 11) * 0.01))
						PlaceWall(ref rand, k, l, 180);
					if (flag2 && dx + Math.Abs((double)l - val.Y) <
					    strength * 0.3 * (1.0 + (double)Next(ref rand, -10, 11) * 0.01))
						PlaceWall(ref rand, k, l, 178);
					if (overRide || !tile.HasTile)
					{
						bool flag3 = typeIsStone && tile.TileType != 1;
						if (!canBeCleared[tile.TileType])
							flag3 = true;
						switch (tile.TileType)
						{
							case 53:
								if (type == 59 && GenVars.UndergroundDesertLocation.Contains(k, l))
									flag3 = true;
								if (type == 40)
									flag3 = true;
								if ((double)l < worldSurface && type != 59)
									flag3 = true;
								break;
							case 45:
							case 147:
							case 189:
							case 190:
							case 196:
							case 460:
								flag3 = true;
								break;
							case 396:
							case 397:
								flag3 = !typeIsOre;
								break;
							case 1:
								if (type == 59 && (double)l < worldSurface + (double)Next(ref rand, -50, 50))
									flag3 = true;
								break;
							case 367:
							case 368:
								if (type == 59)
									flag3 = true;
								break;
						}

						if (!flag3)
							tile.TileType = (ushort)type;
					}

					if (addTile)
					{
						tile.HasTile = true;
						tile.LiquidAmount = 0;
						SetLava(tile, false);
					}

					if (noYChange && (double)l < worldSurface && type != 59)
						tile.WallType = 2;
					if (type == 59 && l > GenVars.waterLine && tile.LiquidAmount > 0)
					{
						SetLava(tile, false);
						tile.LiquidAmount = 0;
					}
				}

				if (skipOutside)
					rand.Skip(num6 - last);
			}

			val += val2;
			if ((!drunkWorldGen || Next(ref rand, 3) != 0) && num > 50.0)
			{
				// Vanilla unrolls this as nested ifs: one extra move per threshold the current size exceeds
				foreach (double threshold in Thresholds)
				{
					if (!(num > threshold))
						break;
					val += val2;
					num2 -= 1.0;
					val2.Y += (double)Next(ref rand, -10, 11) * 0.05;
					val2.X += (double)Next(ref rand, -10, 11) * 0.05;
				}
			}

			val2.X += (double)Next(ref rand, -10, 11) * 0.05;
			if (drunkWorldGen)
				val2.X += (double)Next(ref rand, -10, 11) * 0.25;
			if (val2.X > 1.0)
				val2.X = 1.0;
			if (val2.X < -1.0)
				val2.X = -1.0;
			if (!noYChange)
			{
				val2.Y += (double)Next(ref rand, -10, 11) * 0.05;
				if (val2.Y > 1.0)
					val2.Y = 1.0;
				if (val2.Y < -1.0)
					val2.Y = -1.0;
			}
			else if (type != 59 && num < 3.0)
			{
				if (val2.Y > 1.0)
					val2.Y = 1.0;
				if (val2.Y < -1.0)
					val2.Y = -1.0;
			}

			if (type == 59 && !noYChange)
			{
				if (val2.Y > 0.5)
					val2.Y = 0.5;
				if (val2.Y < -0.5)
					val2.Y = -0.5;
				if (val.Y < Main.rockLayer + 100.0)
					val2.Y = 1.0;
				if (val.Y > (double)(maxTilesY - 300))
					val2.Y = -1.0;
			}
		}

		rand.Save();
	}

	private static void PlaceWall(ref Generator rand, int i, int j, int type)
	{
		rand.Save();
		WorldGen.PlaceWall(i, j, type, mute: true);
		rand.Load();
	}

	private static readonly double[] Thresholds =
		{ 50.0, 100.0, 150.0, 200.0, 250.0, 300.0, 400.0, 500.0, 600.0, 700.0, 800.0, 900.0 };
}
