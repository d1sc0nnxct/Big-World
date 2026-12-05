using Terraria.GameContent.UI.States;
using Terraria.UI;
using Terraria.WorldBuilding;
using static BigWorld.Editor.EditorTools;

namespace BigWorld.Editor;

/// <summary>The editor's tool bar, catalog, list of generation steps and chest panel</summary>
public class EditorUI : UIState
{
	/// <summary>Room made under Back and Create for "Create in Editor"</summary>
	public const float CreateRow = 56f;

	private static readonly Color Back = new Color(33, 43, 79) * 0.9f;

	/// <summary>A button, and the key that does the same</summary>
	private record Command(string Name, int Row, Action Do, Keys Key = Keys.None, bool Control = false, bool Shift = false, Func<bool>? On = null,
		Func<string>? Label = null);

	private readonly List<Command> Commands = new();
	private readonly List<UIElement> Panels = new();
	private readonly EditorTextBox Search = new(), StepSearch = new();
	private EditorGrid Catalog = null!;
	private readonly List<(Command command, UITextPanel<string> button)> Buttons = new();
	private UIPanel Bar = null!, StepsPanel = null!, CatalogPanel = null!;
	private UIList Steps = null!;
	private UITextPanel<string> Where = null!;

	/// <summary>The catalog's tabs: the last four are the layers</summary>
	public enum Tab { All, Favorites, Blocks, Walls, Liquids, NPCs }

	private Tab Showing = Tab.Blocks;
	private readonly List<(Tab tab, UITextPanel<string> button)> Tabs = new();
	private (bool, Tab, string, int) Shown;
	private bool Picked;
	private string ShownSteps = "";
	private EditorChest? OpenedChest;

	public static string Text(string key, params object[] args) => Language.GetTextValue("Mods.BigWorld.Editor." + key, args);

