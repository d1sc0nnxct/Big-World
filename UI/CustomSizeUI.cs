namespace BigWorld.UI;

public class CustomSizeUI : SettingsScreen
{
	private const string LocalizationPath = "Mods.BigWorld.CustomSizes";

	public WorldSettings WorldSettings;
	private readonly UIText Memory = new("") { TextOriginX = 0f, Width = new StyleDimension(0f, 1f) };
	private (int x, int y) MemorySize;

	public CustomSizeUI() : base("SizeTitle")
	{
		WorldSettings = OptionHelper.WorldSettings;

		Panel.HAlign = 0f;
		Panel.Left = new StyleDimension(0f, 0.04f);
		Panel.Width = new StyleDimension(0f, 0.54f);
		Panel.MaxWidth = StyleDimension.Fill;
		Append(new OptionsSelector
		{
			Left = new StyleDimension(0f, 0.6f),
			Top = Panel.Top,
			Width = new StyleDimension(0f, 0.36f),
			Height = Panel.Height
		});

		AddBottomButton(Language.GetTextValue("Mods.BigWorld.Import"), 0.2f, SoundID.MenuTick, () =>
		{
			OptionsParser.Parse(Platform.Get<IClipboard>().Value);
			Main.MenuUI.SetState(new CustomSizeUI());
		}, 50f);
		AddBottomButton(Language.GetTextValue("Mods.BigWorld.Export"), 0.4f, SoundID.MenuTick,
			() => Platform.Get<IClipboard>().Value = OptionsParser.GetJsonText(), 50f);
		AddBottomButton(Language.GetTextValue("Mods.BigWorld.Randomize"), 0.6f, SoundID.MenuTick, () =>
		{
			OptionsSelector.RandomizeSettings();
			Main.MenuUI.SetState(new CustomSizeUI());
		}, 50f);
		AddBottomButton(Language.GetTextValue("Mods.BigWorld.Presets"), 0.8f, SoundID.MenuOpen,
			() => Main.MenuUI.SetState(new PresetUI()), 50f);

		AddSection(Language.GetTextValue("Mods.BigWorld.Config.Headers.Generation"));
		Add(new ConfigList(nameof(WorldgenSettings.FasterWorldgen), Reload));
		Add(new ConfigList(nameof(WorldgenSettings.TallerUnderworld)));
		Add(new ConfigList(nameof(WorldgenSettings.EvenBiomes)));
		Add(new ConfigList(nameof(WorldgenSettings.ProtectStructures)));
		Add(new ConfigList(nameof(WorldgenSettings.FartherFromSpawn)));
		Add(new ConfigList(nameof(WorldgenSettings.FlatterSpawn)));
		Add(new ConfigList(nameof(WorldgenSettings.Multithreaded)));
		Add(new ConfigList(nameof(WorldgenSettings.GiantWorlds)));
		Add(new ConfigList(nameof(WorldgenSettings.ZenithEnabler)));

		AddSection(Text("Sections.Size"));
		AddSizePresets((4200, 1200), (6400, 1800), (8400, 2400), (12600, 3600), (16800, 4800));
		Add(new ConfigNumberTextBox<int>(nameof(Params.SizeX), 100, KnownLimits.MaxX, LocalizationPath));
		Add(new ConfigNumberTextBox<int>(nameof(Params.SizeY), 100, KnownLimits.MaxY(100), LocalizationPath));
		Add(Memory);

		AddSection(Text("Sections.Structures"));
		AddMultiplier(nameof(Params.TempleMultiplier));
		if (WorldgenSettings.Instance.FasterWorldgen)
		{
			AddMultiplier(nameof(Params.DungeonMultiplier));
			AddTiles(nameof(Params.DungeonBrickColor), TileID.BlueDungeonBrick, TileID.GreenDungeonBrick,
				TileID.PinkDungeonBrick);

			AddSection(Text("Sections.Terrain"));
			AddMultiplier(nameof(Params.BeachMultiplier));
			Add(new BooleanExpandableList(nameof(Params.ScaledBeaches), LocalizationPath));
			Add(new EnumInputListBox<TerrainType>(nameof(Params.TerrainType), LocalizationPath));
			Add(new BooleanExpandableList(nameof(Params.EditTerrainPass), LocalizationPath));

			AddSection(Text("Sections.Ores"));
			AddTiles(nameof(Params.Copper), TileID.Copper, TileID.Tin);
			AddTiles(nameof(Params.Iron), TileID.Iron, TileID.Lead);
			AddTiles(nameof(Params.Silver), TileID.Silver, TileID.Tungsten);
			AddTiles(nameof(Params.Gold), TileID.Gold, TileID.Platinum);
			AddTiles(nameof(Params.Cobalt), TileID.Cobalt, TileID.Palladium);
			AddTiles(nameof(Params.Mythril), TileID.Mythril, TileID.Orichalcum);
			AddTiles(nameof(Params.Adamantite), TileID.Adamantite, TileID.Titanium);
		}

		AddSection(Language.GetTextValue("Mods.BigWorld.Config.Headers.Compatibility"));
		Add(new ConfigList(nameof(WorldgenSettings.YieldToOtherMods)));
		Add(new ConfigList(nameof(WorldgenSettings.IgnoreRefusals)));
		Add(new ConfigList(nameof(WorldgenSettings.SkipFailingSteps)));
		List<string> kept = WorldgenSettings.Instance.KeepVanillaPasses;
		AddButton(Text("KeepVanillaPasses", kept.Count > 0 ? string.Join(", ", kept) : Text("NoPass")), EditKeptPasses);

		AddSection(Language.GetTextValue("Mods.BigWorld.Config.Headers.Progress"));
		Add(new ConfigList(nameof(WorldgenSettings.LiveViewer)));
		Add(new ConfigList(nameof(WorldgenSettings.ViewerSpeed), null,
			Enumerable.Range(1, MapReader.Speeds).Select(speed => speed.ToString()).ToArray()));
		Add(new ConfigList(nameof(WorldgenSettings.AccurateTimePrediction)));
		Add(new ConfigList(nameof(WorldgenSettings.SaveOnFail)));
		if (WorldgenSettings.Instance.HiddenWarnings.Count > 0)
			AddButton(Text("ShowWarnings", WorldgenSettings.Instance.HiddenWarnings.Count), () =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				WorldgenSettings.Instance.HiddenWarnings.Clear();
				WorldgenSettings.Instance.SaveChanges();
				Reload();
			});

