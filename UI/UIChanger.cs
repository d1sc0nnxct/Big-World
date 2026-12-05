namespace BigWorld.UI;

public class UIChanger
{
	public static Asset<Texture2D> CopyOptionsTexture = null!;
	private readonly Asset<Texture2D> OptionsTexture;
	private UIText Description = null!;
	private static float SizeRow;
	public OverhauledWorldGenConfigurator? OverhauledWorldGenConfigurator;
	private GenerationProgress? Progress;
	public Stopwatch Stopwatch;
	private Thread Thread = null!;
	public Thread WorldgenThread => Thread;
	public volatile bool Aborting;
	public VanillaWorldGenConfigurator? VanillaWorldGenConfigurator;
	public UIState UIWorldCreation;

	public UIChanger(Mod mod)
	{
		if (!Main.dedServ)
		{
			OptionsTexture = mod.Assets.Request<Texture2D>("Images/WorldOptions");
			CopyOptionsTexture = mod.Assets.Request<Texture2D>("Images/CopyWorldButton");
		}
		else
		{
			OptionsTexture = null!;
		}
	}

	public void ThreadifyWorldGen(On_WorldGen.orig_do_worldGenCallBack orig, object? threadContext)
	{
		if (!Main.dedServ)
		{
			threadContext ??= new GenerationProgress();
			Progress = (GenerationProgress)threadContext;
			Aborting = false;
			Thread = new Thread(() =>
			{
				try
				{
					orig(threadContext);
				}
				catch (Exception exception)
				{
					if (Aborting)
						return; // Abort() already saved (or not) and handles the menu

					GenerationScreen.Generating = false;
					// This used to be swallowed silently, leaving the player stuck on the loading screen with no log
					BigWorldMod.Instance.Logger.Error("World generation failed", exception);
					if (Main.tile.Width > 0)
					{
						try
						{
							EmergencySaving("Failed");
						}
						catch (Exception saveException)
						{
							BigWorldMod.Instance.Logger.Error("Emergency save failed", saveException);
						}
					}

					// Same behaviour as tModLoader's own world generation callback
					Utils.ShowFancyErrorMessage(Language.GetTextValue("tModLoader.WorldGenError") + "\n" + exception, 0);
				}
				finally
				{
					RestoreLogo();
					// Only reset at the end of a generation that worked: sand stopped falling and altars could not be
					// smashed in the worlds played after a failed or aborted one
					WorldGen.gen = WorldGen.noTileActions = false;
				}
			}) { Name = "WorldGen", IsBackground = true };
			Thread.Start();
			Thread.Join(); // The task of CreateNewWorld ends with the generation, like in vanilla
		}
		else
		{
			orig(threadContext);
		}
	}

	/// <summary>
	/// The menu's logo shrinks to nothing while drunk worlds generate, and turns in remix ones, until a world is entered:
	/// it was missing from the menu after a generation that failed or was aborted
	/// </summary>
	private static void RestoreLogo()
	{
		WorldGen.drunkWorldGen = WorldGen.drunkWorldGenText = WorldGen.remixWorldGen = false;
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
		foreach ((string name, float value) in new[] { ("logoRotation", 0f), ("logoRotationSpeed", 0f), ("logoScale", 1f) })
			typeof(Main).GetField(name, flags)?.SetValue(Main.instance, value);
	}

	private static void EmergencySaving(string suffix)
	{
		Replacer.IngameUnreplace();
		Replacer.WorldgenUnreplace();
		if (WorldgenSettings.Instance.SaveOnFail)
		{
			Main.WorldFileMetadata = FileMetadata.FromCurrentSettings(FileType.World);
			Main.worldName += "_" + suffix;
			if (Main.spawnTileX == 0)
			{
				Main.spawnTileX = Main.maxTilesX / 2;
				Main.spawnTileY = Main.maxTilesY / 2;
			}

			WorldFile.SaveWorld();
		}
	}

