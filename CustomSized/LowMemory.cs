using System.Runtime;
using Terraria.IO;

namespace BigWorld.CustomSized;

/// <summary>
/// Keeps big worlds within the computer's memory, at the cost of some speed.
/// <list type="bullet">
/// <item>Saving: vanilla builds the whole world file in memory, copies it, then reads the old and new files back in
/// memory too (3 to 5 times the file size at once, and a file over 2 GB cannot be saved at all). Worlds bigger than
/// vanilla are written straight to "world.wld.tmp", validated from the disk, and only then put in place: the previous
/// file is never touched until the new one is known good.</item>
/// <item>Loading: the world file is read from the disk as it goes instead of entirely into memory first.</item>
/// <item>When the world barely fits in the available memory: a full compacting garbage collection between generation
/// passes, so temporary memory from one pass is returned before the next.</item>
/// </list>
/// Cloud saves and vanilla sized worlds keep the vanilla code.
/// </summary>
public class LowMemory : ModSystem
{
	/// <summary>Memory is tight for the world being generated</summary>
	public static bool Active;

	private static readonly List<IDisposable> Hooks = new();

	private static readonly Type WorldFileType = typeof(WorldFile);
	private static readonly FieldInfo HasCache = WorldFileType.GetField("_hasCache", BindingFlags.Static | BindingFlags.NonPublic)!;

	public override void Load()
	{
		MethodInfo? save = WorldFileType.GetMethod("InternalSaveWorld", BindingFlags.Static | BindingFlags.NonPublic);
		if (save != null)
			Hooks.Add(new ILHook(save, SaveEdit));

		MethodInfo? load = WorldFileType.GetMethod(nameof(WorldFile.LoadWorld), new[] { typeof(bool) });
		if (load != null)
			try
			{
				Hooks.Add(new ILHook(load, StreamingLoad));
			}
			catch (Exception exception)
			{
				Mod.Logger.Warn($"World loading keeps reading the whole file in memory: {exception.Message}");
			}
	}

	public override void Unload()
	{
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	private static bool BiggerThanVanilla => (long)Main.maxTilesX * Main.maxTilesY > 8400L * 2400;

	public override void PreWorldGen()
	{
		GC.Collect(); // FreeBytes is as of the last collection
		long free = KnownLimits.FreeBytes();
		Active = BiggerThanVanilla && KnownLimits.EstimatedBytes(Main.maxTilesX, Main.maxTilesY) > free;
		if (Active)
			Mod.Logger.Info($"Low memory for a {Main.maxTilesX} x {Main.maxTilesY} world ({free / 1048576} MB free): " +
			                "memory is cleaned up between generation passes, generation will be slower");
	}

	public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
	{
		if (!Active)
			return;
		for (int i = tasks.Count; i > 0; i--)
			tasks.Insert(i, new PassLegacy("Low memory cleanup", (_, _) => Collect(), 0));
	}

	public override void PostWorldGen()
	{
		Active = false;
	}

	private static void Collect()
	{
		GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
		GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
	}

	/// <summary>At the start of the vanilla method, so that other mods' hooks on it still run</summary>
	private static void SaveEdit(ILContext il)
	{
		ILCursor cursor = new(il);
		ILLabel vanilla = cursor.DefineLabel();
		cursor.EmitLdarg0();
		cursor.EmitLdarg1();
		cursor.EmitDelegate(StreamingSave);
		cursor.EmitBrfalse(vanilla);
		cursor.EmitRet();
		cursor.MarkLabel(vanilla);
	}

	/// <summary>False for vanilla to save</summary>
	private static bool StreamingSave(bool useCloudSaving, bool resetTime)
	{
		if (useCloudSaving || !BiggerThanVanilla)
			return false;

		Save(resetTime);
		return true;
	}

	private static void Save(bool resetTime)
	{
		// Same steps as WorldFile.InternalSaveWorld, without holding the file in memory
		Utils.TryCreatingDirectory(Main.WorldPath);
		if (Main.skipMenu)
			return;
		CallWorldFile((bool)HasCache.GetValue(null)! ? "SetTempToCache" : "SetTempToOngoing");
		if (resetTime)
			CallWorldFile("ResetTempsToDayTime");
		string? path = Main.worldPathName;
		if (path == null)
			return;
		if (!(bool)TmlType("BackupIO").GetField("archiveLock", AnyStatic)!.GetValue(null)!)
			TmlType("BackupIO+World").GetMethod("ArchiveWorld", AnyStatic)!.Invoke(null, new object[] { path, false });

		string temp = path + ".tmp";
		using (FileStream stream = new(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
		using (BinaryWriter writer = new(stream))
			WorldFile.SaveWorld_Version2(writer);

		bool valid;
		using (FileStream stream = new(temp, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
		using (BinaryReader reader = new(stream))
			valid = !Main.validateSaves || WorldFile.ValidateWorld(reader);
		if (!valid)
		{
			// The previous save is still in place
			BigWorldMod.Instance.Logger.Error($"The saved world failed validation, kept the previous file. Invalid save left in {temp}");
			return;
		}

		if (File.Exists(path))
		{
			string backup = path + ".bak";
			CallWorldFile("DoRollingBackups", backup);
			// One step: there is no moment without a world file
			File.Replace(temp, path, backup);
		}
		else
		{
			File.Move(temp, path);
		}

		TmlType("IO.WorldIO").GetMethod("Save", AnyStatic)!.Invoke(null, new object[] { path, false });
	}

	private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	/// <summary>tModLoader keeps its backup and modded world data classes internal</summary>
	internal static Type TmlType(string name)
	{
		return typeof(Main).Assembly.GetType("Terraria.ModLoader." + name, true)!;
	}

	private static void CallWorldFile(string name, params object[] arguments)
	{
		WorldFileType.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments);
	}

	/// <summary>
	/// <c>new MemoryStream(FileUtilities.ReadAllBytes(path, cloud))</c> becomes <see cref="OpenWorld" />: the file itself
	/// for local worlds bigger than vanilla.
	/// </summary>
	private static void StreamingLoad(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.Before,
			    i => i.MatchCall(typeof(FileUtilities), nameof(FileUtilities.ReadAllBytes)),
			    i => i.MatchNewobj<MemoryStream>(),
			    i => i.MatchStloc(out _)))
		{
			BigWorldMod.Instance.Logger.Warn("WorldFile.LoadWorld changed, world loading keeps reading the whole file in memory");
			return;
		}

		cursor.Next!.Operand = il.Import(typeof(LowMemory).GetMethod(nameof(OpenWorld))!);
		cursor.Index++;
		cursor.Remove(); // the MemoryStream
		cursor.Next!.MatchStloc(out int local);
		il.Body.Variables[local].VariableType = il.Import(typeof(Stream));
	}

	public static Stream OpenWorld(string path, bool cloud)
	{
		if (cloud || new FileInfo(path).Length < 64 << 20)
			return new MemoryStream(FileUtilities.ReadAllBytes(path, cloud));
		return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
	}
}
