namespace BigWorld.UI.InputUI.List;

public class ValuesList : FocusElement
{
	public Array EnumValues;
	private bool ExpandQueued;
	private bool CollapseQueued;

	public InputBox<string> ParentBox;
	public List<UIElement> ShownOptions;

	public ValuesList(InputBox<string> parent, Array enumValues)
	{
		ParentBox = parent;
		EnumValues = enumValues;
		ShownOptions = new List<UIElement>();
	}

	public override string DisplayText => InputLabels.Choice(ParentBox.Value!);

	// The UI tree can't be changed while it is being updated, so expanding/collapsing is deferred to after the draw
	public override void Focus()
	{
		base.Focus();

		if (CollapseQueued)
		{
			Main.OnPostDraw -= CollapseList;
			CollapseQueued = false;
		}

		if (!ExpandQueued && ShownOptions.Count == 0)
		{
			Main.OnPostDraw += ExpandList;
			ExpandQueued = true;
		}
	}

	public override void Unfocus()
	{
		base.Unfocus();

		if (ExpandQueued)
		{
			Main.OnPostDraw -= ExpandList;
			ExpandQueued = false;
		}

		if (!CollapseQueued)
		{
			Main.OnPostDraw += CollapseList;
			CollapseQueued = true;
		}
	}

	protected override bool Owns(UIElement element)
	{
		return ShownOptions.Any(option => IsInside(element, option));
	}

	public void ExpandList(GameTime gameTime)
	{
		UIList? parentList = null;
		UIPanel? parentPanel = null;
		UIElement? currentElement = this;
		while (currentElement != null)
		{
			currentElement = currentElement.Parent;
			switch (currentElement)
			{
				case UIList list:
					parentList = list;
					break;
				case UIPanel panel:
					parentPanel = panel;
					break;
			}
		}

		Main.OnPostDraw -= ExpandList;
		ExpandQueued = false;
		if (parentPanel?.Parent == null || !IsTheCurrentFocus)
			return; // The menu was closed before the list could open

		CalculatedStyle windowDimension = parentPanel.GetDimensions();
		float top = ParentBox.Top.Pixels + ParentBox.Height.Pixels - (parentList?.ViewPosition ?? 0f) +
		            (parentList?.Top.Pixels ?? 0f) + windowDimension.Y + 15;

		// Moved up when it would go off the bottom of the screen
		top = Math.Max(0, Math.Min(top, parentPanel.Parent.GetDimensions().Height - 44 * EnumValues.Length));

		foreach (object enumValue in EnumValues)
		{
			string enumString = enumValue.ToString()!;
			UITextPanel<string> option = new(InputLabels.Choice(enumString), 0.75f)
			{
				Left = new StyleDimension(windowDimension.X + windowDimension.Width * 0.3f, 0f),
				Top = new StyleDimension(top, 0f),
				Width = new StyleDimension(windowDimension.Width * 0.7f, 0f)
			};
			top += 44;
			option.OnLeftClick += (_, _) =>
			{
				ParentBox.Value = enumString;
				Unfocus();
			};
			option.OnMouseOver += UIChanger.FadedMouseOver;
			option.OnMouseOut += UIChanger.FadedMouseOut;
			ShownOptions.Add(option);
			parentPanel.Parent.Append(option);
			option.Recalculate();
		}
	}

	public void CollapseList(GameTime gameTime)
	{
		foreach (UIElement option in ShownOptions) option.Remove();
		ShownOptions.Clear();

		Main.OnPostDraw -= CollapseList;
		CollapseQueued = false;
	}

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		base.DrawSelf(spriteBatch);

		if (IsTheCurrentFocus)
			DrawText(spriteBatch, DisplayText);
	}
}