using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Terraria.ObjectData;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Opt-in multithreaded world generation (setting "Multithreaded"): parts of steps run on every core, each on a strip of
/// the world 256 tiles wide. While strips run, one only writes inside itself and the strips next to it are not running
/// (even strips first, then odd ones); what would cross a strip is done afterwards, alone, in a fixed order. The same
/// seed and mods give the same world whatever the number of cores, but not the world made without this setting.
/// <para />
/// So far: the liquid check of "Settle Liquids" (<see cref="WorldGen.WaterCheck" />, after each round of settling), which
/// draws no random numbers. Other mods' steps are never run in parallel.
/// <para />
/// Settling itself (Liquid.QuickWater) was tried on strips: oceans are wider than a strip so it gained nothing, and the
/// changed order left the water less settled, which tripled the time of the liquid simulation after it.
/// </summary>
public static class Multithreaded
{
	public const int StripWidth = 256;

	private static bool Enabled, Used;

	/// <summary>RoA's own copy of the liquid check, which only adds this to lava killing tiles (its Primordial Trees)</summary>
	private static Func<int, int, bool>? LavaKills;

	private const string RoACheck = "RoA.Common.Tiles.MakePrimordialTreeImmuneToLava";

	/// <summary>Cores used; BW_THREADS sets it for tests</summary>
	private static int Threads =>
		int.TryParse(Environment.GetEnvironmentVariable("BW_THREADS"), out int threads) && threads > 0 ? threads : Environment.ProcessorCount;

	public static void Enable()
	{
		if (Enabled || !WorldgenSettings.Instance.Multithreaded)
			return;
		if (!GameVersion.OverhaulMatchesGame)
		{
			BigWorldMod.Instance.Logger.Warn("Multithreaded world generation: this game version is not supported, it stays single-threaded");
			return;
		}

		MethodInfo waterCheck = typeof(WorldGen).GetMethod(nameof(WorldGen.WaterCheck))!;
		LavaKills = null;
		if (DetourManager.GetDetourInfo(waterCheck).Detours.Where(detour => detour.IsApplied).Select(detour => detour.Entry.DeclaringType)
			    .ToArray() is [{ FullName: RoACheck } roa] && ModCompatibility.ForeignILHookOwners(waterCheck).Count == 0 &&
		    ModLoader.TryGetMod("RoA", out Mod roaMod) && roaMod.GetContent<ILoadable>().FirstOrDefault(content => content.GetType() == roa) is { } check)
			LavaKills = roa.GetMethod("CheckTile", BindingFlags.Instance | BindingFlags.NonPublic)?.CreateDelegate<Func<int, int, bool>>(check);
		HashSet<string> owners = LavaKills != null ? new HashSet<string>() : ModCompatibility.ForeignHookOwners(waterCheck);
		if (owners.Count > 0)
		{
			BigWorldMod.Instance.Logger.Info($"Multithreaded world generation: liquids are changed by {string.Join(", ", owners)}, they stay single-threaded");
			return;
		}

		On_WorldGen.WaterCheck += WaterCheck;
		Enabled = true;
		Used = false;
		BigWorldMod.Instance.Logger.Warn(
			$"Multithreaded world generation (experimental) on {Threads} cores: this world differs from one made with the same seed without it" +
			(LavaKills != null ? " (with RoA's liquid check)" : ""));
	}

	public static void Disable()
	{
		if (!Enabled)
			return;
		Enabled = false;
		On_WorldGen.WaterCheck -= WaterCheck;
	}

	/// <summary>
	/// work(strip, left, right) for every strip of the world, even strips then odd ones, on every core. The first failure,
	/// in strip order, is thrown on this thread once its half is done.
	/// </summary>
	public static void RunStrips(Action<int, int, int> work)
	{
		int count = (Main.maxTilesX + StripWidth - 1) / StripWidth;
		Exception?[] errors = new Exception?[count];
		ParallelOptions options = new() { MaxDegreeOfParallelism = Threads };
		for (int parity = 0; parity < 2; parity++)
		{
			Parallel.For(0, (count + 1 - parity) / 2, options, half =>
			{
				int strip = half * 2 + parity;
				try
				{
					work(strip, strip * StripWidth, Math.Min(Main.maxTilesX, (strip + 1) * StripWidth));
				}
				catch (Exception exception)
				{
					errors[strip] = exception;
				}
			});
			if (errors.FirstOrDefault(error => error != null) is { } failure)
				ExceptionDispatchInfo.Throw(failure);
		}
	}

	private static bool Open(Tile tile)
	{
		return !tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType];
	}

	private static void WaterCheck(On_WorldGen.orig_WaterCheck orig)
	{
		if (!WorldGen.gen)
		{
			orig();
			return;
		}

		if (!Used)
		{
			Used = true;
			BigWorldMod.Instance.Logger.Info("Multithreaded world generation: liquid check used");
		}

		Liquid.tilesIgnoreWater(ignoreSolids: true);
		Liquid.numLiquid = 0;
		LiquidBuffer.numLiquidBuffer = 0;
		try
		{
			int count = (Main.maxTilesX + StripWidth - 1) / StripWidth;
			// Tiles that may die in liquid (negative x) and liquids to wake up, in vanilla's order
			List<Point>[] found = new List<Point>[count];
			RunStrips((strip, left, right) =>
			{
				List<Point> list = new();
				for (int x = Math.Max(1, left); x < Math.Min(right, Main.maxTilesX - 1); x++)
				for (int y = Main.maxTilesY - 2; y > 0; y--)
				{
					Tile tile = Main.tile[x, y];
					tile.CheckingLiquid = false;
					if (tile.LiquidAmount == 0)
						continue;
					if (!Open(tile))
					{
						tile.LiquidAmount = 0;
						continue;
					}

					if (tile.HasTile)
						list.Add(new Point(-x - 1, y));
					bool wake = false;
					Tile below = Main.tile[x, y + 1];
					if (Open(below) && below.LiquidAmount < 255)
					{
						if (below.LiquidAmount > 250)
							below.LiquidAmount = 255;
						else
							wake = true;
					}

					Tile leftTile = Main.tile[x - 1, y], rightTile = Main.tile[x + 1, y];
					if ((Open(leftTile) && leftTile.LiquidAmount != tile.LiquidAmount) || (Open(rightTile) && rightTile.LiquidAmount != tile.LiquidAmount))
						wake = true;
					if (tile.LiquidType == LiquidID.Lava && (Other(leftTile) || Other(rightTile) || Other(Main.tile[x, y - 1]) || Other(below)))
						wake = true;
					if (wake)
						list.Add(new Point(x, y));
				}

				found[strip] = list;
			});

			foreach (Point place in found.SelectMany(list => list))
				if (place.X < 0)
				{
					int x = -place.X - 1;
					Tile tile = Main.tile[x, place.Y];
					if (tile.HasTile && tile.LiquidAmount > 0 &&
					    (tile.LiquidType == LiquidID.Lava
						    ? TileObjectData.CheckLavaDeath(tile) && LavaKills?.Invoke(x, place.Y) != false
						    : TileObjectData.CheckWaterDeath(tile)))
						WorldGen.KillTile(x, place.Y);
				}
				else
					Liquid.AddWater(place.X, place.Y);
		}
		finally
		{
			Liquid.tilesIgnoreWater(ignoreSolids: false);
		}
	}

	/// <summary>Lava next to another liquid</summary>
	private static bool Other(Tile tile)
	{
		return tile.LiquidAmount > 0 && tile.LiquidType != LiquidID.Lava;
	}
}
