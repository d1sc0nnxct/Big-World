using Mono.Cecil;

namespace BigWorld.UI;

/// <summary>
/// The generation screen when the live viewer is on (else it is vanilla's): progress bar at the top, current step under it
/// (not scrambled by seeds), no tips. Below: the viewer, the list of passes with the remaining time at its right, and the
/// generation controls.
/// </summary>
public class GenerationScreen : ModSystem
{
	private const float ContentTop = 180f;

	/// <summary>
	/// The world's tiles are allocated and being filled. Reading them earlier is not safe: clearWorld replaces the tile
	/// memory on the generation thread
	/// </summary>
	public static volatile bool Generating;

	private static LiveWorldViewer? Viewer;
	private static PassList? Passes;
	private static UIElement? Controls;

	// World Gen Previewer has its own screen
	public static bool ViewerEnabled => WorldgenSettings.Instance.LiveViewer && !ModLoader.HasMod("WorldGenPreviewer");

	/// <summary>Decided when the screen opens</summary>
	private static bool Active;

	private static Hook? LogoHook;

	public override void Load()
	{
		if (Main.dedServ)
			return;
		On_UIWorldLoad.ctor += Reset;
		On_UIWorldLoad.Update += Layout;
		IL_UIWorldLoad.DrawSelf += PlainText;
		MethodInfo? drawMenu = typeof(MenuLoader).GetMethod("UpdateAndDrawModMenu", BindingFlags.Static | BindingFlags.NonPublic);
		if (drawMenu != null)
			LogoHook = new Hook(drawMenu, HideLogo);
	}

	private static void HideLogo(Action<SpriteBatch, GameTime, Color, float, float> orig, SpriteBatch spriteBatch,
		GameTime gameTime, Color color, float rotation, float scale)
	{
		bool hide = Active && Main.menuMode == 888 && Main.MenuUI.CurrentState is UIWorldLoad;
		orig(spriteBatch, gameTime, color, rotation, hide ? 0f : scale);
	}

	public override void Unload()
	{
		LogoHook?.Dispose();
		if (!Main.dedServ)
			MapReader.Unload();
		Viewer = null;
		Passes = null;
		Controls = null;
	}

	private static void Reset(On_UIWorldLoad.orig_ctor orig, UIWorldLoad self)
	{
		// The screen can be made again while a world generates (the menu rebuilt, when the game reloads its texts): the live
		// viewer then starts again instead of stopping for good
		if (BigWorldMod.Instance.UIChanger.WorldgenThread is not { IsAlive: true })
			Generating = false;
		Active = ViewerEnabled;
		orig(self);
	}

	public static void Build(UIWorldLoad self)
	{
		MapReader.Stop();
		self.Append(Viewer = new LiveWorldViewer());
		self.Append(Passes = new PassList());
		self.Append(Controls = new UIElement { Height = new StyleDimension(40f, 0f) });

		UIChanger uiChanger = BigWorldMod.Instance.UIChanger;
		AddControl(0, () => Language.GetTextValue("Mods.BigWorld.Abort"), () => uiChanger.Abort(null!, null!),
			() => new Color(190, 45, 45));
		AddControl(1, () => Text(PassControl.PauseAfterEach ? "PauseEachOn" : "PauseEachOff"),
			() => PassControl.PauseAfterEach = !PassControl.PauseAfterEach);
		AddControl(2, () => Text(PassControl.PauseAfterLast ? "PauseLastOn" : "PauseLastOff"),
			() => PassControl.PauseAfterLast = !PassControl.PauseAfterLast);
		AddControl(3, () => Text(PassControl.Paused ? PassControl.Holding ? "Resume" : "Pausing" : "Pause"),
			() => PassControl.Paused = !PassControl.Paused, () => !PassControl.Paused ? new Color(73, 94, 171) :
				PassControl.Holding ? new Color(190, 45, 45) : new Color(190, 130, 30));
		AddControl(4, () => Text("Skip"), PassControl.Skip);
		AddControl(5, () => Text("Repeat"), PassControl.RepeatLast);
		AddControl(6, () => Text("Speed", Text("Speed" + Math.Clamp(WorldgenSettings.Instance.ViewerSpeed, 1, MapReader.Speeds)),
			Math.Clamp(WorldgenSettings.Instance.ViewerSpeed, 1, MapReader.Speeds), MapReader.Speeds), () =>
		{
			WorldgenSettings.Instance.ViewerSpeed = WorldgenSettings.Instance.ViewerSpeed % MapReader.Speeds + 1;
			WorldgenSettings.Instance.SaveChanges();
		});
	}

	private static string Text(string key, params object[] args)
	{
		return Language.GetTextValue("Mods.BigWorld.Viewer." + key, args);
	}