	private void ListCommands()
	{
		// Keys only: the layers are tabs of the catalog
		void Layer(Layer layer) => Commands.Add(new Command("Layer." + layer, -1, () => ShowLayer(layer), Keys.D1 + (int)layer));
		foreach (Layer layer in Enum.GetValues<Layer>())
			Layer(layer);
		Commands.Add(new Command("Erase", 0, () => Erase = !Erase, Keys.E, On: () => Erase));
		Commands.Add(new Command("Undo", 0, History.Undo, Keys.Z, true, Label: () => $"{Text("Undo")} ({History.UndoSteps})"));
		Commands.Add(new Command("Redo", 0, History.Redo, Keys.Z, true, true, Label: () => $"{Text("Redo")} ({History.RedoSteps})"));
		Commands.Add(new Command("Steps", 0, ToggleSteps, Keys.Tab, On: () => StepsPanel.Parent != null));

		Keys[] shapeKeys = { Keys.B, Keys.O, Keys.K, Keys.P, Keys.L, Keys.R, Keys.I, Keys.G, Keys.M };
		foreach (Shape shape in Enum.GetValues<Shape>())
			Commands.Add(new Command("Shape." + shape, 1, () => Form = shape, shapeKeys[(int)shape], On: () => Form == shape));
		Commands.Add(new Command("Filled", 1, () => Filled = !Filled, Keys.F, On: () => Filled));
		Commands.Add(new Command("Smaller", 1, () => EditorTools.Size = Math.Max(1, EditorTools.Size - Step()), Keys.OemOpenBrackets));
		Commands.Add(new Command("Larger", 1, () => EditorTools.Size = Math.Min(200, EditorTools.Size + Step()), Keys.OemCloseBrackets,
			Label: () => $"{Text("Larger")}  {EditorTools.Size}"));

		Commands.Add(new Command("SelectAll", 2, SelectAll, Keys.A, true));
		Commands.Add(new Command("Copy", 2, Copy, Keys.C, true));
		Commands.Add(new Command("Cut", 2, Cut, Keys.X, true));
		Commands.Add(new Command("Paste", 2, Paste, Keys.V, true));
		Commands.Add(new Command("Delete", 2, Delete, Keys.Delete));
		Commands.Add(new Command("FillSelection", 2, FillSelection, Keys.Enter));
		Commands.Add(new Command("FlipH", 2, () => Flip(false), Keys.H));
		Commands.Add(new Command("FlipV", 2, () => Flip(true), Keys.H, Shift: true));
		Commands.Add(new Command("Facing", 2, () => Facing = -Facing, Keys.T, Label: () => Text(Facing > 0 ? "FacingRight" : "FacingLeft")));
		Commands.Add(new Command("Deselect", 2, Deselect, Keys.Escape));

		Commands.Add(new Command("Simulate", 3, WorldEditor.Simulate, Keys.Space, On: () => WorldEditor.Simulating,
			Label: () => Text(WorldEditor.Simulating ? "Pause" : "Simulate")));
		Commands.Add(new Command("Speed", 3, () =>
			{
				WorldEditor.Speed = WorldEditor.Speed >= 16 ? 1 : WorldEditor.Speed * 2;
				if (Main.netMode == NetmodeID.MultiplayerClient && WorldEditor.Simulating)
					EditorNet.Simulate(true);
			}, Keys.OemPeriod,
			Label: () => $"{Text("Speed")} ×{WorldEditor.Speed}"));
		Commands.Add(new Command("Play", 3, WorldEditor.Play, Keys.F5));
		Commands.Add(new Command("Save", 3, () =>
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
			{
				EditorNet.Save(); // The server's world: it says when it is saved
				return;
			}

			WorldGen.saveAndPlay();
			Main.NewText(Text("Saved"));
		}, Keys.S, true));
		Commands.Add(new Command("SaveExit", 3, () =>
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
				EditorNet.Save();
			WorldGen.SaveAndQuit();
		}));
		// Online the server keeps the world: leaving saves nothing of it
		Commands.Add(new Command("Exit", 3, () =>
		{
			if (Main.netMode == NetmodeID.MultiplayerClient)
				WorldGen.SaveAndQuit();
			else
				WorldGen.JustQuit();
		}, Label: () => Text(Main.netMode == NetmodeID.MultiplayerClient ? "Leave" : "Exit")));
	}

	private static int Step() => EditorTools.Size >= 20 ? 5 : 1;

	public override void OnInitialize()
	{
		ListCommands();
		Bar = new UIPanel { Width = { Percent = 1f }, Height = { Pixels = 138 }, BackgroundColor = Back, PaddingTop = 6, PaddingLeft = 6 };
		Panels.Add(Bar);
		Append(Bar);
		foreach (Command command in Commands.Where(command => command.Row >= 0))
		{
			UITextPanel<string> button = new(command.Label?.Invoke() ?? Text(command.Name), 0.75f)
			{
				PaddingTop = 6, PaddingBottom = 6, PaddingLeft = 8, PaddingRight = 8
			};
			button.OnLeftClick += (_, _) =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				command.Do();
			};
			button.OnUpdate += _ =>
			{
				if (command.Label != null && button.Text != command.Label())
				{
					button.SetText(command.Label());
					Moved = true;
				}

				button.BackgroundColor = command.On?.Invoke() == true ? new Color(93, 114, 201)
					: button.IsMouseHovering ? new Color(63, 82, 151) : new Color(63, 82, 151) * 0.6f;
				if (button.IsMouseHovering && command.Key != Keys.None)
					UICommon.TooltipMouseText((command.Control ? "Ctrl+" : "") + (command.Shift ? "Shift+" : "") + KeyName(command.Key));
			};
			Bar.Append(button);
			Buttons.Add((command, button));
		}

		Where = new UITextPanel<string>("", 0.75f) { HAlign = 0.5f, VAlign = 1f, PaddingTop = 6, PaddingBottom = 6 };
		Panels.Add(Where);
		Append(Where);

		CatalogPanel = new UIPanel
		{
			HAlign = 1f, BackgroundColor = Back
		};
		Panels.Add(CatalogPanel);
		Append(CatalogPanel);
		Search.Hint = Text("Search");
		Search.Width.Percent = 1f;
		CatalogPanel.Append(Search);
		foreach (Tab tab in Enum.GetValues<Tab>())
		{
			UITextPanel<string> button = new(Text(tab >= Tab.Blocks ? "Layer." + (Layer)(tab - Tab.Blocks) : "Tab." + tab), 0.7f)
			{
				PaddingTop = 5, PaddingBottom = 5, PaddingLeft = 6, PaddingRight = 6
			};
			button.OnLeftClick += (_, _) =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				Showing = tab;
				if (tab >= Tab.Blocks)
					Current = (Layer)(tab - Tab.Blocks);
			};
			button.OnUpdate += _ => button.BackgroundColor = Showing == tab ? new Color(93, 114, 201)
				: button.IsMouseHovering ? new Color(63, 82, 151) : new Color(63, 82, 151) * 0.6f;
			CatalogPanel.Append(button);
			Tabs.Add((tab, button));
		}

		CatalogBar = new UIScrollbar { HAlign = 1f };
		Catalog = new EditorGrid(CatalogBar) { Width = { Pixels = -24, Percent = 1f }, Selected = IsSelected, Chosen = Choose };
		CatalogPanel.Append(Catalog);
		CatalogPanel.Append(CatalogBar);

		// Generation steps, shown on demand
		StepsPanel = new UIPanel { BackgroundColor = Back };
		StepsPanel.Append(new UIText(Text("StepsWarning"), 0.75f) { TextOriginX = 0 });
		StepSearch.Hint = Text("Search");
		StepSearch.Width.Percent = 1f;
		StepSearch.Top.Pixels = 64;
		StepsPanel.Append(StepSearch);
		Steps = new UIList { Top = { Pixels = 104 }, Width = { Pixels = -24, Percent = 1f }, Height = { Pixels = -104, Percent = 1f }, ListPadding = 2, ManualSortMethod = _ => { } };
		StepsPanel.Append(Steps);
		UIScrollbar stepsBar = new() { HAlign = 1f, Top = { Pixels = 108 }, Height = { Pixels = -112, Percent = 1f } };
		Steps.SetScrollbar(stepsBar);
		StepsPanel.Append(stepsBar);
		Arrange();
	}

	/// <summary>The text of a button changed, and its width</summary>
	private bool Moved;

	/// <summary>The buttons in as many rows as the window needs, the panels under them</summary>
	public void Arrange()
	{
		Moved = false;
		if (Buttons.Count == 0)
			return;
		const float row = 32, gap = 14;
		float room = Main.screenWidth - 16, x = 0, y = 0, widest = 0;
		foreach (IGrouping<int, (Command command, UITextPanel<string> button)> group in Buttons.GroupBy(entry => entry.command.Row))
		{
			List<float> widths = group.Select(entry => Math.Max(entry.button.MinWidth.Pixels, entry.button.GetOuterDimensions().Width) + 3).ToList();
			if (x > 0 && x + widths.Sum() > room)
				(x, y) = (0, y + row);
			foreach (((_, UITextPanel<string> button), float width) in group.Zip(widths))
			{
				if (x > 0 && x + width > room)
					(x, y) = (0, y + row);
				(button.Left.Pixels, button.Top.Pixels) = (x, y);
				x += width;
				widest = Math.Max(widest, x);
			}

			x += gap;
		}

		Bar.Width = new StyleDimension(widest + 12, 0);
		Bar.Height.Pixels = y + row + 10;
		foreach (UIPanel panel in new[] { CatalogPanel, StepsPanel })
		{
			panel.Top.Pixels = Bar.Height.Pixels + 4;
			panel.Height = new StyleDimension(-panel.Top.Pixels - 40, 1);
		}

		CatalogPanel.Width.Pixels = Math.Clamp(Main.screenWidth * 0.22f, 174, 342);
		StepsPanel.Width.Pixels = Math.Min(360, Main.screenWidth * 0.45f);

		// The tabs in as many rows as the catalog's width needs, the entries under them
		float tabX = 0, tabY = 40, inside = CatalogPanel.Width.Pixels - CatalogPanel.PaddingLeft - CatalogPanel.PaddingRight;
		foreach ((_, UITextPanel<string> button) in Tabs)
		{
			button.Recalculate();
			float width = Math.Max(button.MinWidth.Pixels, button.GetOuterDimensions().Width) + 3;
			if (tabX > 0 && tabX + width > inside)
				(tabX, tabY) = (0, tabY + 28);
			(button.Left.Pixels, button.Top.Pixels) = (tabX, tabY);
			tabX += width;
		}

		float top = tabY + 32;
		Catalog.Top.Pixels = top;
		Catalog.Height = new StyleDimension(-top, 1f);
		CatalogBar.Top.Pixels = top + 4;
		CatalogBar.Height = new StyleDimension(-top - 8, 1f);
		Recalculate();
	}

	private static string KeyName(Keys key) => key switch
	{
		Keys.OemOpenBrackets => "[",
		Keys.OemCloseBrackets => "]",
		Keys.OemPeriod => ".",
		>= Keys.D0 and <= Keys.D9 => ((int)key - (int)Keys.D0).ToString(),
		_ => key.ToString()
	};

	/// <summary>The keys of the buttons</summary>
	public void PressKeys(bool control, bool shift)
	{
		foreach (Command command in Commands)
			if (command.Key != Keys.None && command.Control == control && command.Shift == shift && WorldEditor.Pressed(command.Key))
			{
				if (command.Key == Keys.Escape && OpenedChest != null)
					CloseChest();
				else
					command.Do();
				return;
			}

		if (control && WorldEditor.Pressed(Keys.Y))
			History.Redo();
		int step = shift ? 10 : 1;
		if (WorldEditor.Pressed(Keys.Left)) Nudge(-step, 0);
		if (WorldEditor.Pressed(Keys.Right)) Nudge(step, 0);
		if (WorldEditor.Pressed(Keys.Up)) Nudge(0, -step);
		if (WorldEditor.Pressed(Keys.Down)) Nudge(0, step);
	}

	/// <summary>The mouse is on the editor's panels, not on the world</summary>
	public bool MouseOver() => Panels.Any(panel => panel.ContainsPoint(Main.MouseScreen));

	#region Catalog

	private UIScrollbar CatalogBar = null!;

	private void ShowLayer(Layer layer)
	{
		Current = layer;
		Showing = Tab.Blocks + (int)layer;
	}

	/// <summary>What the tab and the search show: items while a chest is open</summary>
	private List<EditorCatalog.Entry> Listed()
	{
		IEnumerable<EditorCatalog.Kind> kinds = OpenedChest != null ? new[] { EditorCatalog.Kind.Item }
			: Showing >= Tab.Blocks ? new[] { (EditorCatalog.Kind)(Showing - Tab.Blocks) }
			: new[] { EditorCatalog.Kind.Block, EditorCatalog.Kind.Wall, EditorCatalog.Kind.Liquid, EditorCatalog.Kind.NPC };
		IEnumerable<EditorCatalog.Entry> entries = kinds.SelectMany(kind => EditorCatalog.Search(kind, Search.Value));
		if (Showing == Tab.Favorites)
			entries = entries.Where(EditorCatalog.IsFavorite);
		return entries.ToList();
	}

	private (bool, Tab, string, int) ShownKey => (OpenedChest != null, Showing, Search.Value, Showing == Tab.Favorites ? EditorCatalog.FavoritesChanged : 0);

	/// <summary>After the middle click: the catalog shows what was picked</summary>
	public void ShowPicked() => Picked = true;

	private void ScrollToPicked()
	{
		// Another style of the same block when that one is not listed
		bool Same(EditorCatalog.Entry entry) => entry.Kind == (EditorCatalog.Kind)Current && entry.Type == Current switch
		{
			Layer.Blocks => TileType,
			Layer.Walls => WallType,
			Layer.Liquids => LiquidType,
			_ => NPCType
		};

		List<EditorCatalog.Entry> list = Listed();
		if (!list.Any(Same))
		{
			Showing = Tab.Blocks + (int)Current;
			list = Listed();
		}

		if (!list.Any(Same))
		{
			Search.Value = "";
			list = Listed();
		}

		Shown = ShownKey;
		Catalog.Show(list);
		int index = list.FindIndex(IsSelected);
		if (index < 0)
			index = list.FindIndex(Same);
		if (index >= 0)
			Catalog.ScrollTo(index);
	}

	private static bool IsSelected(EditorCatalog.Entry entry) => entry.Kind switch
	{
		EditorCatalog.Kind.Block => entry.Type == TileType && entry.Style == TileStyle,
		EditorCatalog.Kind.Wall => entry.Type == WallType,
		EditorCatalog.Kind.Liquid => entry.Type == LiquidType,
		EditorCatalog.Kind.NPC => entry.Type == NPCType,
		_ => false
	};

	private void Choose(EditorCatalog.Entry entry)
	{
		Erase = false;
		if (entry.Kind != EditorCatalog.Kind.Item)
			Current = (Layer)(int)entry.Kind;
		switch (entry.Kind)
		{
			case EditorCatalog.Kind.Block:
				(TileType, TileStyle) = (entry.Type, entry.Style);
				break;
			case EditorCatalog.Kind.Wall:
				WallType = entry.Type;
				break;
			case EditorCatalog.Kind.Liquid:
				LiquidType = entry.Type;
				break;
			case EditorCatalog.Kind.NPC:
				NPCType = entry.Type;
				break;
			case EditorCatalog.Kind.Item:
				OpenedChest?.Put(entry.Type);
				break;
		}
	}

	public void OpenChest(int index)
	{
		CloseChest();
		OpenedChest = new EditorChest(index, CloseChest);
		Panels.Add(OpenedChest);
		Append(OpenedChest);
	}

	private void CloseChest()
	{
		if (OpenedChest == null)
			return;
		OpenedChest.Remove();
		Panels.Remove(OpenedChest);
		OpenedChest = null;
	}

	#endregion

	#region Generation steps

	private void ToggleSteps()
	{
		if (StepsPanel.Parent != null)
		{
			StepsPanel.Remove();
			Panels.Remove(StepsPanel);
			return;
		}

		if (!WorldEditor.Alone())
			return;
		if (WorldEditor.Passes.Count == 0)
			WorldEditor.LoadPasses();
		ListSteps();
		Append(StepsPanel);
		Panels.Add(StepsPanel);
	}

	private void ListSteps()
	{
		ShownSteps = StepSearch.Value;
		Steps.Clear();
		foreach (GenPass pass in WorldEditor.Passes)
		{
			string name = $"{pass.Name} ({Replacer.PassOwner(pass)})";
			if (!name.Contains(ShownSteps, StringComparison.OrdinalIgnoreCase))
				continue;
			UITextPanel<string> line = new("", 0.75f) { Width = { Percent = 1f }, PaddingTop = 4, PaddingBottom = 4 };
			line.OnUpdate += _ =>
			{
				int times = WorldEditor.TimesApplied(pass);
				line.SetText(name + (times > 0 ? $" ×{times}" : ""));
				line.BackgroundColor = line.IsMouseHovering ? new Color(73, 94, 171) : new Color(63, 82, 151) * (times > 0 ? 0.4f : 0.7f);
			};
			line.OnLeftDoubleClick += (_, _) => WorldEditor.Apply(pass);
			Steps.Add(line);
		}
	}

	#endregion

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (Moved)
			Arrange();
		string help = WorldEditor.MouseText + "   " + Text("Help");
		Where.SetText(FontAssets.MouseText.Value.MeasureString(help).X * 0.75f < Main.screenWidth - 40 ? help : WorldEditor.MouseText);
		Where.Recalculate();
		if (StepsPanel.Parent != null && StepSearch.Value != ShownSteps)
			ListSteps();
		if (OpenedChest is { Gone: true })
			CloseChest();
		if (Picked && OpenedChest == null)
		{
			Picked = false;
			ScrollToPicked();
		}

		if (Shown == ShownKey)
			return;
		Shown = ShownKey;
		Catalog.Show(Listed());
	}
}

