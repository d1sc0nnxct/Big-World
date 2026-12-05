namespace BigWorld.CustomSized;

public class WorldSettings
{
	public UIWorldCreation UIWorldCreation = null!;
	public static int BaseX;
	public static int BaseY;

	public WorldSettings()
	{
		Params.Wipe();

		On_UIWorldCreation.SetDefaultOptions += ResetSize;
		On_UIWorldCreation.ClickSizeOption += SetSize;
		On_WorldGen.setWorldSize += SetWorldSize;
		On_WorldGen.clearWorld += SetWorldSize;

		MapRelated.CheckBounds(true);
		Terraria.Map.IL_MapHelper.InternalSaveMap += MapRelated.CapMapRunLengths;
	}

	private void ResetSize(On_UIWorldCreation.orig_SetDefaultOptions orig, UIWorldCreation self)
	{
		orig(self);
		UIWorldCreation = self;
		SetDefaultSize();
		if (BaseX > 0 || BaseY > 0)
			ApplySize();

		BigWorldMod.Instance.UIChanger.VanillaWorldGenConfigurator?.Dispose();
		BigWorldMod.Instance.UIChanger.VanillaWorldGenConfigurator = new VanillaWorldGenConfigurator();
		BigWorldMod.Instance.UIChanger.OverhauledWorldGenConfigurator = new OverhauledWorldGenConfigurator();
	}

	public static void SetDefaultSize()
	{
		if (BaseX <= 0 && BaseY <= 0)
		{
			SetSizeTo(ModLoader.TryGetMod("CalamityMod", out Mod _)
				? 2
				: 1); //Calamity have large worlds by defaults and do it in a way that fucks with this logic
		}

		if (BaseX > 0)
			Params.SizeX = BaseX;
		if (BaseY > 0)
			Params.SizeY = BaseY;
		if (BaseX > 0 || BaseY > 0)
			Params.ClampSize();
	}

	private static void SetSize(On_UIWorldCreation.orig_ClickSizeOption orig, UIWorldCreation self, UIMouseEvent evt,
		UIElement listeningElement)
	{
		orig(self, evt, listeningElement);

		FieldAccessor<int> optionSize = VanillaInterface.OptionSize(self);
		int newSize = optionSize.Value;
		SetSizeTo(newSize);
	}

	public void ApplySize()
	{
		int size = Params.SizeX switch
		{
			4200 when Params.SizeY == 1200 => 0,
			6400 when Params.SizeY == 1800 => 1,
			8400 when Params.SizeY == 2400 => 2,
			_ => -1
		};

		FieldAccessor<int> optionSize = VanillaInterface.OptionSize(UIWorldCreation);
		optionSize.Value = size;

		object[] sizeButtons = VanillaInterface.SizeButtons(UIWorldCreation).Value;

		Type groupOptionButtonType = sizeButtons.GetType().GetElementType()!;
		MethodInfo setCurrentOptionMethod =
			groupOptionButtonType.GetMethod("SetCurrentOption", BindingFlags.Instance | BindingFlags.Public)!;

		foreach (object groupOptionButton in sizeButtons)
			setCurrentOptionMethod.Invoke(groupOptionButton, new object[] { size });
	}

	private static void SetSizeTo(int sizeId)
	{
		switch (sizeId)
		{
			case 0:
				Params.SizeX = 4200;
				Params.SizeY = 1200;
				break;
			case 1:
				Params.SizeX = 6400;
				Params.SizeY = 1800;
				break;
			case 2:
				Params.SizeX = 8400;
				Params.SizeY = 2400;
				break;
		}
	}

	/// <summary>In clearWorld, for a world that is loaded: its own size stays</summary>
	private static bool Loading;

	private static void SetWorldSize(On_WorldGen.orig_setWorldSize orig)
	{
		SetWorldSize(!Loading);

		orig();
	}

