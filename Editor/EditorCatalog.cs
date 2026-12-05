using Terraria.ObjectData;
using Terraria.UI;

namespace BigWorld.Editor;

/// <summary>Everything that can be placed (or put in a chest), with every mod's</summary>
public class EditorCatalog
{
	public enum Kind { Block, Wall, Liquid, NPC, Item }

	public record Entry(Kind Kind, int Type, int Style, string Name, string ModName, Item? Item)
	{
		/// <summary>The same with other mods, or after they change</summary>
		public string Key => Kind switch
		{
			Kind.Block => $"Block:{TileID.Search.GetName(Type)}:{Style}",
			Kind.Wall => "Wall:" + WallID.Search.GetName(Type),
			Kind.NPC => "NPC:" + NPCID.Search.GetName(Type),
			Kind.Item => "Item:" + ItemID.Search.GetName(Type),
			_ => Type < LiquidID.Count ? $"Liquid:{Type}" : $"Liquid:{ModName}/{Name}"
		};
	}

	#region Favorites

	private static HashSet<string>? Favorites;

	/// <summary>Changes when a favorite is added or removed</summary>
	public static int FavoritesChanged;

	private static string FavoritesFile => Path.Combine(BigWorldMod.FolderPath, "EditorFavorites.txt");

	private static HashSet<string> LoadFavorites()
	{
		if (Favorites != null)
			return Favorites;
		Favorites = new HashSet<string>();
		try
		{
			if (File.Exists(FavoritesFile))
				Favorites.UnionWith(File.ReadAllLines(FavoritesFile).Where(line => line.Length > 0));
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Editor: the favorites could not be read", exception);
		}

		return Favorites;
	}

	public static bool IsFavorite(Entry entry) => LoadFavorites().Contains(entry.Key);

	public static void ToggleFavorite(Entry entry)
	{
		HashSet<string> favorites = LoadFavorites();
		if (!favorites.Remove(entry.Key))
			favorites.Add(entry.Key);
		FavoritesChanged++;
		try
		{
			Directory.CreateDirectory(BigWorldMod.FolderPath);
			File.WriteAllLines(FavoritesFile, favorites.Order());
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Editor: the favorites could not be saved", exception);
		}
	}

	#endregion

	private static readonly Dictionary<Kind, List<Entry>> Entries = new();

	public static List<Entry> Of(Kind kind)
	{
		if (!Entries.TryGetValue(kind, out List<Entry>? entries))
			Entries[kind] = entries = List(kind).ToList();
		return entries;
	}