public class EditorTextBox : UIPanel
{
	/// <summary>Keys go to it</summary>
	public static EditorTextBox? Focused;

	public string Value = "", Hint = "";
	public int MaxLength = 60;
	private readonly UIText Label = new("", 0.9f) { TextOriginX = 0 };

	public EditorTextBox()
	{
		Height.Pixels = 34;
		PaddingTop = 8;
		Append(Label);
	}

	public override void LeftMouseDown(UIMouseEvent evt)
	{
		base.LeftMouseDown(evt);
		Focused = this;
		Main.clrInput();
	}

	public override void OnDeactivate()
	{
		base.OnDeactivate();
		if (Focused == this)
			Focused = null;
	}

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (Focused == this && (Main.keyState.IsKeyDown(Keys.Escape) || Main.keyState.IsKeyDown(Keys.Enter) || Main.mouseLeft && !ContainsPoint(Main.MouseScreen)))
			Focused = null;
	}

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		base.DrawSelf(spriteBatch);
		if (Focused == this)
		{
			PlayerInput.WritingText = true;
			Main.instance.HandleIME();
			string typed = Main.GetInputText(Value);
			Value = typed.Length > MaxLength ? typed[..MaxLength] : typed;
		}

		Label.SetText(Value.Length > 0 || Focused == this ? Value + (Focused == this && Main.GlobalTimeWrappedHourly % 1 < 0.5f ? "|" : "") : Hint);
	}
}

