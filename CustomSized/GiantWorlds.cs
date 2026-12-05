using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MonoMod.Core;
using MonoMod.Utils;
using Terraria.ModLoader.Config;
using Terraria.ModLoader.Core;

namespace BigWorld.CustomSized;

/// <summary>
/// Worlds wider or taller than 65535 tiles. The tilemap keeps its size in 16 bits, which only its indexer reads: it gets a
/// size of its own. The indexer is inlined in everything compiled before that, so it has to be edited before the mods are
/// compiled, and is slower from then on: only when asked for in the settings.
/// <para />
/// Tiles that do not fit in arrays (2 billion) or in memory are kept in a temporary file instead. A tile's place is an
/// unsigned 32 bit number: 4.29 billion at most.
/// </summary>
public static class GiantWorlds
{
	public static bool Enabled { get; private set; }

	/// <summary>Width, then height. Not static fields: those of a mod are slow to read, and every tile access does</summary>
	private static readonly IntPtr Size = Marshal.AllocHGlobal(8);
	private static readonly List<IDisposable> Hooks = new();
	private static MethodInfo? NewIndexer; // Kept from being collected
	private static readonly List<(FileStream file, MemoryMappedFile map, MemoryMappedViewAccessor view)> Files = new();
	private static bool Fresh;

	private static readonly Type Data = typeof(Main).Assembly.GetType("Terraria.TileData", true)!;
	private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	/// <summary>From the mod's constructor: the configs are not loaded yet</summary>
	public static void Load()
	{
		string path = Path.Combine(ConfigManager.ModConfigPath, "BigWorld_WorldgenSettings.json");
		bool giant, overhauled;
		try
		{
			if (!File.Exists(path))
				return;
			JObject config = JObject.Parse(File.ReadAllText(path));
			giant = config.Value<bool?>(nameof(WorldgenSettings.GiantWorlds)) == true;
			overhauled = config.Value<bool?>(nameof(WorldgenSettings.FasterWorldgen)) == true;
		}
		catch (Exception)
		{
			return; // A damaged config: tModLoader reports it
		}

		if (!giant && !overhauled)
			return;
		if (giant)
			SetSize(Main.tile.Width, Main.tile.Height);
		// A plain jump: hooks count the calls in progress, which is slower than the method itself
		MethodInfo indexer = typeof(Tilemap).GetMethod("get_Item", new[] { typeof(int), typeof(int) })!;
		using (DynamicMethodDefinition copy = new(indexer))
		{
			using ILContext context = new(copy.Definition);
			if (giant)
				context.Invoke(UseSize);
			context.Invoke(TryUnsigned);
			NewIndexer = copy.Generate();
		}

		Hooks.Add(DetourFactory.Current.CreateDetour(indexer, NewIndexer));
		if (!giant)
			return;
		// The size of tilemaps made by others
		Hooks.Add(new ILHook(typeof(Tilemap).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
			new[] { typeof(ushort), typeof(ushort) })!, il =>
		{
			ILCursor cursor = new(il);
			cursor.EmitLdarg1();
			cursor.EmitLdarg2();
			cursor.EmitCall(typeof(GiantWorlds).GetMethod(nameof(SetSize), Static)!);
		}));
		if (!Main.dedServ)
			foreach (MethodInfo method in typeof(WorldMap).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
				if (method.GetParameters() is [{ Name: "x" }, { Name: "y" }, ..])
					Hooks.Add(new ILHook(method, SkipBelowMap));
		// Keyboard lights read tiles from the menu on, compiled with the old indexer inlined: compiled again
		int token = indexer.MetadataToken;
		byte[] call = { 0x28, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
		foreach (MethodBase method in Underworld.Find(typeof(Main).Assembly,
			         (method, il) => method.DeclaringType?.Namespace == "Terraria.GameContent.RGB" && il.AsSpan().IndexOf(call) >= 0))
			Hooks.Add(new ILHook(method, _ => { }));
		Enabled = true;
	}

	public static void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
		AreasFixed = false;
		Enabled = false;
		if (Files.Count > 0)
			Main.tile = NewTilemap(8401, 2401); // Off the files before they are closed
		CloseFiles();
	}