	public void AddCancel(On_UIWorldLoad.orig_ctor orig, UIWorldLoad self)
	{
		orig(self);
		if (!Main.dedServ)
		{
			Stopwatch = new Stopwatch();
			PassControl.Install(GenerationScreen.ViewerEnabled);
			if (GenerationScreen.ViewerEnabled)
			{
				GenerationScreen.Build(self);
				Stopwatch.Start();
				return;
			}

			UITextPanel<string> timer = new("");
			self.Append(timer);
			timer.VAlign = 0.7f;
			timer.HAlign = 0.5f;
			UITextPanel<string> logButton = StuckWatch.LogButton(26f);
			timer.OnUpdate += _ =>
			{
				StuckWatch.Report? stuck = StuckWatch.Current;
				if (stuck != null)
					timer.SetText($"{stuck.Title}\n\n{stuck.Reason}");
				else if (TimeRemaining() is { } text)
					timer.SetText(text);
				timer.VAlign = stuck != null ? 0.65f : 0.7f;
				timer.Height.Pixels = stuck != null ? 110f : 0f; // Else the button is outside and gets no clicks
				if (stuck == null)
					logButton.Remove();
				else if (logButton.Parent == null)
					timer.Append(logButton);
				timer.Recalculate();
			};
			timer.Recalculate();

			UITextPanel<string> uiTextPanel = new("");
			self.Append(uiTextPanel);
			uiTextPanel.VAlign = 0.75f;
			uiTextPanel.HAlign = 0.5f;
			uiTextPanel.SetText(Language.GetTextValue("Mods.BigWorld.Abort"));
			uiTextPanel.Recalculate();
			uiTextPanel.OnMouseOver += (_, _) => SoundEngine.PlaySound(SoundID.MenuTick);
			uiTextPanel.OnMouseOut += (_, _) => SoundEngine.PlaySound(SoundID.MenuTick);
			uiTextPanel.OnLeftClick += Abort;
			Stopwatch.Start();
		}
	}

	public string? TimeRemaining()
	{
		if (Progress is not { TotalProgress: > 0 } || Stopwatch.ElapsedMilliseconds <= 500)
			return null;
		return Language.GetTextValue("Mods.BigWorld.Timer",
			(Stopwatch.Elapsed * Math.Max(0, 1 / Progress.TotalProgress - 1)).Humanize(2, minUnit: TimeUnit.Second));
	}

	public void Abort(UIMouseEvent evt, UIElement listeningElement)
	{
		if (Aborting)
			return;
		BigWorldMod.Instance.Logger.Info("Worldgen aborted, ignore any exception below");
		SoundEngine.PlaySound(SoundID.MenuClose);
		Aborting = true;
		GenerationScreen.Generating = false;
		Tilemap tiles = Main.tile;
		Main.tile = new Tilemap();
		WorldGen._genRand = null;
		// Waited for out of the game loop: a step can take a while to reach its next check, the game froze meanwhile
		System.Threading.Tasks.Task.Run(() =>
		{
			try
			{
				Thread?.Join();
				Main.tile = tiles;
				Aborted();
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Error("Abort failed", exception);
				Main.menuMode = 6;
			}
		});
	}

	private void Aborted()
	{
		BigWorldMod.Instance.Logger.Info("End of abortion, exceptions are now relevant again");

		EmergencySaving("Aborted");

		// What vanilla does at the end of a generation
		LowMemory.TmlType("BackupIO").GetField("archiveLock", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
			.SetValue(null, false);
		WorldGenerator.CurrentGenerationProgress = null;
		WorldGen.gen = false;
		WorldGen.generatingWorld = false;
		Main.menuMode = 6;
	}

	/// <summary>tModLoader shows the exception that stops the generation: not when the player asked for it</summary>
	public void HideAbortError(On_Utils.orig_ShowFancyErrorMessage orig, string message, int returnToMenu, UIState returnToState)
	{
		if (!Aborting || Thread.CurrentThread != Thread)
			orig(message, returnToMenu, returnToState);
	}

	/// <summary>Other mods add rows: where the row is cannot be told from the rows under it</summary>
	public static void RememberSizeRow(On_UIWorldCreation.orig_AddWorldSizeOptions orig, UIWorldCreation self,
		UIElement container, float accumulatedHeight, UIElement.MouseEvent clickEvent, string tagGroup,
		float usableWidthPercent)
	{
		SizeRow = accumulatedHeight;
		orig(self, container, accumulatedHeight, clickEvent, tagGroup, usableWidthPercent);
	}

	public void TweakWorldGenUi(On_UIWorldCreation.orig_AddDescriptionPanel origAddDescriptionPanel,
		UIWorldCreation self, UIElement container, float accumulatedHeight, string tagGroup)
	{
		origAddDescriptionPanel(self, container, accumulatedHeight, tagGroup);
		UIWorldCreation = self;

		float top = SizeRow + 44f; // Right under the world sizes, where MakeSizeRow made room
		GroupOptionButton<bool> groupOptionButton = new(true, Language.GetText("Mods.BigWorld.Settings.Open"), null,
			Color.White, null)
		{
			Width = new StyleDimension(-44f, 1f),
			Height = new StyleDimension(40f, 0f),
			Top = new StyleDimension(top, 0f)
		};
		(int, int) size = default;
		groupOptionButton.OnUpdate += _ =>
		{
			groupOptionButton.SetCurrentOption(Params.SizeX > 0 && !KnownLimits.IsVanillaSize(Params.SizeX, Params.SizeY));
			if (Params.SizeX <= 0 || size == (Params.SizeX, Params.SizeY))
				return;
			size = (Params.SizeX, Params.SizeY);
			OptionHelper.WorldSettings.ApplySize();
		};

		VanillaInterface.IconTexture(groupOptionButton).Value = OptionsTexture;

		Description = VanillaInterface.DescriptionText(self).Value;

		groupOptionButton.OnLeftClick += ToOptionsMenu;
		groupOptionButton.OnMouseOver += ShowOptionDescription;
		groupOptionButton.OnMouseOut += self.ClearOptionDescription;

		container.Append(groupOptionButton);
		container.Append(ViewerButton(self, top));

		OptionHelper.ClearAll();
	}

	private GroupOptionButton<bool> ViewerButton(UIWorldCreation self, float top)
	{
		GroupOptionButton<bool> button = new(true, null, null, Color.White, null)
		{
			Width = new StyleDimension(40f, 0f),
			Height = new StyleDimension(40f, 0f),
			Top = new StyleDimension(top, 0f),
			Left = new StyleDimension(-40f, 1f)
		};
		UIImage eye = new(TextureAssets.InventoryTickOn)
			{ HAlign = 0.5f, VAlign = 0.5f, ImageScale = 1.6f, IgnoresMouseInteraction = true, Color = EyeColor() };
		button.Append(eye);
		button.OnUpdate += _ => // Also changed in Big World Settings
		{
			eye.Color = EyeColor();
			button.SetCurrentOption(WorldgenSettings.Instance.LiveViewer);
		};
		button.OnLeftClick += (_, _) =>
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			WorldgenSettings.Instance.LiveViewer = !WorldgenSettings.Instance.LiveViewer;
			WorldgenSettings.Instance.SaveChanges();
		};
		button.OnMouseOver += (_, _) => Description.SetText(Language.GetTextValue("Mods.BigWorld.Viewer.Eye"));
		button.OnMouseOut += self.ClearOptionDescription;
		return button;
	}