/// <summary>What is in a chest: items from the catalog, their amounts and prefixes, its name, or random loot</summary>
public class EditorChest : UIPanel
{
	private const int Cell = 44, Columns = 10;

	private readonly int Index;
	private readonly EditorTextBox Name = new() { MaxLength = Chest.MaxNameLength };
	private int Slot;

	private Chest? Chest => Main.chest[Index];
	public bool Gone => Chest == null;

	public EditorChest(int index, Action close)
	{
		Index = index;
		int rows = (Chest!.item.Length + Columns - 1) / Columns;
		HAlign = 0.4f;
		Top.Pixels = 160;
		Width.Pixels = Columns * Cell + 24;
		BackgroundColor = new Color(33, 43, 79) * 0.95f;
		Name.Hint = EditorUI.Text("ChestName");
		Name.Value = Chest.name ?? "";
		Name.Width = new StyleDimension(-90, 1f);
		Append(Name);
		Button(EditorUI.Text("Close"), 360, 0, close);
		Append(new Slots(this) { Top = { Pixels = 42 }, Width = { Pixels = Columns * Cell }, Height = { Pixels = rows * Cell } });

		float y = 48 + rows * Cell, x = 0;
		Append(new UIText(EditorUI.Text("ChestHelp"), 0.75f) { Top = { Pixels = y } });
		y += 44;
		foreach ((string label, Action action) in new (string, Action)[]
		         {
			         ("PrefixNext", NextPrefix), ("ChestClear", () => Change(chest => chest.item = chest.item.Select(_ => new Item()).ToArray()))
		         })
			x += Button(EditorUI.Text(label), x, y, action);
		y += 34;
		x = 0;
		foreach (GenerationChests.Loot loot in Enum.GetValues<GenerationChests.Loot>())
		{
			string label = EditorUI.Text("Loot." + loot);
			if (x > 0 && x + FontAssets.MouseText.Value.MeasureString(label).X * 0.75f + 20 > Columns * Cell)
				(x, y) = (0, y + 32);
			x += Button(label, x, y, () => Change(_ => GenerationChests.Fill(Index, loot)));
		}

		Height.Pixels = y + 58;
	}

