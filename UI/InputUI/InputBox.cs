namespace BigWorld.UI.InputUI;

public abstract class InputBox<T> : OrderedUIItem
{
	private readonly string? LocalizationPath;
	public UIPanel Background = null!;
	public string Name;

	protected InputBox(string name, string? localizationPath)
	{
		Name = name;
		LocalizationPath = localizationPath;
	}

	public abstract T? Value { get; set; }

	public virtual void CreateUIElement()
	{
		Height = new StyleDimension
		{
			Pixels = 40
		};
		Width = new StyleDimension
		{
			Percent = 1f
		};

		Background = new UIPanel
		{
			Height =
			{
				Percent = 1f
			},
			Width =
			{
				Percent = 1f
			}
		};
		Append(Background);

		string localization = $"{LocalizationPath}.{Name}".Replace(' ', '_');
		if (Language.Exists(localization + ".Label")) // A mod config setting
		{
			Tooltip = Language.GetTextValue(localization + ".Tooltip");
			localization += ".Label";
		}
		else if (Language.Exists(localization + "Tooltip"))
		{
			Tooltip = Language.GetTextValue(localization + "Tooltip");
		}

		UIText title = new(Language.Exists(localization)
			? Language.GetTextValue(localization)
			: InputLabels.Humanize(Name))
		{
			VAlign = 0.5f
		};
		Background.Append(title);
	}

	private string? Tooltip;

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		base.DrawSelf(spriteBatch);
		if (Tooltip != null && IsMouseHovering)
			UICommon.TooltipMouseText(FontAssets.MouseText.Value.CreateWrappedText(Tooltip, 720f));
	}
}