		AddSection(Text("Sections.More"));
		if (!WorldgenSettings.Instance.FasterWorldgen)
			Add(new UIText(Language.GetTextValue("Mods.BigWorld.OverhauledDisabled"))
				{ Width = new StyleDimension(0f, 1f), IsWrapped = true });
		AddButton(Language.GetTextValue("Mods.BigWorld.OverhauledConfig"),
			() => Open(BigWorldMod.Instance.UIChanger.OverhauledWorldGenConfigurator));
		AddButton(Language.GetTextValue("Mods.BigWorld.VanillaConfig"),
			() => Open(BigWorldMod.Instance.UIChanger.VanillaWorldGenConfigurator));
		AddButton(Language.GetTextValue("Mods.BigWorld.ModAmountsConfig"), () => Open(new ModAmountsConfigurator()));
	}

	private static void Reload()
	{
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	private static void EditKeptPasses()
	{
		SoundEngine.PlaySound(SoundID.MenuOpen);
		UIVirtualKeyboard keyboard = new(Language.GetTextValue("Mods.BigWorld.Config.KeepVanillaPasses.Label"),
			string.Join(", ", WorldgenSettings.Instance.KeepVanillaPasses), text =>
			{
				WorldgenSettings.Instance.KeepVanillaPasses =
					text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
				WorldgenSettings.Instance.SaveChanges();
				Reload();
			}, Reload, allowEmpty: true);
		keyboard.SetMaxInputLength(1000);
		Main.MenuUI.SetState(keyboard);
	}

	private static void Open(UIState state)
	{
		SoundEngine.PlaySound(SoundID.MenuOpen);
		Main.MenuUI.SetState(state);
	}

	private void AddMultiplier(string name)
	{
		Add(new ConfigNumberTextBox<float>(name, 0, float.MaxValue, LocalizationPath));
	}

	private void AddTiles(string name, params int[] tiles)
	{
		Add(new TileExpandableList(name, LocalizationPath, false,
			tiles.Prepend(TileExpandableList.Random).ToArray()));
	}

	private void AddSizePresets(params (int x, int y)[] sizes)
	{
		UIElement row = new() { Width = new StyleDimension(0f, 1f), Height = new StyleDimension(40f, 0f) };
		for (int i = 0; i < sizes.Length; i++)
		{
			(int x, int y) = sizes[i];
			UITextPanel<string> button = new($"{x} x {y}", 0.7f)
			{
				Left = new StyleDimension(0f, (float)i / sizes.Length),
				Width = new StyleDimension(-4f, 1f / sizes.Length)
			};
			Wire(button, () =>
			{
				SoundEngine.PlaySound(SoundID.MenuTick);
				Params.SizeX = x;
				Params.SizeY = y;
			});
			row.Append(button);
		}

		Add(row);
	}

	public override void Update(GameTime gameTime)
	{
		base.Update(gameTime);
		if (MemorySize == (Params.SizeX, Params.SizeY))
			return;
		if (Params.SizeX > 0)
			Params.SizeY = Math.Min(Params.SizeY, KnownLimits.MaxY(Params.SizeX));
		MemorySize = (Params.SizeX, Params.SizeY);
		long needed = KnownLimits.EstimatedBytes(Params.SizeX, Params.SizeY);
		long free = KnownLimits.FreeBytes();
		Memory.SetText(Text("Memory", $"{needed / 1073741824.0:0.0}", $"{free / 1073741824.0:0.0}"));
		Memory.TextColor = needed > free ? Color.OrangeRed : Color.LightGreen;
	}

	protected override void Reset()
	{
		WorldgenSettings settings = WorldgenSettings.Instance;
		foreach (FieldInfo field in typeof(WorldgenSettings).GetFields())
			if (field.Name != nameof(WorldgenSettings.NearPlayerUpdates) && // Not on this screen
			    field.GetCustomAttribute<DefaultValueAttribute>() is { } standard)
				field.SetValue(settings, standard.Value);
		settings.KeepVanillaPasses.Clear();
		settings.HiddenWarnings.Clear();
		settings.SaveChanges();

		OptionHelper.ClearAll();
		Params.Wipe();
		WorldSettings.SetDefaultSize();
		Reload();
	}

	protected override void Back()
	{
		WorldSettings.ApplySize();
		if (KnownLimits.IsVanillaSize(Params.SizeX, Params.SizeY))
		{
			Main.MenuUI.SetState(BigWorldMod.Instance.UIChanger.UIWorldCreation);
			return;
		}

#if !SPECIALDEBUG
		UIState? Prev()
		{
			return new CustomSizeUI();
		}

		UIState? Next()
		{
			return BigWorldMod.Instance.UIChanger.UIWorldCreation;
		}

		if (WorldgenSettings.Instance.FasterWorldgen)
		{
			if (Params.SizeX < KnownLimits.OverhauledMinX)
			{
				WarningUI.Show("OverhauledMinX", Prev, Next, KnownLimits.OverhauledMinX);
				return;
			}

			if (Params.SizeY < KnownLimits.OverhauledMinY)
			{
				WarningUI.Show("OverhauledMinY", Prev, Next, KnownLimits.OverhauledMinY);
				return;
			}
		}
		else
		{
			if (Params.SizeX < KnownLimits.NormalMinX)
			{
				WarningUI.Show("NormalMinX", Prev, Next, KnownLimits.NormalMinX);
				return;
			}

			if (Params.SizeY < KnownLimits.OverhauledMinY)
			{
				WarningUI.Show("OverhauledMinY", Prev, Next, KnownLimits.OverhauledMinY);
				return;
			}

			if (Params.SizeX > KnownLimits.NormalMaxX)
			{
				WarningUI.Show("NormalMaxX", Prev, Next);
				return;
			}

			if (Params.SizeX > KnownLimits.ComfortNormalMaxX)
			{
				WarningUI.Show("ComfortNormalMaxX", Prev, Next);
				return;
			}
		}
#endif

		Main.MenuUI.SetState(BigWorldMod.Instance.UIChanger.UIWorldCreation);
	}
}