	private float Button(string label, float left, float top, Action action)
	{
		UITextPanel<string> button = new(label, 0.75f) { Left = { Pixels = left }, Top = { Pixels = top }, PaddingTop = 6, PaddingBottom = 6, PaddingLeft = 8, PaddingRight = 8 };
		button.OnLeftClick += (_, _) =>
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			action();
		};
		button.OnUpdate += _ => button.BackgroundColor = button.IsMouseHovering ? new Color(73, 94, 171) : new Color(63, 82, 151) * 0.7f;
		Append(button);
		button.Recalculate();
		return button.GetOuterDimensions().Width + 3;
	}

	/// <summary>Each change is a step to undo</summary>
	private void Change(Action<Chest> change)
	{
		if (Chest == null)
			return;
		History.RecordObjects();
		Main.chest[Index] = WorldObjects.CopyChest(Chest);
		change(Chest);
		History.EndStroke();
	}

	/// <summary>In the chosen slot, then goes to the next empty one</summary>
	public void Put(int type)
	{
		Change(chest =>
		{
			Item item = new(type);
			if (Main.keyState.IsKeyDown(Keys.LeftShift))
				item.stack = item.maxStack;
			chest.item[Slot] = item;
			int next = Array.FindIndex(chest.item, other => other == null || other.IsAir);
			if (next >= 0)
				Slot = next;
		});
	}

	private void NextPrefix()
	{
		Item item = Chest!.item[Slot];
		if (item.IsAir)
			return;
		Change(chest =>
		{
			int type = item.type, stack = item.stack;
			for (int prefix = item.prefix + 1; prefix < PrefixLoader.PrefixCount; prefix++)
			{
				Item tried = new(type, stack);
				if (!tried.CanApplyPrefix(prefix) || !tried.Prefix(prefix) || tried.prefix != prefix)
					continue;
				chest.item[Slot] = tried;
				return;
			}

			chest.item[Slot] = new Item(type, stack); // None, after the last
		});
	}

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (Chest != null && (Chest.name ?? "") != Name.Value)
			Change(chest => chest.name = Name.Value);
	}

	private class Slots : UIElement
	{
		private readonly EditorChest Panel;

		public Slots(EditorChest panel) => Panel = panel;

		private int Under(Vector2 mouse)
		{
			CalculatedStyle area = GetDimensions();
			int slot = (int)((mouse.Y - area.Y) / Cell) * Columns + (int)((mouse.X - area.X) / Cell);
			return Panel.Chest != null && slot >= 0 && slot < Panel.Chest.item.Length ? slot : -1;
		}

		public override void LeftClick(UIMouseEvent evt)
		{
			base.LeftClick(evt);
			if (Under(evt.MousePosition) is >= 0 and var slot)
				Panel.Slot = slot;
		}

		public override void RightClick(UIMouseEvent evt)
		{
			base.RightClick(evt);
			if (Under(evt.MousePosition) is >= 0 and var slot)
				Panel.Change(chest => chest.item[slot] = new Item());
		}

		public override void ScrollWheel(UIScrollWheelEvent evt)
		{
			base.ScrollWheel(evt);
			if (Under(evt.MousePosition) is not (>= 0 and var slot) || Panel.Chest!.item[slot].IsAir)
				return;
			int step = Math.Sign(evt.ScrollWheelValue) * (Main.keyState.IsKeyDown(Keys.LeftShift) ? 10 : 1);
			Panel.Change(chest => chest.item[slot].stack = Math.Clamp(chest.item[slot].stack + step, 1, chest.item[slot].maxStack));
		}

		protected override void DrawSelf(SpriteBatch spriteBatch)
		{
			if (Panel.Chest is not { } chest)
				return;
			CalculatedStyle area = GetDimensions();
			for (int i = 0; i < chest.item.Length; i++)
			{
				Rectangle square = new((int)area.X + i % Columns * Cell, (int)area.Y + i / Columns * Cell, Cell - 2, Cell - 2);
				spriteBatch.Draw(TextureAssets.InventoryBack.Value, square, i == Panel.Slot ? Color.Gold : Color.White * 0.8f);
				Item item = chest.item[i] ??= new Item();
				if (item.IsAir)
					continue;
				ItemSlot.DrawItemIcon(item, ItemSlot.Context.ChestItem, spriteBatch, square.Center(), 0.8f, 32f, Color.White);
				if (item.stack > 1)
					Utils.DrawBorderString(spriteBatch, item.stack.ToString(), square.Location.ToVector2() + new Vector2(4, 24), Color.White, 0.7f);
			}

			if (IsMouseHovering && Under(Main.MouseScreen) is >= 0 and var slot && !chest.item[slot].IsAir)
				UICommon.TooltipMouseText(chest.item[slot].AffixName());
		}
	}
}

