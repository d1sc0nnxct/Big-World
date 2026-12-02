namespace BigWorld.SpecialOptions;

public class DrunkOptions
{
	private static bool WasDrunk;

	//After IL_19af : OptionContains("Drunk.Crimruption")
	public static void CrimruptionChest(ILContext il)
	{
		ILCursor cursor = new(il);

		for (int i = 0; i < 3; i++)
			if (!cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchLdsfld<WorldGen>("drunkWorldGen")))
			{
				// Nothing edited yet: safe to give up if another mod rewrote MakeDungeon
				BigWorldMod.Instance.Logger.Warn("WorldGen.MakeDungeon was changed by another mod, the Crimruption dungeon chest edit is skipped");
				return;
			}

		OrOptionContainsCrimruption(cursor);
	}

	private static void OrOptionContainsCrimruption(ILCursor cursor)
	{
		cursor.Remove();
		cursor.OptionContains("Drunk.Crimruption");
	}

	public static void AddDrunkEdits(List<GenPass> tasks)
	{
		// The "Drunk" sub-option turns drunkWorldGen on for the whole generation, and vanilla also reads it to place both
		// ores, both evils and the middle lava ocean. Each pass below sets drunkWorldGen to its own sub-option while it
		// runs: they used to be wrapped only when their sub-option was on, so with "Drunk" on they could not be turned
		// off. Not applied when the mod's "Drunk" option is off, so a world from the vanilla drunk seed text is unchanged.
		bool drunkBase = OptionHelper.OptionsContains("Drunk");
		if (drunkBase || OptionHelper.OptionsContains("Drunk.BothOres"))
		{
			int passIndex = tasks.FindIndex(pass => pass.Name == "Shinies");
			if (passIndex != -1)
			{
				tasks.Insert(passIndex, new PassLegacy("BothOres1", BothOres1));
				tasks.Insert(passIndex + 2, new PassLegacy("BothOres2", BothOres2));
			}
		}

		if (drunkBase || OptionHelper.OptionsContains("Drunk.Crimruption"))
		{
			int passIndex;
			if (!WorldgenSettings.Instance.FasterWorldgen)
			{
				passIndex = tasks.FindIndex(pass => pass.Name == "Corruption");
				if (passIndex != -1)
				{
					tasks.Insert(passIndex, new PassLegacy("Crimruption1", Crimruption1));
					tasks.Insert(passIndex + 2, new PassLegacy("Crimruption2", Crimruption2));
				}
			}

			passIndex = tasks.FindIndex(pass => pass.Name == "Tile Cleanup");
			if (passIndex != -1)
			{
				tasks.Insert(passIndex, new PassLegacy("Crimruption3", Crimruption1));
				tasks.Insert(passIndex + 2, new PassLegacy("Crimruption4", Crimruption2));
			}
		}

		if (drunkBase || OptionHelper.OptionsContains("Drunk.UndergroundDungeon"))
			Wrap(tasks, "Dungeon", "Drunk.UndergroundDungeon");

		// "Extra Statues": the No Traps statue amount, with or without the No Traps traps
		if (OptionHelper.OptionsContains("NoTraps") || OptionHelper.OptionsContains("NoTraps.ExtraStatues"))
		{
			int passIndex = tasks.FindIndex(pass => pass.Name == "Statues");
			if (passIndex != -1)
			{
				bool wasNoTraps = false;
				tasks.Insert(passIndex, new PassLegacy("ExtraStatues1", (_, _) =>
				{
					wasNoTraps = WorldGen.noTrapsWorldGen;
					WorldGen.noTrapsWorldGen = OptionHelper.OptionsContains("NoTraps.ExtraStatues");
				}));
				tasks.Insert(passIndex + 2, new PassLegacy("ExtraStatues2", (_, _) => WorldGen.noTrapsWorldGen = wasNoTraps));
			}
		}

		if (drunkBase || OptionHelper.OptionsContains("Drunk.MiddleLavaOcean"))
		{
			int passIndex = tasks.FindIndex(pass => pass.Name == "Underworld");
			if (passIndex != -1)
			{
				tasks.Insert(passIndex, new PassLegacy("MiddleLavaOcean1", Hell1));
				tasks.Insert(passIndex + 2, new PassLegacy("MiddleLavaOcean2", Hell2));
			}
		}
	}

	/// <summary>Sets drunkWorldGen to the sub-option's value while the pass runs</summary>
	private static void Wrap(List<GenPass> tasks, string passName, string option)
	{
		int passIndex = tasks.FindIndex(pass => pass.Name == passName);
		if (passIndex == -1)
			return;
		bool wasDrunk = false;
		tasks.Insert(passIndex, new PassLegacy(option + "1", (_, _) =>
		{
			wasDrunk = WorldGen.drunkWorldGen;
			WorldGen.drunkWorldGen = OptionHelper.OptionsContains(option);
		}));
		tasks.Insert(passIndex + 2, new PassLegacy(option + "2", (_, _) => WorldGen.drunkWorldGen = wasDrunk));
	}

	private static void Crimruption1(GenerationProgress progress, GameConfiguration configuration)
	{
		WasDrunk = WorldGen.drunkWorldGen;
		WorldGen.drunkWorldGen = OptionHelper.OptionsContains("Drunk.Crimruption");
	}

	private static void Crimruption2(GenerationProgress progress, GameConfiguration configuration)
	{
		WorldGen.drunkWorldGen = WasDrunk;
	}

	private static void Hell1(GenerationProgress progress, GameConfiguration configuration)
	{
		WasDrunk = WorldGen.drunkWorldGen;
		WorldGen.drunkWorldGen = OptionHelper.OptionsContains("Drunk.MiddleLavaOcean");
	}

	private static void Hell2(GenerationProgress progress, GameConfiguration configuration)
	{
		WorldGen.drunkWorldGen = WasDrunk;
	}

	private static void BothOres1(GenerationProgress progress, GameConfiguration configuration)
	{
		WasDrunk = WorldGen.drunkWorldGen;
		WorldGen.drunkWorldGen = OptionHelper.OptionsContains("Drunk.BothOres");
	}

	private static void BothOres2(GenerationProgress progress, GameConfiguration configuration)
	{
		WorldGen.drunkWorldGen = WasDrunk;
	}
}