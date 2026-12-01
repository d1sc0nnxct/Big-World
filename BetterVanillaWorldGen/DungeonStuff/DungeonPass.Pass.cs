namespace AdvancedWorldGen.BetterVanillaWorldGen.DungeonStuff;

public partial class DungeonPass : ControlledWorldGenPass
{
	public DungeonPass() : base("Dungeon", 477.1963f)
	{
	}

	protected override void ApplyPass()
	{
		Progress.Message = Language.GetTextValue("LegacyWorldGen.58");
		int dungeonX = GenVars.dungeonLocation;
		int dungeonY;
		bool solidGround = false;
		if (WorldGen.drunkWorldGen)
		{
			// Vanilla uses a fixed 70 tiles below the surface. Scaling it with the world height put the drunk
			// dungeon far too deep in big worlds (GitHub issue #11); only grow it a little for very tall worlds.
			dungeonY = (int)Main.worldSurface + 70 + Math.Max(0, Main.maxTilesY - 2400) / 120;
		}
		else
		{
			dungeonY = (int)((Main.worldSurface + Main.rockLayer) / 2.0) +
			           WorldGen.genRand.Next(-200, 200) * Main.maxTilesY / 1200;
			for (int num665 = 0; num665 < 10; num665++)
				if (WorldGen.SolidTile(dungeonX, dungeonY + num665))
				{
					solidGround = true;
					break;
				}

			if (!solidGround)
			{
				int minX = (int)((Main.worldSurface + Main.rockLayer) / 2.0) + 200;
				for (; dungeonY < minX && !WorldGen.SolidTile(dungeonX, dungeonY + 10); dungeonY++)
				{
				}
			}
		}


		MakeDungeon(dungeonX, dungeonY);
	}
}