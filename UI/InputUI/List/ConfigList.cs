namespace BigWorld.UI.InputUI.List;

/// <summary>A setting of the mod config, saved as soon as it changes. A bool without values</summary>
public class ConfigList : ExpandableList
{
	private readonly FieldInfo Field;
	private readonly Action? Changed;

	public ConfigList(string name, Action? changed = null, params string[] values) : base(name, "Mods.BigWorld.Config", false)
	{
		Field = typeof(WorldgenSettings).GetField(name)!;
		Changed = changed;
		PossibleValues = values.Length > 0 ? values : new[] { bool.TrueString, bool.FalseString };

		CreateUIElement();
	}

	public override string Value
	{
		get => Field.GetValue(WorldgenSettings.Instance)!.ToString()!;
		set
		{
			Field.SetValue(WorldgenSettings.Instance, Convert.ChangeType(value, Field.FieldType));
			WorldgenSettings.Instance.SaveChanges();
			Changed?.Invoke();
		}
	}
}
