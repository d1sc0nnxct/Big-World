namespace AdvancedWorldGen.UI.InputUI;

/// <summary>
/// An element that gets focus when its parent is clicked and loses it when anything else is clicked.
/// <para/>
/// Clicks used to be polled in DrawSelf with <c>Main.mouseLeft &amp;&amp; Main.mouseLeftRelease</c>. The menu is
/// drawn more often than input is updated when Frame Skip is off, so one click was seen on several frames: lists
/// opened and closed again immediately, and choices like the ore types "did nothing". Focus now goes through the UI
/// mouse events, which fire exactly once per click.
/// </summary>
public abstract class FocusElement : UIElement
{
	public static FocusElement? CurrentFocus;
	private UIElement? HookedParent;
	private UIElement? HookedRoot;
	public bool IsTheCurrentFocus => CurrentFocus == this;

	public abstract string DisplayText { get; }

	public virtual void Focus()
	{
		if (CurrentFocus != null && CurrentFocus != this)
			CurrentFocus.Unfocus();
		CurrentFocus = this;
		ListenToClicksElsewhere();
	}

	public virtual void Unfocus()
	{
		if (CurrentFocus == this)
			CurrentFocus = null;
		StopListeningToClicksElsewhere();
	}

	/// <summary>Elements that belong to this one even though they are not its children (e.g. a dropdown's choices).</summary>
	protected virtual bool Owns(UIElement element)
	{
		return false;
	}

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (HookedParent != Parent)
		{
			if (HookedParent != null)
				HookedParent.OnLeftMouseDown -= ParentMouseDown;
			HookedParent = Parent;
			if (HookedParent != null)
				HookedParent.OnLeftMouseDown += ParentMouseDown;
		}
	}

	private void ParentMouseDown(UIMouseEvent evt, UIElement listeningElement)
	{
		if (Owns(evt.Target))
			return;
		if (IsTheCurrentFocus)
			Unfocus();
		else
			Focus();
	}

	private void ListenToClicksElsewhere()
	{
		UIElement root = this;
		while (root.Parent != null)
			root = root.Parent;
		if (root == HookedRoot)
			return;
		StopListeningToClicksElsewhere();
		HookedRoot = root;
		HookedRoot.OnLeftMouseDown += RootMouseDown;
	}

	private void StopListeningToClicksElsewhere()
	{
		if (HookedRoot != null)
			HookedRoot.OnLeftMouseDown -= RootMouseDown;
		HookedRoot = null;
	}

	// Mouse events bubble up to the root, so this sees every click in the menu
	private void RootMouseDown(UIMouseEvent evt, UIElement listeningElement)
	{
		if (!IsTheCurrentFocus || IsInside(evt.Target, Parent) || Owns(evt.Target))
			return;
		Unfocus();
	}

	protected static bool IsInside(UIElement? element, UIElement? container)
	{
		if (container == null)
			return false;
		for (; element != null; element = element.Parent)
			if (element == container)
				return true;
		return false;
	}

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		if (!IsTheCurrentFocus) DrawText(spriteBatch, DisplayText);
	}

	public void DrawText(SpriteBatch spriteBatch, string text)
	{
		CalculatedStyle space = GetDimensions();
		Vector2 size =
			Utils.DrawBorderString(spriteBatch, text, new Vector2(space.X, space.Y), Color.White);
		Width.Pixels = size.X;
		Height.Pixels = size.Y;
	}
}