	private static void AddControl(int index, Func<string> text, Action action, Func<Color>? color = null)
	{
		const int count = 7;
		UITextPanel<string> button = new(text(), 0.8f)
		{
			Left = new StyleDimension(3f, (float)index / count),
			Width = new StyleDimension(-6f, 1f / count),
			Height = new StyleDimension(40f, 0f)
		};
		button.OnUpdate += _ =>
		{
			if (text() is { } current && current != button.Text)
				button.SetText(current);
			if (color != null)
				button.BackgroundColor = color() * (button.IsMouseHovering ? 1f : 0.7f);
		};
		button.OnLeftClick += (_, _) =>
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			action();
		};
		button.OnMouseOver += UIChanger.FadedMouseOver;
		button.OnMouseOut += UIChanger.FadedMouseOut;
		Controls!.Append(button);
	}

	private static void Layout(On_UIWorldLoad.orig_Update orig, UIWorldLoad self, GameTime gameTime)
	{
		orig(self, gameTime);
		if (!Active || Viewer?.Parent != self)
			return;

		foreach (UIElement child in self.Children)
		{
			float? top = child switch
			{
				UIGenProgressBar => 10f,
				UIHeader => 115f,
				_ => null
			};
			if (top == null)
				continue;
			child.Top.Pixels = top.Value;
			child.Recalculate();
		}

		CalculatedStyle screen = self.GetDimensions();
		float listWidth = Math.Clamp(screen.Width * 0.22f, 220f, 340f);
		float height = screen.Height - ContentTop - 70f;
		Place(Viewer, 20f, ContentTop, screen.Width - listWidth - 50f, height);
		Place(Passes!, screen.Width - listWidth - 20f, ContentTop, listWidth, height);
		float controlsWidth = Math.Min(1300f, screen.Width - 40f);
		Place(Controls!, (screen.Width - controlsWidth) / 2, screen.Height - 55f, controlsWidth, 40f);
	}

	private static void Place(UIElement element, float left, float top, float width, float height)
	{
		element.Left.Pixels = left;
		element.Top.Pixels = top;
		element.Width.Pixels = width;
		element.Height.Pixels = height;
		element.Recalculate();
	}

	/// <summary>Special seeds replace the text of the current step (random digits, reversed...), and tips are drawn below</summary>
	private static void PlainText(ILContext il)
	{
		ILCursor cursor = new(il);
		foreach (Instruction instruction in il.Instrs.ToArray())
			if (instruction.MatchLdsfld<WorldGen>(nameof(WorldGen.drunkWorldGenText)) ||
			    instruction.MatchLdsfld<WorldGen>(nameof(WorldGen.getGoodWorldGen)) ||
			    instruction.MatchLdsfld<WorldGen>(nameof(WorldGen.notTheBees)))
			{
				cursor.Goto(instruction, MoveType.After);
				cursor.EmitDelegate((bool scrambled) => scrambled && !Active);
			}
			else if (instruction.Operand is MethodReference { DeclaringType.Name: "GameTipsDisplay" } method &&
			         method.Name is "Update" or "Draw")
			{
				bool update = method.Name == "Update";
				instruction.OpCode = OpCodes.Pop;
				instruction.Operand = null;
				cursor.Goto(instruction, MoveType.After);
				cursor.EmitDelegate(() =>
				{
					if (Active)
						return;
					if (update)
						Main.gameTips.Update();
					else
						Main.gameTips.Draw();
				});
			}
	}

	public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
	{
		Generating = true;
	}

	public override void PostWorldGen()
	{
		Generating = false;
	}

	public override void OnWorldUnload()
	{
		Generating = false;
	}

	/// <summary>Tells the mod the pass is from, and its name when it does not fit</summary>
	private class PassLine : UIText
	{
		private const float TextScale = 0.8f;
		private readonly GenPass Pass;
		private string? Owner;

		public PassLine(GenPass pass) : base(pass.Name, TextScale)
		{
			Pass = pass;
		}

		protected override void DrawSelf(SpriteBatch spriteBatch)
		{
			base.DrawSelf(spriteBatch);
			if (!IsMouseHovering)
				return;
			Owner ??= Mods();
			bool cut = FontAssets.MouseText.Value.MeasureString(Text).X * TextScale > GetInnerDimensions().Width;
			UICommon.TooltipMouseText(cut ? $"{Text}\n{Owner}" : Owner);
		}

		private string Mods()
		{
			string owner = Replacer.PassOwner(Pass);
			List<string> editors = Replacer.PassEditors(Pass);
			if (editors.Count == 0)
				return owner;
			return owner + "\n" + FontAssets.MouseText.Value.CreateWrappedText(
				GenerationScreen.Text("ChangedBy", string.Join(", ", editors)), 400f);
		}
	}

	/// <summary>Every pass of the generation, with the remaining time above</summary>
	private class PassList : UIPanel
	{
		private const float LineHeight = 22f;

		private readonly UIText Remaining = new("...", 0.8f) { Width = StyleDimension.Fill, IsWrapped = true };
		private const float ReasonHeight = 110f;

		private readonly UITextPanel<string> LogButton = StuckWatch.LogButton(22f);
		private readonly UIText Reason = new("", 0.7f)
		{
			Top = new StyleDimension(52f, 0f), Width = StyleDimension.Fill, IsWrapped = true, TextColor = Color.Orange
		};

		private readonly UIScrollbar Scrollbar = new()
			{ Top = new StyleDimension(56f, 0f), Height = new StyleDimension(-62f, 1f), HAlign = 1f };

		private readonly UIList List = new()
		{
			Top = new StyleDimension(50f, 0f),
			Width = new StyleDimension(-25f, 1f),
			Height = new StyleDimension(-50f, 1f),
			ListPadding = 0f,
			ManualSortMethod = _ => { }
		};

		private PassControl.Entry[] Shown = Array.Empty<PassControl.Entry>();
		private int Followed = -1;

		public PassList()
		{
			BackgroundColor = UICommon.MainPanelBackground;
			List.SetScrollbar(Scrollbar);
			Append(Remaining);
			Append(Scrollbar);
			Append(List);
		}

		public override void Update(GameTime gameTime)
		{
			base.Update(gameTime);
			PassControl.Entry[] passes = PassControl.Passes;
			if (passes.Length > 0 && passes.All(entry => entry.State is PassControl.State.Done or PassControl.State.Skipped))
				Remaining.SetText(GenerationScreen.Text("Completed", TimeSpan.FromSeconds(passes.Sum(entry => entry.Seconds))
					.Humanize(2, minUnit: TimeUnit.Second)));
			else if (StuckWatch.Current is { } stuck)
				Remaining.SetText(stuck.Title);
			else if (BigWorldMod.Instance.UIChanger.TimeRemaining() is { } remaining)
				Remaining.SetText(remaining);
			ShowReason(StuckWatch.Current?.Reason);

			if (passes != Shown)
			{
				Shown = passes;
				Followed = -1;
				List.Clear();
				foreach (PassControl.Entry entry in passes)
					List.Add(Line(entry));
			}

			int current = PassControl.Current;
			if (current == Followed || IsMouseHovering)
				return;
			Followed = current;
			Scrollbar.ViewPosition = current * LineHeight - List.GetInnerDimensions().Height / 2;
		}

		/// <summary>The button on the second line and the reason under it, above the list</summary>
		private void ShowReason(string? reason)
		{
			if (reason != null)
				Reason.SetText(reason);
			if (reason != null == (LogButton.Parent != null))
				return;
			float moved = reason != null ? ReasonHeight : 0f;
			List.Top.Pixels = 50f + moved;
			List.Height.Pixels = -50f - moved;
			Scrollbar.Top.Pixels = 56f + moved;
			Scrollbar.Height.Pixels = -62f - moved;
			if (reason != null)
			{
				Append(LogButton);
				Append(Reason);
			}
			else
			{
				LogButton.Remove();
				Reason.Remove();
			}

			Recalculate();
		}

		private static UIText Line(PassControl.Entry entry)
		{
			PassLine line = new(entry.Pass)
				{ Width = StyleDimension.Fill, Height = new StyleDimension(LineHeight, 0f), TextOriginX = 0f };
			PassControl.State shown = (PassControl.State)(-1);
			line.OnLeftClick += (_, _) =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				PassControl.Click(entry);
			};
			line.OnRightClick += (_, _) =>
			{
				if (entry.State != PassControl.State.Waiting)
					return;
				SoundEngine.PlaySound(SoundID.MenuTick);
				entry.Disabled = !entry.Disabled;
				shown = (PassControl.State)(-1);
			};
			line.OnMouseOver += (_, _) => line.TextColor = Color.White;
			line.OnMouseOut += (_, _) => shown = (PassControl.State)(-1); // Back to the color of its state
			line.OnUpdate += _ =>
			{
				PassControl.State state = entry.State;
				if (state == shown)
					return;
				shown = state;
				line.SetText(state switch
				{
					PassControl.State.Done => $"{entry.Pass.Name}  {entry.Seconds:0.0}s",
					PassControl.State.Skipped => $"{entry.Pass.Name}  ({Text("Skipped")})",
					_ => entry.Pass.Name
				});
				line.TextColor = state switch
				{
					PassControl.State.Running => Color.Gold,
					PassControl.State.Done => Color.LightGreen,
					PassControl.State.Skipped => Color.OrangeRed,
					_ => entry.Disabled ? new Color(90, 90, 90) : Color.LightGray
				};
			};
			return line;
		}
	}
}
