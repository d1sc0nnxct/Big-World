using static Terraria.ID.NPCID;

namespace AdvancedWorldGen.SpecialOptions.Halloween.NPCs;

public class HalloweenGlobalNPC : GlobalNPC
{
	public override bool PreAI(NPC npc)
	{
		return !OptionHelper.OptionsContains("Spooky") || (EyeOfCthulhu.PreAI(npc) && BrainOfCthulhu.PreAI(npc));
	}

	public override void AI(NPC npc)
	{
		if (!OptionHelper.OptionsContains("Spooky")) return;
		EyeOfCthulhu.AI(npc);
	}

	public override void PostAI(NPC npc)
	{
		if (!OptionHelper.OptionsContains("Spooky")) return;
		BrainOfCthulhu.PostAI(npc);
	}

	public override void OnKill(NPC npc)
	{
		if (!OptionHelper.OptionsContains("Spooky")) return;
		// Only the server (or single player) may spawn NPCs. This used to run only on multiplayer clients, creating
		// local ghosts the server never knew about (desynced NPC slots, enemies "not spawning" for joining players)
		if (Main.netMode != NetmodeID.MultiplayerClient && !npc.friendly && !npc.townNPC &&
		    npc.type != Ghost && npc.type != Wraith && Main.rand.NextBool(20))
		{
			int index = NPC.NewNPC(npc.GetSource_Death(), (int)npc.Center.X, (int)npc.Center.Y, Ghost);
			if (index < Main.maxNPCs)
				Main.npc[index].netUpdate = true;
		}

		BrainOfCthulhu.OnKill(npc);
	}

	public override void BossHeadSlot(NPC npc, ref int index)
	{
		if (!OptionHelper.OptionsContains("Spooky")) return;
		EyeOfCthulhu.BossHeadSlot(npc, ref index);
	}
}