	/// <summary>By name, or by mod with "@"</summary>
	public static List<Entry> Search(Kind kind, string search)
	{
		string[] words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		return Of(kind).Where(entry => words.All(word => word[0] == '@'
			? entry.ModName.Contains(word[1..], StringComparison.OrdinalIgnoreCase)
			: entry.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
	}

	private static string ModOf(IModType? type) => type?.Mod.DisplayNameClean ?? "Terraria";

	private static IEnumerable<Entry> List(Kind kind)
	{
		IEnumerable<Item> items = ContentSamples.ItemsByType.Values.Where(item => item.type > ItemID.None && !ItemID.Sets.Deprecated[item.type]).OrderBy(item => item.type);
		switch (kind)
		{
			case Kind.Block:
				HashSet<int> listed = new();
				foreach (IGrouping<(int, int), Item> group in items.Where(item => item.createTile >= TileID.Dirt).GroupBy(item => (item.createTile, item.placeStyle)))
				{
					listed.Add(group.Key.Item1);
					Item item = group.First();
					yield return new Entry(kind, item.createTile, item.placeStyle, item.Name, ModOf(item.ModItem), item);
				}

				// Those no item places: natural ones
				for (int type = 0; type < TileLoader.TileCount; type++)
					if (!listed.Contains(type))
						yield return new Entry(kind, type, 0, Spaced(TileID.Search.GetName(type)), ModOf(TileLoader.GetTile(type)), null);
				break;
			case Kind.Wall:
				Dictionary<int, Item> walls = items.Where(item => item.createWall > WallID.None).GroupBy(item => item.createWall)
					.ToDictionary(group => group.Key, group => group.First());
				for (int type = 1; type < WallLoader.WallCount; type++)
				{
					Item? item = walls.GetValueOrDefault(type);
					yield return new Entry(kind, type, 0, item?.Name ?? Spaced(WallID.Search.GetName(type)), ModOf(WallLoader.GetWall(type)), item);
				}

				break;
			case Kind.Liquid:
				int[] buckets = { ItemID.WaterBucket, ItemID.LavaBucket, ItemID.HoneyBucket, ItemID.BottomlessShimmerBucket };
				for (int type = 0; type < buckets.Length; type++)
					yield return new Entry(kind, type, 0, EditorUI.Text("Liquid." + type), "Terraria", ContentSamples.ItemsByType[buckets[type]]);
				foreach (Entry liquid in ModLiquids())
					yield return liquid;
				break;
			case Kind.NPC:
				for (int type = 1; type < NPCLoader.NPCCount; type++)
				{
					string name = Lang.GetNPCNameValue(type);
					yield return new Entry(kind, type, 0, name.Length > 0 ? name : Spaced(NPCID.Search.GetName(type)), ModOf(NPCLoader.GetNPC(type)), null);
				}

				break;
			case Kind.Item:
				foreach (Item item in items)
					yield return new Entry(kind, item.type, 0, item.Name, ModOf(item.ModItem), item);
				break;
		}
	}

	/// <summary>Liquids mods add through ModLiquidLib</summary>
	private static List<Entry> ModLiquids()
	{
		List<Entry> liquids = new();
		try
		{
			Type? loader = ModLoader.TryGetMod("ModLiquidLib", out Mod library) ? library.Code.GetType("ModLiquidLib.ModLoader.LiquidLoader") : null;
			int count = loader?.GetProperty("LiquidCount")?.GetValue(null) as int? ?? 0;
			for (int type = LiquidID.Count; type < count; type++)
				if (loader!.GetMethod("GetLiquid")!.Invoke(null, new object[] { type }) is IModType liquid)
					liquids.Add(new Entry(Kind.Liquid, type, 0, Spaced(liquid.Name), ModOf(liquid), null));
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Editor: the liquids of mods are not listed", exception);
		}

		return liquids;
	}

	private static string Spaced(string name) => System.Text.RegularExpressions.Regex.Replace(name[(name.LastIndexOf('/') + 1)..], "([a-z])([A-Z])", "$1 $2");

	public static void Draw(SpriteBatch spriteBatch, Entry entry, Vector2 center)
	{
		if (entry.Item != null)
		{
			ItemSlot.DrawItemIcon(entry.Item, ItemSlot.Context.InventoryItem, spriteBatch, center, 0.8f, 32f, Color.White);
			return;
		}

		Texture2D texture;
		Rectangle source;
		switch (entry.Kind)
		{
			case Kind.Block:
				Main.instance.LoadTiles(entry.Type);
				texture = TextureAssets.Tile[entry.Type].Value;
				source = Main.tileFrameImportant[entry.Type]
					? TileObjectData.GetTileData(entry.Type, 0) is { } data ? new Rectangle(0, 0, data.CoordinateFullWidth, data.CoordinateFullHeight) : new Rectangle(0, 0, 16, 16)
					: new Rectangle(18, 18, 16, 16);
				break;
			case Kind.Wall:
				Main.instance.LoadWall(entry.Type);
				texture = TextureAssets.Wall[entry.Type].Value;
				source = new Rectangle(36, 36, 32, 32);
				break;
			case Kind.NPC:
				Main.instance.LoadNPC(entry.Type);
				texture = TextureAssets.Npc[entry.Type].Value;
				source = new Rectangle(0, 0, texture.Width, texture.Height / Math.Max(1, Main.npcFrameCount[entry.Type]));
				break;
			default:
				texture = TextureAssets.MagicPixel.Value;
				source = new Rectangle(0, 0, 1, 1);
				spriteBatch.Draw(texture, new Rectangle((int)center.X - 10, (int)center.Y - 10, 20, 20), Color.CornflowerBlue);
				return;
		}

		source = Rectangle.Intersect(source, texture.Bounds);
		if (source.IsEmpty)
			return;
		float scale = Math.Min(1, 32f / Math.Max(source.Width, source.Height));
		spriteBatch.Draw(texture, center, source, Color.White, 0, source.Size() / 2, scale, SpriteEffects.None, 0);
	}

	public static void Unload() => Entries.Clear();
}

/// <summary>Squares of entries. Only those in view are drawn: there can be ten thousand</summary>
public class EditorGrid : UIElement
{
	private const int Cell = 42;

	private readonly UIScrollbar Bar;
	private List<EditorCatalog.Entry> Entries = new();
	public Func<EditorCatalog.Entry, bool> Selected = _ => false;
	public Action<EditorCatalog.Entry> Chosen = _ => { };

	public EditorGrid(UIScrollbar bar) => Bar = bar;

	public void Show(List<EditorCatalog.Entry> entries)
	{
		Entries = entries;
		Bar.ViewPosition = 0;
	}

	/// <summary>Its row in the middle</summary>
	public void ScrollTo(int index)
	{
		Bar.ViewPosition = Math.Max(0, index / Columns * Cell - GetDimensions().Height / 2 + Cell / 2);
	}

	private int Columns => Math.Max(1, (int)(GetDimensions().Width / Cell));

	private EditorCatalog.Entry? Under(Vector2 mouse)
	{
		CalculatedStyle area = GetDimensions();
		int column = (int)((mouse.X - area.X) / Cell), row = (int)((mouse.Y - area.Y + Bar.ViewPosition) / Cell);
		int index = row * Columns + column;
		return ContainsPoint(mouse) && column < Columns && index >= 0 && index < Entries.Count ? Entries[index] : null;
	}

	public override void LeftClick(UIMouseEvent evt)
	{
		base.LeftClick(evt);
		if (Under(evt.MousePosition) is not { } entry)
			return;
		SoundEngine.PlaySound(SoundID.MenuTick);
		Chosen(entry);
	}

	public override void RightClick(UIMouseEvent evt)
	{
		base.RightClick(evt);
		if (Under(evt.MousePosition) is not { } entry)
			return;
		SoundEngine.PlaySound(SoundID.MenuTick);
		EditorCatalog.ToggleFavorite(entry);
	}

	public override void ScrollWheel(UIScrollWheelEvent evt)
	{
		base.ScrollWheel(evt);
		Bar.ViewPosition -= evt.ScrollWheelValue;
	}

	protected override void DrawSelf(SpriteBatch spriteBatch)
	{
		CalculatedStyle area = GetDimensions();
		int columns = Columns, rows = (Entries.Count + columns - 1) / columns;
		Bar.SetView(area.Height, Math.Max(area.Height, rows * Cell));
		EditorCatalog.Entry? under = IsMouseHovering ? Under(Main.MouseScreen) : null;
		int first = (int)Math.Ceiling(Bar.ViewPosition / Cell);
		for (int i = first * columns; i < Entries.Count; i++)
		{
			float y = area.Y + i / columns * Cell - Bar.ViewPosition;
			if (y + Cell > area.Y + area.Height)
				break;
			EditorCatalog.Entry entry = Entries[i];
			Rectangle square = new((int)area.X + i % columns * Cell, (int)y, Cell - 2, Cell - 2);
			spriteBatch.Draw(TextureAssets.InventoryBack.Value, square, Selected(entry) ? Color.Gold : entry == under ? Color.White : Color.White * 0.7f);
			EditorCatalog.Draw(spriteBatch, entry, square.Center());
			if (EditorCatalog.IsFavorite(entry))
				spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(square.Right - 9, square.Y + 3, 6, 6), Color.Gold);
		}

		if (under != null)
			UICommon.TooltipMouseText($"{under.Name}\n{under.ModName}\n{EditorUI.Text(EditorCatalog.IsFavorite(under) ? "Unfavorite" : "Favorite")}");
	}
}