	private static void SetWorldSize(On_WorldGen.orig_clearWorld orig)
	{
		// Loading a world also calls clearWorld, right after reading the size from the file: forcing the chosen size
		// there loaded every other world with the wrong dimensions (crash or corruption) once a size had been picked
		SetWorldSize(WorldGen.generatingWorld);

		Loading = !WorldGen.generatingWorld && !Main.dedServ; // clearWorld calls setWorldSize
		try
		{
			orig();
		}
		finally
		{
			Loading = false;
		}
	}

	private static void Allocate(int sizeX, int sizeY)
	{
		// Servers never use the map, which is 4 of the ~18 bytes per tile. Clients need it even while generating: the
		// live viewer and World Gen Previewer read it then
		Main.Map = Main.dedServ ? new WorldMap(8401, 2401) : new WorldMap(sizeX, Math.Min(sizeY, Array.MaxLength / sizeX));
		GiantWorlds.Allocate(sizeX, sizeY);
	}

	private static void SetWorldSize(bool applyChosenSize)
	{
		if (applyChosenSize && Params.SizeX != -1)
		{
			Main.maxTilesX = Params.SizeX;
			Main.maxTilesY = Params.SizeY;
		}

		if (!GiantWorlds.Enabled && Math.Max(Main.maxTilesX, Main.maxTilesY) > ushort.MaxValue)
		{
			string message = Language.GetTextValue("Mods.BigWorld.InvalidSizes.GiantWorldsOff", Main.maxTilesX, Main.maxTilesY);
			Utils.ShowFancyErrorMessage(message, 0);
			throw new Exception(message);
		}

		WideWorldPoints.Check();
		GiantWorlds.CheckArea();

		if (8400 < Main.maxTilesX || 2400 < Main.maxTilesY)
		{
			int chunkX = (Main.maxTilesX - 1) / Main.sectionWidth + 1;
			int chunkY = (Main.maxTilesY - 1) / Main.sectionHeight + 1;
			// Keep a margin of allocated tiles past the world edge. Without it, a width/height that is an exact
			// multiple of the section size (12800, 4800...) had no tile past the edge at all, while e.g. 12802 had
			// almost a section of slack. Code that writes a few tiles past the edge (Calamity's Brimstone Crag, other
			// mods' structures) then crashed only on "round" sizes: the "make the size end in 2" workaround.
			// Vanilla itself always allocates at least one extra tile (8401 x 2401).
			int newSizeX = Math.Max(chunkX * Main.sectionWidth + KnownLimits.EdgeMarginX, 8401);
			int newSizeY = Math.Max(chunkY * Main.sectionHeight + KnownLimits.EdgeMarginY, 2401);

			if (!GiantWorlds.Enabled)
			{
				newSizeX = Math.Min(newSizeX, ushort.MaxValue);
				newSizeY = Math.Min(newSizeY, ushort.MaxValue);
			}

			try
			{
				Allocate(newSizeX, newSizeY);
			}
			catch (Exception exception) when ((exception.InnerException ?? exception) is OutOfMemoryException or IOException)
			{
				// Some of the tile data has the new size: back to one size for all of it
				Main.maxTilesX = 8400;
				Main.maxTilesY = 2400;
				Allocate(8401, 2401);
				string message =
					Language.GetTextValue("Mods.BigWorld.InvalidSizes.TooBigFromRAM", newSizeX, newSizeY);
				Utils.ShowFancyErrorMessage(message, 0);
				throw new Exception(message);
			}
		}

		int newWidth = Main.maxTilesX / Main.textureMaxWidth + 2;
		int newHeight = Main.maxTilesY / Main.textureMaxHeight + 2;
		if (newWidth > Main.mapTargetX || newHeight > Main.mapTargetY)
		{
			Main.mapTargetX = Math.Max(5, newWidth);
			Main.mapTargetY = Math.Max(3, newHeight);
			Main.instance.mapTarget = new RenderTarget2D[Main.mapTargetX, Main.mapTargetY];
			Main.initMap = new bool[Main.mapTargetX, Main.mapTargetY];
			Main.mapWasContentLost = new bool[Main.mapTargetX, Main.mapTargetY];
		}
	}
}