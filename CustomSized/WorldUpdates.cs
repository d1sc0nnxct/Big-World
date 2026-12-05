namespace BigWorld.CustomSized;

/// <summary>
/// The world randomly updates tiles every tick (grass and evil spreading, trees, herbs, vines...), as many as the world
/// has tiles: 18 times more on a 32000x12000 world than on a Large one, each going through every mod's hooks. That was
/// most of the time of a tick (22 ticks per second instead of 60 with many mods).
/// <para />
/// Setting "Full world updates only near players": on worlds bigger than Large, the world updates as many tiles as a
/// Large world, spread over all of it, and the areas around players, their beds and the world spawn are updated as
/// often as in vanilla. Far from them, things grow and spread more slowly. Also Calamity's extra herb growth, which
/// does the same.
/// <para />
/// On every world size, NPCs other mods place for good (saved with the world or never despawning, not counted for
/// spawns: Starlight River's Loot Wraiths next to chests, Spooky's idle cultists...) wait while no player is near
/// them. Every NPC goes through every mod's NPC hooks each tick: 75 Loot Wraiths alone took a quarter of a tick.
/// </summary>
public class WorldUpdates : ModSystem
{
	/// <summary>Tiles of a Large world</summary>
	private const double Reference = 8400.0 * 2400;

	private const int NearWidth = 1000, NearHeight = 700;

	private static readonly List<IDisposable> Hooks = new();

	private delegate void TileUpdate(int i, int j, bool checkNPCSpawns, int wallDist);

	private static TileUpdate? Overground, Underground;

	/// <summary>Unscaled rate of this tick, for the areas near players</summary>
	private static double Rate;

	private static double Owed;

	public override void Load()
	{
		const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
		Overground = typeof(WorldGen).GetMethod("UpdateWorld_OvergroundTile", flags)?.CreateDelegate<TileUpdate>();
		Underground = typeof(WorldGen).GetMethod("UpdateWorld_UndergroundTile", flags)?.CreateDelegate<TileUpdate>();
		Edit(typeof(WorldGen).GetMethod("UpdateWorld_Inner", flags), "WorldGen.UpdateWorld_Inner");
		On_WorldGen.UpdateWorld += NearPlayers;
		IL_Main.DoUpdateInWorld += SleepingNPCs;
	}

