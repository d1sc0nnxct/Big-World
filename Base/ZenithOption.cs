namespace BigWorld.Base;

public class ZenithOption : Option
{
	public override void OnEnable()
	{
		base.OnEnable();
		if (!WorldgenSettings.Instance.ZenithEnabler)
			return;
		foreach (Option option in OptionHelper.GetOptions("Celebrationmk10", "Drunk", "ForTheWorthy", "NoTraps",
			         "NotTheBees", "TheConstant", "Remix")) option.Enable();
	}
}