namespace BigWorld.UI;

/// <summary>The list of seeds, with the options that make up a seed one level down</summary>
public class OptionsSelector : UIPanel
{
	private static bool ShowHidden;
	private readonly LocalizedText Description = Language.GetText("Mods.BigWorld.NoneSelected.Description");
	private Option? Shown;

	private readonly UITextPanel<string> Up;
	private readonly UIText UIDescription;
	private UIList UIList = null!;

	public OptionsSelector()
	{
		BackgroundColor = UICommon.MainPanelBackground;

		UIText uiTitle = new(Language.GetTextValue("Mods.BigWorld.Settings.SeedsTitle"), 0.75f, true) { HAlign = 0.5f };
		uiTitle.Height = uiTitle.MinHeight;
		Append(uiTitle);
		Append(new UIHorizontalSeparator
		{
			Width = new StyleDimension(0f, 1f),
			Top = new StyleDimension(43f, 0f),
			Color = Color.Lerp(Color.White, new Color(63, 65, 151, 255), 0.85f) * 0.9f
		});

		Up = new UITextPanel<string>(Language.GetTextValue("UI.Back"), 0.8f);
		Up.OnLeftClick += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuClose);
			Show(Shown?.Parent);
		};
		Up.OnMouseOver += UIChanger.FadedMouseOver;
		Up.OnMouseOut += UIChanger.FadedMouseOut;

		UIDescription = new UIText(Description, 0.75f)
			{ HAlign = 0.5f, VAlign = 0.5f, Width = new StyleDimension(0f, 1f), IsWrapped = true };

		CreateSelectableOptions();

		Append(new UIHorizontalSeparator
		{
			Width = new StyleDimension(0f, 1f),
			Top = new StyleDimension(-80f, 1f),
			Color = Color.Lerp(Color.White, new Color(63, 65, 151, 255), 0.85f) * 0.9f
		});

		UISlicedImage uIDescriptionBox =
			new(Main.Assets.Request<Texture2D>("Images/UI/CharCreation/CategoryPanelHighlight"))
			{
				Width = new StyleDimension(0f, 1f),
				Height = new StyleDimension(70f, 0),
				Top = new StyleDimension(-70f, 1f),
				HAlign = 0.5f,
				Color = Color.LightGray * 0.7f
			};
		uIDescriptionBox.SetSliceDepths(10);
		uIDescriptionBox.Append(UIDescription);
		Append(uIDescriptionBox);
	}

	private void Show(Option? parent)
	{
		Shown = parent;
		if (parent == null)
			Up.Remove();
		else
			Append(Up);
		UIDescription.SetText(Description);
		CreateOptionList();
	}

	private void CreateSelectableOptions()
	{
		UIScrollbar uiScrollbar = new()
		{
			Height = new StyleDimension(-140f, 1f),
			Top = new StyleDimension(50, 0f),
			HAlign = 1f
		};
		UIList = new UIList
		{
			Height = new StyleDimension(-140f, 1f),
			Width = new StyleDimension(-20f, 1f),
			Top = new StyleDimension(50, 0f)
		};
		UIList.SetScrollbar(uiScrollbar);
		Append(uiScrollbar);
		Append(UIList);
		CreateOptionList();

		LocalizedText showHiddenDescription = Language.GetText("Mods.BigWorld.ShowHidden.Description");
		LocalizedText hideHiddenDescription = Language.GetText("Mods.BigWorld.HideHidden.Description");
		UIImage uiImage = new(TextureAssets.InventoryTickOff)
		{
			HAlign = 1f
		};
		uiImage.OnLeftClick += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			ShowHidden = !ShowHidden;
			uiImage.SetImage(ShowHidden ? TextureAssets.InventoryTickOn : TextureAssets.InventoryTickOff);
			CreateOptionList();
			UIDescription.SetText(ShowHidden ? hideHiddenDescription : showHiddenDescription);
		};
		uiImage.OnMouseOver += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			UIDescription.SetText(ShowHidden ? hideHiddenDescription : showHiddenDescription);
		};
		uiImage.OnMouseOut += delegate
		{
			SoundEngine.PlaySound(SoundID.MenuTick);
			UIDescription.SetText(Description);
		};
		Append(uiImage);
	}

	private void CreateOptionList()
	{
		float currentHeight = 50;
		UIList.Clear();
		bool isLookingAtSomething = false;
		Option? shown = Shown;

		void SetDefaultDescription(UIMouseEvent evt, UIElement listeningElement)
		{
			UIDescription.SetText(Description);
		}

		foreach ((_, Option? option) in OptionHelper.OptionDict)
		{
			if (option.Hidden && !ShowHidden) continue;
			if (option.Parent != Shown) continue;
			GroupOptionButton<bool> clickableText = new(true,
				Language.GetText("Mods." + option.ModName + "." + option.SimplifiedName),
				Language.GetText("Mods." + option.ModName + "." + option.SimplifiedName + ".Description"), Color.White,
				null)
			{
				HAlign = 0.5f,
				Width = new StyleDimension(0f, 1f),
				Height = new StyleDimension(40f, 0f),
				Top = new StyleDimension(currentHeight, 0f)
			};
			currentHeight += 40;
			UIList.Add(clickableText);

			clickableText.SetCurrentOption(option.Enabled is not false);
			if (option.Enabled is null)
				clickableText.SetColor(Colors.InventoryDefaultColor, 0.35f);
			clickableText.OnLeftClick += delegate
			{
				if (Shown != shown) // The click opened the options of this seed
					return;
				bool selected = clickableText.IsSelected;
				if (selected)
					option.Disable();
				else
					option.Enable();

				CreateOptionList();
			};
			clickableText.OnMouseOver += delegate
			{
				if (!isLookingAtSomething)
					UIDescription.SetText(clickableText.Description);
			};
			clickableText.OnMouseOut += SetDefaultDescription;


			if (option.Children.Count != 0)
			{
				LocalizedText downLevel = Language.GetText("Mods.BigWorld.DownLevel");
				UIImage uiImage = new(UIChanger.CopyOptionsTexture)
				{
					Left = new StyleDimension(-15, 0f),
					HAlign = 1f,
					VAlign = 0.5f
				};
				uiImage.OnMouseOver += delegate
				{
					SoundEngine.PlaySound(SoundID.MenuTick);
					UIDescription.SetText(downLevel);
					isLookingAtSomething = true;
				};
				uiImage.OnMouseOut += delegate
				{
					SoundEngine.PlaySound(SoundID.MenuTick);
					UIDescription.SetText(clickableText.Description);
					isLookingAtSomething = false;
				};
				uiImage.OnLeftClick += delegate
				{
					SoundEngine.PlaySound(SoundID.MenuOpen);
					Show(option);
				};
				clickableText.Append(uiImage);
			}
			else if (option.Enabled is not false)
			{
				foreach (string conflict in option.Conflicts)
					if (OptionHelper.OptionsContains(conflict))
					{
						LocalizedText conflictDescription =
							Language.GetText("Mods.BigWorld." + option.SimplifiedName + ".Conflicts." +
							                 conflict);
						UIImage uiImage = new(UICommon.ButtonErrorTexture)
						{
							Left = new StyleDimension(-15, 0f),
							HAlign = 1f,
							VAlign = 0.5f
						};
						uiImage.OnMouseOver += delegate
						{
							SoundEngine.PlaySound(SoundID.MenuTick);
							UIDescription.SetText(conflictDescription);
							isLookingAtSomething = true;
						};
						uiImage.OnMouseOut += delegate
						{
							SoundEngine.PlaySound(SoundID.MenuTick);
							UIDescription.SetText(clickableText.Description);
							isLookingAtSomething = false;
						};
						clickableText.Append(uiImage);
						break;
					}
			}
		}
	}

	public static void RandomizeSettings()
	{
		if (Main.rand.NextBool(1_000))
		{
			Params.TempleMultiplier = float.PositiveInfinity;
			return;
		}

		foreach ((string? _, Option? option) in OptionHelper.OptionDict)
			RandomizeOption(option);

		double maxSize = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)KnownLimits.BytesPerTile();
		double ratio = Main.rand.NextFloat(2, 5);
		double lambda = 7 / maxSize;
		double size = -Math.Log(Main.rand.NextDouble()) / lambda + 1_000_000;
		Params.SizeX = (int)(Math.Sqrt(size / (ratio + 1)) * ratio);
		Params.SizeY = (int)(size / Params.SizeX);
		Params.ClampSize();

		FieldAccessor<int> optionSize = VanillaInterface.OptionSize(OptionHelper.WorldSettings.UIWorldCreation);
		optionSize.Value = -1;

		Params.BeachMultiplier = Main.rand.NextFloat(0.5f, 2);
		Params.DungeonMultiplier = Main.rand.NextFloat(0.4f, 5f);
		if (Main.rand.NextBool(4))
			Params.TempleMultiplier = (float)(-Math.Log(Main.rand.NextDouble()) * 7 + 5);
		else
			Params.TempleMultiplier = Main.rand.NextFloat(0.4f, 5f);
	}

	private static void RandomizeOption(Option option)
	{
		if (option.Children.Count == 0)
		{
			if (Main.rand.NextBool(3))
				option.Enable();
			else
				option.Disable();
		}
		else
		{
			foreach (Option? childOption in option.Children)
				RandomizeOption(childOption);
		}
	}
}