	public override void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		On_WorldGen.UpdateWorld -= NearPlayers;
		IL_Main.DoUpdateInWorld -= SleepingNPCs;
	}

	public override void PostSetupContent()
	{
		Lasting = new bool[NPCLoader.NPCCount];
		for (int type = NPCID.Count; type < NPCLoader.NPCCount; type++)
			if (NPCLoader.GetNPC(type) is { } npc)
			{
				Type kind = npc.GetType();
				Lasting[type] = kind.GetMethod(nameof(ModNPC.NeedSaving), Type.EmptyTypes)?.DeclaringType != typeof(ModNPC) ||
				                kind.GetMethod(nameof(ModNPC.CheckActive), Type.EmptyTypes)?.DeclaringType != typeof(ModNPC);
			}

		if (ModLoader.TryGetMod("CalamityMod", out Mod calamity))
			Edit(calamity.Code.GetType("CalamityMod.Systems.WorldMiscUpdateSystem")?.GetMethod("HandleTileGrowth",
				BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic), "Calamity's HandleTileGrowth");
	}

	/// <summary>Modded NPCs that are saved with the world or decide themselves when they despawn</summary>
	private static bool[] Lasting = Array.Empty<bool>();

	/// <summary>About three screens</summary>
	private const float Wake = 3000;

	private void SleepingNPCs(ILContext il)
	{
		ILCursor cursor = new(il);
		if (cursor.TryGotoNext(i => i.MatchCallvirt<NPC>(nameof(NPC.UpdateNPC))))
		{
			cursor.Remove();
			cursor.EmitDelegate(UpdateNPC);
		}
		else
			Mod.Logger.Info("Main.DoUpdateInWorld changed, NPCs far from players are not put to sleep");
	}

	private static void UpdateNPC(NPC npc, int i)
	{
		if (!Asleep(npc))
			npc.UpdateNPC(i);
	}

	private static bool Asleep(NPC npc)
	{
		if (!npc.dontCountMe || npc.townNPC || npc.boss || npc.type >= Lasting.Length || !Lasting[npc.type] ||
		    !WorldgenSettings.Instance.NearPlayerUpdates)
			return false;
		foreach (Player player in Main.player)
			if (player.active && !player.dead && Vector2.DistanceSquared(player.Center, npc.Center) < Wake * Wake)
				return false;
		return true;
	}

	/// <summary>The rate its random tile updates are counted with is scaled</summary>
	private void Edit(MethodInfo? method, string name)
	{
		if (method == null)
		{
			Mod.Logger.Info($"{name} changed, its random tile updates are not limited on huge worlds");
			return;
		}

		try
		{
			Hooks.Add(new ILHook(method, il =>
			{
				ILCursor cursor = new(il);
				int count = 0;
				while (cursor.TryGotoNext(MoveType.After, i => i.MatchCall(typeof(WorldGen), nameof(WorldGen.GetWorldUpdateRate))))
				{
					cursor.EmitDelegate(Scaled);
					count++;
				}

				if (count == 0)
					Mod.Logger.Info($"{name} changed, its random tile updates are not limited on huge worlds");
			}));
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"{name}: random tile updates are not limited on huge worlds", exception);
		}
	}

	private static double Share => WorldgenSettings.Instance.NearPlayerUpdates
		? Math.Min(1, Reference / ((double)Main.maxTilesX * Main.maxTilesY))
		: 1;

	private static double Scaled(double rate)
	{
		Rate = rate;
		return rate * Share;
	}

	/// <summary>What the areas near players miss, at vanilla's rate</summary>
	private static void NearPlayers(On_WorldGen.orig_UpdateWorld orig)
	{
		Rate = 0;
		orig();
		double share = Share;
		if (share >= 1 || Rate <= 0 || Main.remixWorld || Overground == null || Underground == null)
			return;

		int surface = (int)Main.worldSurface - 1, bottom = Main.maxTilesY - 20, width = Main.maxTilesX - 20;
		double area = (double)Main.maxTilesX * Main.maxTilesY;
		// Per tile of each band, as vanilla: 3e-5 and 1.5e-5 of the world's tiles, spread over the band
		double over = area * 3E-05f * Rate / ((double)width * (surface - 10)) * (1 - share);
		double under = area * 1.5E-05f * Rate / ((double)width * (bottom - surface)) * (1 - share);
		bool check = WorldGen.spawnDelay == 0;
		foreach (Rectangle near in Anchors())
		{
			Run(near, 10, surface, over, Overground, check);
			Run(near, surface, bottom, under, Underground, check);
		}
	}

	private static void Run(Rectangle near, int top, int bottom, double perTile, TileUpdate update, bool check)
	{
		int left = Math.Max(near.Left, 10), right = Math.Min(near.Right, Main.maxTilesX - 10);
		top = Math.Max(near.Top, top);
		bottom = Math.Min(near.Bottom, bottom);
		if (right <= left || bottom <= top)
			return;
		Owed += (double)(right - left) * (bottom - top) * perTile;
		for (; Owed >= 1; Owed--)
			update(WorldGen.genRand.Next(left, right), WorldGen.genRand.Next(top, bottom), check, 3);
	}

	/// <summary>Around players, their beds and the world spawn; the same place once</summary>
	private static IEnumerable<Rectangle> Anchors()
	{
		HashSet<Point> points = new() { new Point(Main.spawnTileX, Main.spawnTileY) };
		foreach (Player player in Main.player)
		{
			if (!player.active)
				continue;
			points.Add(player.Center.ToTileCoordinates());
			if (player.SpawnX >= 0 && player.SpawnY >= 0)
				points.Add(new Point(player.SpawnX, player.SpawnY));
		}

		// Overlapping areas count once: rounded to half an area
		return points.Select(point => new Point(point.X / (NearWidth / 2), point.Y / (NearHeight / 2))).Distinct()
			.Select(cell => new Rectangle(cell.X * (NearWidth / 2) - NearWidth / 4, cell.Y * (NearHeight / 2) - NearHeight / 4, NearWidth, NearHeight));
	}
}