	private static Color EyeColor()
	{
		return WorldgenSettings.Instance.LiveViewer ? Color.White : Color.White * 0.4f;
	}

	/// <summary>Makes room for the Big World bar under the world sizes, in the same row</summary>
	public static void MakeSizeRow(ILContext il)
	{
		ILCursor cursor = new(il);
		if (cursor.TryGotoNext(MoveType.After, i => i.MatchCallOrCallvirt<UIWorldCreation>("AddWorldSizeOptions"),
			    i => i.MatchLdloc(out _), i => i.MatchLdcR4(48f)))
			cursor.Emit(OpCodes.Ldc_R4, 44f).Emit(OpCodes.Add);
		else
			BigWorldMod.Instance.Logger.Warn("UIWorldCreation.MakeInfoMenu changed, the Big World bar has no room");
	}

	/// <inheritdoc cref="MakeSizeRow" />
	public static void MakePanelTaller(ILContext il)
	{
		ILCursor cursor = new(il);
		if (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcR4(434f)))
			cursor.Emit(OpCodes.Ldc_R4, 44f + Editor.EditorUI.CreateRow).Emit(OpCodes.Add); // Also "Create in Editor"
		if (cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(280)))
			cursor.Emit(OpCodes.Ldc_I4, 44).Emit(OpCodes.Add);
	}

	public void ToOptionsMenu(UIMouseEvent evt, UIElement listeningElement)
	{
		SoundEngine.PlaySound(SoundID.MenuOpen);
		Main.MenuUI.SetState(new CustomSizeUI());
	}

	public void ShowOptionDescription(UIMouseEvent evt, UIElement listeningElement)
	{
		Description.SetText(Language.GetTextValue("Mods.BigWorld.OptionButton"));
	}

	public static void FadedMouseOver(UIMouseEvent evt, UIElement listeningElement)
	{
		SoundEngine.PlaySound(SoundID.MenuTick);
		UIPanel panel = (UIPanel)evt.Target;
		panel.BackgroundColor = new Color(73, 94, 171);
		panel.BorderColor = Colors.FancyUIFatButtonMouseOver;
	}

	public static void FadedMouseOut(UIMouseEvent evt, UIElement listeningElement)
	{
		UIPanel panel = (UIPanel)evt.Target;
		panel.BackgroundColor = new Color(63, 82, 151) * 0.7f;
		panel.BorderColor = Color.Black;
	}

	public static void CopySettingsButton(On_UIWorldListItem.orig_ctor orig,
		UIWorldListItem self, WorldFileData data, int orderInList,
		bool canBePlayed)
	{
		orig(self, data, orderInList, canBePlayed);

		UIText uiText = VanillaInterface.ButtonLabel(self).Value;
		UIImageButton copyOptionButton = new(CopyOptionsTexture)
		{
			VAlign = 1f,
			Left = new StyleDimension(uiText.Left.Pixels - 4, 0f),
			PaddingTop = 4f,
			PaddingLeft = 4f
		};

		HashSet<string> options = GetOptionsFromData(data);

		options = SetupCopyButton(copyOptionButton, options, uiText);

		uiText.Left.Pixels += 24f;
		self.Append(copyOptionButton);

		data.DrunkWorld = data.DrunkWorld || options.Contains("Drunk.Crimruption");
	}

	public static HashSet<string> GetOptionsFromData(WorldFileData data)
	{
		string path = Path.ChangeExtension(data.Path, ".twld");
		if (!FileUtilities.Exists(path, data.IsCloudSave))
			return new HashSet<string>();
		byte[] buf = FileUtilities.ReadAllBytes(path, data.IsCloudSave);
		TagCompound tags = TagIO.FromStream(new MemoryStream(buf));
		IList<TagCompound> modTags = tags.GetList<TagCompound>("modData");
		HashSet<string> options =
			(from tagCompound in modTags
				where tagCompound.GetString("mod") is "BigWorld" or Legacy.OldName
				select new HashSet<string>(tagCompound.GetCompound("data")?.GetList<string>("Options")))
			.FirstOrDefault() ??
			new HashSet<string>();
		return options;
	}

	public static HashSet<string> SetupCopyButton(UIImageButton copyOptionButton, HashSet<string> options,
		UIText uiText)
	{
		copyOptionButton.OnMouseOver += delegate
		{
			if (options.Count == 0)
			{
				uiText.SetText(Language.GetTextValue("Mods.BigWorld.NoOptions"));
				return;
			}

			string text = Language.GetTextValue("Mods.BigWorld.CopySettings") + " \"";
			bool first = true;
			foreach (string optionText in options.Select(option =>
				         Language.GetTextValue("Mods.BigWorld." + option)))
			{
				if (first)
					first = false;
				else
					text += ", ";

				text += optionText;
				if (text.Length > 55)
				{
					text = string.Concat(text.AsSpan(0, 50), "[...]");
					break;
				}
			}

			uiText.SetText(text + "\"");
		};
		copyOptionButton.OnLeftClick += delegate
		{
			if (options.Count == 0) return;
			string text = "";
			foreach (string option in options)
			{
				if (text != "") text += "|";

				text += option;
			}

			Platform.Get<IClipboard>().Value = text;
			uiText.SetText(Language.GetTextValue("Mods.BigWorld.CopiedSettings"));
		};
		copyOptionButton.OnMouseOut += delegate { uiText.SetText(""); };
		return options;
	}

	public static void SetSpecialName(On_WorldFileData.orig_SetWorldSize orig, WorldFileData self, int x, int y)
	{
		self.WorldSizeX = x;
		self.WorldSizeY = y;
		self._worldSizeName = (x, y) switch
		{
			(4200, 1200) => Language.GetText("UI.WorldSizeSmall"),
			(6400, 1800) => Language.GetText("UI.WorldSizeMedium"),
			(8400, 2400) => Language.GetText("UI.WorldSizeLarge"),
			_ => Language.GetText(Language.GetTextValue("Mods.BigWorld.CustomSizedWorld", x, y))
		};
	}