/// <summary>While an edited world is played: back to the editor</summary>
public class PlayUI : UIState
{
	private readonly List<UITextPanel<string>> Buttons = new();
	private bool Asking;

	public bool MouseOver => Buttons.Any(button => button.Parent != null && button.ContainsPoint(Main.MouseScreen));

	public override void OnInitialize() => Show(false);

	private void Show(bool asking)
	{
		Asking = asking;
		RemoveAllChildren();
		Buttons.Clear();
		(string, Action)[] choices = !asking
			? new (string, Action)[] { ("Return", () => Show(true)) }
			: new (string, Action)[] { ("Keep", () => Back(true)), ("Revert", () => Back(false)), ("Cancel", () => Show(false)) }
				.Where(choice => choice.Item1 != "Revert" || WorldEditor.CanRevert).ToArray();
		for (int i = 0; i < choices.Length; i++)
		{
			(string name, Action action) = choices[i];
			UITextPanel<string> button = new(EditorUI.Text(name), 0.9f) { HAlign = 0.5f, Top = { Pixels = 80 + i * 42 } };
			button.OnLeftClick += (_, _) =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				action();
			};
			button.OnUpdate += _ => button.BackgroundColor = button.IsMouseHovering ? new Color(73, 94, 171) : new Color(63, 82, 151) * 0.8f;
			Append(button);
			Buttons.Add(button);
		}

		Recalculate();
	}

	private void Back(bool keep)
	{
		Show(false);
		WorldEditor.Return(keep);
	}
}

/// <summary>While a generation step runs on the edited world: the world on the map, changing</summary>
public class EditorProgress : UIState
{
	private UITextPanel<string> Label = null!;

	public override void OnInitialize()
	{
		Label = new UITextPanel<string>("", 0.9f) { HAlign = 0.5f, Top = { Pixels = 20 } };
		Append(Label);
	}

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		WorldEditor.Input(false);
		GenerationProgress? progress = WorldEditor.Progress;
		string message = progress?.Message is { Length: > 0 } text ? "  " + text : "";
		Label.SetText($"{WorldEditor.Status}{message}  {(progress?.Value ?? 0):P0}");
	}

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
		WorldEditor.DrawWorld(spriteBatch);
		spriteBatch.End();
		spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullCounterClockwise,
			null, Main.UIScaleMatrix);
	}
}
