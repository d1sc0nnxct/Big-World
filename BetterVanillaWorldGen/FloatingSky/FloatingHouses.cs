namespace AdvancedWorldGen.BetterVanillaWorldGen.FloatingSky;

public class FloatingHouses : ControlledWorldGenPass
{
	public FloatingHouses() : base("Floating Island Houses", 1.5022f)
	{
	}

	protected override void ApplyPass()
	{
		// Reads vanilla's island arrays, so it also works when the vanilla "Floating Islands" pass was kept
		foreach (FloatingIslandInfo floatingIslandInfo in VanillaInterface.FloatingIslandInfos.Where(
			         floatingIslandInfo => !floatingIslandInfo.IsLake).ToList())
			WorldGen.IslandHouse(floatingIslandInfo.X, floatingIslandInfo.Y, floatingIslandInfo.Style);
	}
}