#if SPECIALDEBUG
	public static void DeleteAllButLast(On_UIWorldSelect.orig_OnInitialize orig, UIWorldSelect uiWorldSelect)
	{
		orig(uiWorldSelect);
		
		UITextPanel<string> uiTextPanel = new(Language.GetTextValue("Mods.BigWorld.DeleteWorlds"))
		{
			Left =
			{
				Pixels = 100
			},
			Top =
			{
				Pixels = 100
			}
		};
		uiTextPanel.OnLeftClick += (_, _) =>
		{
			MethodInfo eraser = typeof(Main).GetMethod("EraseWorld", BindingFlags.Static | BindingFlags.NonPublic)!;
			int saved = -1;
			for (int index = 0; index < Main.WorldList.Count;)
			{
				WorldFileData worldFileData = Main.WorldList[index];
				if (!worldFileData.IsCloudSave && !worldFileData.IsFavorite)
				{
					if (saved == -1)
						saved = index++;
					else if (worldFileData.CreationTime > Main.WorldList[saved].CreationTime)
					{
						eraser.Invoke(null, new object?[] { saved });
						saved = index - 1;
					}
					else
						eraser.Invoke(null, new object?[] { index });
				}
				else
					index++;
			}

			MethodInfo refresher =
				typeof(UIWorldSelect).GetMethod("UpdateWorldsList", BindingFlags.Instance | BindingFlags.NonPublic)!;
			refresher.Invoke(uiWorldSelect, null);
		};
        uiTextPanel.OnMouseOver += FadedMouseOver;
        uiTextPanel.OnMouseOut += FadedMouseOut;

        uiWorldSelect.Append(uiTextPanel);
	}
#endif
}