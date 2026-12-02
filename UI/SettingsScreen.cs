using Terraria.UI.Gamepad;

namespace BigWorld.UI;

/// <summary>Layout shared by the world settings menus: titled panel, scrolling list, Back and Reset buttons</summary>
public abstract class SettingsScreen : UIState, IHaveBackButtonCommand
{
	protected readonly UIList List = new()
	{
		Height = new StyleDimension(-60f, 1f),
		Width = new StyleDimension(-25f, 1f),
		Top = new StyleDimension(55f, 0f),
		ManualSortMethod = _ => { } // Elements stay in the order they are added
	};

	protected readonly UIPanel Panel;

	/// <summary>Kept for the session: the screens are rebuilt all the time</summary>
	private static readonly HashSet<string> CollapsedSections = new();

	private readonly List<(UIElement element, string? section)> Items = new();
	private string? CurrentSection;

	protected SettingsScreen(string title)
	{
		Panel = new UIPanel
		{
			HAlign = 0.5f,
			Top = new StyleDimension(0f, 0.12f),
			Width = new StyleDimension(0f, 0.6f),
			MaxWidth = new StyleDimension(900f, 0f),
			Height = new StyleDimension(0f, 0.7f),
			BackgroundColor = UICommon.MainPanelBackground
		};
		Append(Panel);

		UIText titleText = new(Text(title), 0.75f, true) { HAlign = 0.5f };
		titleText.Height = titleText.MinHeight;
		Panel.Append(titleText);
		Panel.Append(Separator(43f));

		UIScrollbar scrollbar = new()
		{
			Height = new StyleDimension(-60f, 1f),
			Top = new StyleDimension(55f, 0f),
			HAlign = 1f
		};
		List.SetScrollbar(scrollbar);
		Panel.Append(scrollbar);
		Panel.Append(List);

		AddBottomButton(Language.GetTextValue("UI.Back"), 0.4f, SoundID.MenuClose, Back);
		AddBottomButton(Text("Reset"), 0.6f, SoundID.MenuTick, Reset);
	}

	protected abstract void Back();

	public UIState PreviousUIState { get; set; } = null!;

	public void HandleBackButtonUsage()
	{
		SoundEngine.PlaySound(SoundID.MenuClose);
		Back();
	}

	public override void Draw(SpriteBatch spriteBatch)
	{
		base.Draw(spriteBatch);
		UILinkPointNavigator.Shortcuts.BackButtonCommand = 7; // Escape calls HandleBackButtonUsage
	}

	protected abstract void Reset();

	protected static string Text(string key, params object[] args)
	{
		return Language.GetTextValue("Mods.BigWorld.Settings." + key, args);
	}

	protected void AddSection(string text)
	{
		string key = GetType().Name + "." + text;
		UIElement header = new() { Width = new StyleDimension(0f, 1f), Height = new StyleDimension(34f, 0f) };
		UIImage arrow = new(Arrow(key));
		UIText title = new(text, 1.1f)
			{ Left = new StyleDimension(34f, 0f), Top = new StyleDimension(6f, 0f), TextColor = Color.Gold };
		header.Append(arrow);
		header.Append(title);
		header.Append(Separator(30f));
		header.OnMouseOver += (_, _) => title.TextColor = Color.White;
		header.OnMouseOut += (_, _) => title.TextColor = Color.Gold;
		header.OnLeftClick += (_, _) =>
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			if (!CollapsedSections.Remove(key))
				CollapsedSections.Add(key);
			arrow.SetImage(Arrow(key));
			ShowItems();
		};

		CurrentSection = null;
		Add(header);
		CurrentSection = key;
	}

	private static Asset<Texture2D> Arrow(string section)
	{
		return CollapsedSections.Contains(section) ? UICommon.ButtonCollapsedTexture : UICommon.ButtonExpandedTexture;
	}

	protected void Add(UIElement element)
	{
		Items.Add((element, CurrentSection));
		if (CurrentSection == null || !CollapsedSections.Contains(CurrentSection))
			List.Add(element);
	}

	private void ShowItems()
	{
		List.Clear();
		foreach ((UIElement element, string? section) in Items)
			if (section == null || !CollapsedSections.Contains(section))
				List.Add(element);
	}

	protected void AddButton(string text, Action action)
	{
		UITextPanel<string> button = new(text) { Width = new StyleDimension(0f, 1f) };
		Wire(button, action);
		Add(button);
	}

	/// <summary>One section per group of settings, one editor per value</summary>
	protected void AddJson(JObject root, string localizationPath, Func<string, bool>? skip = null)
	{
		foreach ((string name, JToken? group) in root)
		{
			if (group is null or JObject { Count: 0 }) // Most vanilla passes have no settings
				continue;
			string key = $"{localizationPath}.{name}.Title";
			AddSection(Language.Exists(key) ? Language.GetTextValue(key) : InputLabels.Humanize(name));
			AddJsonValues(group, localizationPath, skip);
		}
	}

	private void AddJsonValues(JToken token, string localizationPath, Func<string, bool>? skip)
	{
		switch (token.Type)
		{
			case JTokenType.Object:
				foreach ((string name, JToken? child) in (JObject)token)
					if (child != null && skip?.Invoke(name) != true)
						AddJsonValues(child, localizationPath, skip);
				break;
			case JTokenType.Integer:
				Add(new JsonNumberTextBox<long>((JValue)token, 0, ushort.MaxValue, localizationPath));
				break;
			case JTokenType.Float:
				Add(new JsonNumberTextBox<double>((JValue)token, 0, double.PositiveInfinity, localizationPath));
				break;
			case JTokenType.String:
				Add(new EnumInputListBox<JsonRange.ScalingMode>((JValue)token, localizationPath));
				break;
			default:
				// Skipped, not thrown: this runs whenever the world creation menu opens, and other mods can add any value
				// type to the vanilla worldgen configuration
				BigWorldMod.Instance.Logger.Debug(
					$"Worldgen setting {token.Path} ({token.Type}) has no editor, skipped");
				break;
		}
	}

	private static UIHorizontalSeparator Separator(float top)
	{
		return new UIHorizontalSeparator
		{
			Width = new StyleDimension(0f, 1f),
			Top = new StyleDimension(top, 0f),
			Color = Color.Lerp(Color.White, new Color(63, 65, 151, 255), 0.85f) * 0.9f
		};
	}

	protected void AddBottomButton(string text, float hAlign, SoundStyle sound, Action action, float top = 0f)
	{
		UITextPanel<string> button = new(text)
		{
			Width = new StyleDimension(0f, 0.15f),
			Top = new StyleDimension(top, 0.84f),
			HAlign = hAlign
		};
		Wire(button, () =>
		{
			SoundEngine.PlaySound(sound);
			action();
		});
		Append(button);
	}

	protected static void Wire(UIElement button, Action action)
	{
		button.OnLeftClick += (_, _) => action();
		button.OnMouseOver += UIChanger.FadedMouseOver;
		button.OnMouseOut += UIChanger.FadedMouseOut;
	}
}
