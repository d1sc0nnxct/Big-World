using static Terraria.ID.NPCID;

namespace AdvancedWorldGen.SpecialOptions.Halloween;

public static class HalloweenCommon
{
	public static void Setup()
	{
		On_Main.checkHalloween += MainOnCheckHalloween;
		// On_NPC.SetDefaults += HalloweenSwap;
		On_Player.KillMe += SpawnGhostOnPlayerDeath;
		On_NPC.DoesntDespawnToInactivity += NoGhostDespawn;
		IL_Player.UpdateGraveyard += PermanentGraveyard;
	}

	private static void MainOnCheckHalloween(On_Main.orig_checkHalloween orig)
	{
		if (OptionHelper.OptionsContains("Spooky"))
			Main.halloween = true;
		else
			orig();
	}

	private static void HalloweenSwap(On_NPC.orig_SetDefaults orig, NPC self, int type,
		NPCSpawnParams spawnParams)
	{
		orig(self, type, spawnParams);
		if (!OptionHelper.OptionsContains("Spooky")) return;
		switch (self.aiStyle)
		{
			case 1 when Main.hardMode && self.type != HoppinJack:
				orig(self, HoppinJack, spawnParams);
				break;
			case 24:
				orig(self, Raven, spawnParams);
				break;
		}

		self.netUpdate = true;
	}

	private static void SpawnGhostOnPlayerDeath(On_Player.orig_KillMe orig, Player self,
		PlayerDeathReason damageSource, double dmg, int hitDirection, bool pvp)
	{
		orig(self, damageSource, dmg, hitDirection, pvp);
		if (Main.netMode == NetmodeID.MultiplayerClient ||
		    !OptionHelper.OptionsContains("Spooky")) return;
		int index = NPC.NewNPC(Entity.GetSource_NaturalSpawn(), (int)self.Center.X, (int)self.Center.Y, Ghost);
		if (index < Main.maxNPCs)
			Main.npc[index].netUpdate = true;
	}

	private const int MaxPersistentGhosts = 5;

	private static bool NoGhostDespawn(On_NPC.orig_DoesntDespawnToInactivity orig, NPC self)
	{
		// Ghosts that never despawned piled up (one per player death, plus kills) until they filled the enemy spawn
		// cap and nothing else spawned. Only a few of them are kept around now.
		if (self.type == Ghost && OptionHelper.OptionsContains("Spooky"))
		{
			int ghosts = 0;
			foreach (NPC npc in Main.npc)
				if (npc.active && npc.type == Ghost && ++ghosts > MaxPersistentGhosts)
					return orig(self);
			return true;
		}

		return orig(self);
	}

	private static void PermanentGraveyard(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchStloc(0)))
		{
			AdvancedWorldGenMod.Instance.Logger.Warn("Player.UpdateGraveyard was changed by another mod, the permanent Spooky graveyard edit is skipped");
			return;
		}

		cursor.OptionContains("Spooky");
		ILLabel label = cursor.DefineLabel();

		cursor.Emit(OpCodes.Brfalse_S, label);
		cursor.Emit(OpCodes.Ldc_R4, 1f);
		cursor.Emit(OpCodes.Stloc_0);

		cursor.MarkLabel(label);
	}

	public static void InsertTasks(List<GenPass> tasks)
	{
		if (!OptionHelper.OptionsContains("Spooky"))
			return;
		int passIndex = tasks.FindIndex(pass => pass.Name == "Micro Biomes");
		if (passIndex != -1)
		{
			tasks.Insert(++passIndex, new Graveyards());
			tasks.Insert(++passIndex, new HaloweenTraps());
		}
	}
}