	private static void SetSize(int width, int height)
	{
		Marshal.WriteInt32(Size, 0, width);
		Marshal.WriteInt32(Size, 4, height);
	}

	public static void Allocate(int width, int height)
	{
		long length = (long)width * height;
		try
		{
			if (length > Array.MaxLength)
				UseFiles(length);
			else
				SetLength((uint)length);
		}
		catch (TargetInvocationException exception) when (exception.InnerException is OutOfMemoryException)
		{
			UseFiles(length);
		}

		SetSize(width, height);
		object tilemap = default(Tilemap);
		typeof(Tilemap).GetField(nameof(Tilemap.Width))!.SetValue(tilemap, (ushort)Math.Min(width, ushort.MaxValue));
		typeof(Tilemap).GetField(nameof(Tilemap.Height))!.SetValue(tilemap, (ushort)Math.Min(height, ushort.MaxValue));
		Main.tile = (Tilemap)tilemap;
	}

	private static Tilemap NewTilemap(ushort width, ushort height)
	{
		return (Tilemap)typeof(Tilemap).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
			new[] { typeof(ushort), typeof(ushort) })!.Invoke(new object[] { width, height });
	}

	private static void SetLength(uint length)
	{
		Data.GetMethod("SetLength", Static)!.Invoke(null, new object[] { length });
		CloseFiles();
	}

	private static void UseFiles(long length)
	{
		// Data a mod would first use later would be made for the length of the arrays
		Type generic = typeof(Main).Assembly.GetType("Terraria.TileData`1", true)!;
		foreach (Type type in ModLoader.Mods.SelectMany(mod => AssemblyManager.GetLoadableTypes(mod.Code)))
			if (type is { IsValueType: true, ContainsGenericParameters: false } && typeof(ITileData).IsAssignableFrom(type))
				RuntimeHelpers.RunClassConstructor(generic.MakeGenericType(type).TypeHandle);

		SetLength(1);
		foreach (Delegate resizer in ((Delegate)Data.GetField("OnSetLength", Static)!.GetValue(null)!).GetInvocationList())
		{
			Type data = resizer.Method.DeclaringType!;
			long bytes = length * KnownLimits.SizeOf(data.GetGenericArguments()[0]);
			FileStream file = new(Path.Combine(Main.SavePath, $"BigWorld-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew,
				FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
			MemoryMappedFile map = MemoryMappedFile.CreateFromFile(file, null, bytes, MemoryMappedFileAccess.ReadWrite,
				HandleInheritability.None, true);
			MemoryMappedViewAccessor view = map.CreateViewAccessor(0, bytes);
			Files.Add((file, map, view));
			data.GetProperty("ptr", Static)!.GetSetMethod(true)!
				.Invoke(null, new object[] { view.SafeMemoryMappedViewHandle.DangerousGetHandle() });
		}

		Fresh = true;
		FieldInfo clear = Data.GetField("OnClearEverything", Static)!;
		clear.SetValue(null, (Action?)clear.GetValue(null) + ClearFiles);
		BigWorldMod.Instance.Logger.Info($"{length} tiles are kept in temporary files");
	}

	/// <summary>New files are already empty: writing zeros would only fill the disk</summary>
	private static void ClearFiles()
	{
		if (!Fresh)
		{
			byte[] zeros = new byte[1 << 20];
			foreach ((FileStream _, MemoryMappedFile _, MemoryMappedViewAccessor view) in Files)
				for (long i = 0; i < view.Capacity; i += zeros.Length)
					view.WriteArray(i, zeros, 0, (int)Math.Min(zeros.Length, view.Capacity - i));
		}

		Fresh = false;
	}

	private static void CloseFiles()
	{
		FieldInfo clear = Data.GetField("OnClearEverything", Static)!;
		clear.SetValue(null, (Action?)clear.GetValue(null) - ClearFiles);
		foreach ((FileStream file, MemoryMappedFile map, MemoryMappedViewAccessor view) in Files)
		{
			view.Dispose();
			map.Dispose();
			file.Dispose();
		}

		Files.Clear();
	}

	/// <summary>Once every mod is loaded: what they read of the size of the tilemap, and SubworldLibrary's 65534 limit</summary>
	public static void FixMods()
	{
		if (!Enabled)
			return;
		FieldInfo[] sizes = { typeof(Tilemap).GetField(nameof(Tilemap.Width))!, typeof(Tilemap).GetField(nameof(Tilemap.Height))! };
		foreach (Assembly assembly in ModLoader.Mods.Select(mod => mod.Code).Distinct()
			         .Where(assembly => assembly != typeof(Main).Assembly && assembly != typeof(GiantWorlds).Assembly))
		foreach (MethodBase method in Underworld.Find(assembly, (method, il) =>
		         {
			         for (int i = 0; i + 5 <= il.Length; i++)
				         if (il[i] == 0x7B && il[i + 4] == 0x0A) // ldfld of a field of another assembly
					         try
					         {
						         if (Array.IndexOf(sizes, method.Module.ResolveField(BitConverter.ToInt32(il, i + 1))) >= 0)
							         return true;
					         }
					         catch (Exception)
					         {
						         // The bytes were the middle of another instruction
					         }

			         return false;
		         }))
			try
			{
				Hooks.Add(new ILHook(method, ReadSize));
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Warn($"{method.DeclaringType?.FullName}.{method.Name} reads the wrong size of giant worlds: {exception.Message}");
			}

		if (ModLoader.TryGetMod("SubworldLibrary", out Mod subworlds) && subworlds.Code.GetType("SubworldLibrary.SubworldLibrary")
			    ?.GetMethod("ResizeSubworld", Static) is { } resize && resize.GetParameters().Length == 2)
			Hooks.Add(new Hook(resize, (Action<int, int> orig, int width, int height) =>
			{
				// clearWorld makes room for these
				if (Math.Max(Main.maxTilesX, Main.maxTilesY) < ushort.MaxValue)
					orig(width, height);
			}));
	}

	private static void ReadSize(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(MoveType.After, i => i.MatchLdfld<Tilemap>(nameof(Tilemap.Width)) || i.MatchLdfld<Tilemap>(nameof(Tilemap.Height))))
		{
			bool width = cursor.Prev!.MatchLdfld<Tilemap>(nameof(Tilemap.Width));
			cursor.EmitPop();
			cursor.EmitLdcI8(Size + (width ? 0 : 4));
			cursor.EmitConvI();
			cursor.EmitLdindI4();
		}
	}

	private static bool AreasFixed;

	/// <summary>
	/// How many caves, ores... there are comes from "Main.maxTilesX * Main.maxTilesY", negative over 2 billion tiles: none.
	/// The game and the mods make a double of it, the multiplication becomes one of doubles.
	/// </summary>
	public static void CheckArea()
	{
		if (AreasFixed || (long)Main.maxTilesX * Main.maxTilesY <= int.MaxValue)
			return;
		AreasFixed = true;
		FieldInfo width = typeof(Main).GetField(nameof(Main.maxTilesX))!, height = typeof(Main).GetField(nameof(Main.maxTilesY))!;
		int count = 0;
		foreach (Assembly assembly in ModLoader.Mods.Select(mod => mod.Code).Prepend(typeof(Main).Assembly).Distinct())
		foreach (MethodBase method in Underworld.Find(assembly, (method, il) =>
		         {
			         for (int i = 0; i + 12 <= il.Length; i++)
				         // ldsfld, ldsfld, mul, conv.r8
				         if (il[i] == 0x7E && il[i + 5] == 0x7E && il[i + 10] == 0x5A && il[i + 11] == 0x6C &&
				             method.Module.ResolveField(BitConverter.ToInt32(il, i + 1)) == width &&
				             method.Module.ResolveField(BitConverter.ToInt32(il, i + 6)) == height)
					         return true;
			         return false;
		         }))
			try
			{
				Hooks.Add(new ILHook(method, MultiplyDoubles));
				count++;
			}
			catch (Exception exception)
			{
				BigWorldMod.Instance.Logger.Warn($"{method.DeclaringType?.FullName}.{method.Name} is not edited for this area: {exception.Message}");
			}

		BigWorldMod.Instance.Logger.Info($"{count} methods edited for more than 2 billion tiles");
	}

	private static void MultiplyDoubles(ILContext il)
	{
		ILCursor cursor = new(il);
		while (cursor.TryGotoNext(i => i.MatchLdsfld<Main>(nameof(Main.maxTilesX)), i => i.MatchLdsfld<Main>(nameof(Main.maxTilesY)),
			       i => i.MatchMul(), i => i.MatchConvR8()))
		{
			cursor.Index++;
			cursor.EmitConvR8();
			cursor.Index++;
			cursor.EmitConvR8();
		}
	}

	private static void UseSize(ILContext il)
	{
		ILCursor cursor = new(il);
		foreach (string name in new[] { nameof(Tilemap.Width), nameof(Tilemap.Height) })
		{
			cursor.Index = 0;
			while (cursor.TryGotoNext(i => i.MatchLdarg(0), i => i.MatchLdfld<Tilemap>(name)))
			{
				// The first one is kept: branches go to it
				cursor.Next!.OpCode = OpCodes.Nop;
				cursor.Next.Operand = null;
				cursor.Index++;
				cursor.Remove();
				cursor.EmitLdcI8(Size + (name == nameof(Tilemap.Width) ? 0 : 4));
				cursor.EmitConvI();
				cursor.EmitLdindI4();
			}
		}
	}

	/// <summary>Out of the map: tries the position read unsigned before throwing</summary>
	private static void TryUnsigned(ILContext il)
	{
		ILCursor cursor = new(il);
		cursor.GotoNext(i => i.MatchNewobj<IndexOutOfRangeException>(), i => i.MatchThrow());
		// Kept: branches go to it
		cursor.Next!.OpCode = OpCodes.Ldarg_0;
		cursor.Next.Operand = null;
		cursor.Index++;
		cursor.Remove();
		cursor.EmitLdarg1();
		cursor.EmitLdarg2();
		cursor.EmitCall(typeof(GiantWorlds).GetMethod(nameof(Unsigned), Static)!);
		cursor.EmitRet();
	}

	/// <summary>
	/// Mods turn positions into <see cref="Point16" /> (signed 16 bits) and read the tile there: below row 32767 the row
	/// arrives negative. Past 65535 it wraps to the top and the tile read is wrong, but nothing throws
	/// (<see cref="WideWorldPoints" /> swaps the usual way of doing it in mods for a 32 bit one).
	/// </summary>
	private static Tile Unsigned(ref Tilemap map, int x, int y)
	{
		int fixedX = WideWorldPoints.Fix(x), fixedY = WideWorldPoints.Fix(y);
		if (fixedX == x && fixedY == y)
			throw new IndexOutOfRangeException();
		return map[fixedX, fixedY];
	}

	/// <summary>The map is one array too: when the world does not fit in it, its bottom is never revealed</summary>
	private static void SkipBelowMap(ILContext il)
	{
		ILCursor cursor = new(il);
		ILLabel inside = cursor.DefineLabel();
		cursor.EmitLdarg2();
		cursor.EmitLdarg0();
		cursor.EmitLdfld(typeof(WorldMap).GetField(nameof(WorldMap.MaxHeight))!);
		cursor.EmitBlt(inside);
		if (il.Method.ReturnType.MetadataType != Mono.Cecil.MetadataType.Void)
		{
			Mono.Cecil.Cil.VariableDefinition nothing = new(il.Method.ReturnType);
			il.Body.Variables.Add(nothing);
			il.Body.InitLocals = true;
			cursor.Emit(OpCodes.Ldloc, nothing);
		}

		cursor.EmitRet();
		cursor.MarkLabel(inside);
	}
}
