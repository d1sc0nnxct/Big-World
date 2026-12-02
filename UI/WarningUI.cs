namespace BigWorld.UI;

public class WarningUI : UIState
{
	/// <summary>Shows the warnings that were not hidden with "Don't show again", or goes straight to next</summary>
	/// <param name="keys">Keys in Mods.BigWorld.InvalidSizes</param>
	public static void Show(string[] keys, Func<string, string> message, Func<UIState?> back, Func<UIState?> next)
	{
		keys = keys.Except(WorldgenSettings.Instance.HiddenWarnings).ToArray();
		UIState? state = keys.Length == 0
			? next.Invoke()
			: new WarningUI(keys, string.Join("\n\n", keys.Select(message)), back, next);
		if (state != null)
			Main.MenuUI.SetState(state);
	}

	public static void Show(string key, Func<UIState?> back, Func<UIState?> next, params object[] args)
	{
		Show(new[] { key }, shown => Language.GetTextValue("Mods.BigWorld.InvalidSizes." + shown, args), back, next);
	}

	private WarningUI(string[] keys, string message, Func<UIState?> back, Func<UIState?> next)
	{
		BigWorldMod.Instance.Logger.Warn(message);

		UIPanel uiPanel = new()
		{
			HAlign = 0.5f,
			VAlign = 0.5f,
			Width = new StyleDimension(0, 0.5f),
			Height = new StyleDimension(0, 0.5f),
			BackgroundColor = UICommon.MainPanelBackground
		};
		Append(uiPanel);

		UIText uiTitle = new(Language.GetTextValue("Mods.BigWorld.Warning"), 0.75f, true) { HAlign = 0.5f };
		uiTitle.Height = uiTitle.MinHeight;
		uiPanel.Append(uiTitle);
		uiPanel.Append(new UIHorizontalSeparator
		{
			Width = new StyleDimension(0f, 1f),
			Top = new StyleDimension(43f, 0f),
			Color = Color.Lerp(Color.White, new Color(63, 65, 151, 255), 0.85f) * 0.9f
		});

		UIText uiText = new(message)
		{
			Top = new StyleDimension(50f, 0f),
			Width = new StyleDimension(0f, 1f),
			IsWrapped = true,
			TextOriginX = 0f
		};
		uiPanel.Append(uiText);

		UITextPanel<string> goBack = new(Language.GetTextValue("UI.Back"))
		{
			Width = new StyleDimension(0f, 0.1f),
			Top = new StyleDimension(0f, 0.75f),
			HAlign = 0.35f
		};
		goBack.OnLeftClick += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuClose);
			UIState? state = back.Invoke();
			if (state != null)
				Main.MenuUI.SetState(state);
		};
		goBack.OnMouseOver += UIChanger.FadedMouseOver;
		goBack.OnMouseOut += UIChanger.FadedMouseOut;
		Append(goBack);

		UITextPanel<string> goForward = new(Language.GetTextValue("tModLoader.Continue"))
		{
			Width = new StyleDimension(0f, 0.1f),
			Top = new StyleDimension(0f, 0.75f),
			HAlign = 0.65f
		};
		goForward.OnLeftClick += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuClose);
			UIState? state = next.Invoke();
			if (state != null)
				Main.MenuUI.SetState(state);
		};
		goForward.OnMouseOver += UIChanger.FadedMouseOver;
		goForward.OnMouseOut += UIChanger.FadedMouseOut;
		Append(goForward);

		UITextPanel<string> hide = new(Language.GetTextValue("Mods.BigWorld.HideWarning"))
		{
			Width = new StyleDimension(220f, 0f),
			Top = new StyleDimension(0f, 0.75f),
			HAlign = 0.5f
		};
		hide.OnLeftClick += delegate
		{
			WorldgenSettings.Instance.HiddenWarnings.AddRange(keys);
			WorldgenSettings.Instance.SaveChanges();
			SoundEngine.PlaySound(SoundID.MenuClose);
			UIState? state = next.Invoke();
			if (state != null)
				Main.MenuUI.SetState(state);
		};
		hide.OnMouseOver += UIChanger.FadedMouseOver;
		hide.OnMouseOut += UIChanger.FadedMouseOut;
		Append(hide);
	}
}