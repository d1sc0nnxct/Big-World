using Terraria.ModLoader.IO;
using System.IO.Compression;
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
/// <item>Loading: the world file is read from the disk as it goes instead of entirely into memory first. Mod data
/// (.twld) is unpacked as it is read: unpacked whole first, over 2 GB (mods saving data for every tile of a huge world)
/// could not be loaded at all.</item>
/// <item>When the memory gets low during the generation: a full compacting garbage collection, also in the middle of a
/// pass (<see cref="Check" />).</item>
/// </list>
/// Cloud saves and vanilla sized worlds keep the vanilla code.
/// </summary>
public class LowMemory : ModSystem
{
	private const long LowBytes = 1L << 30;

	/// <summary>Allocated since the last cleanup for another one to be worth it</summary>
	private const long WorthBytes = 256L << 20;

	private const int PauseMilliseconds = 10_000;

	private static long CleanedAt, CleanedTime;

	/// <summary>Doubled after each cleanup that freed little: the memory is in use, collecting again only costs time</summary>
	private static long Pause = PauseMilliseconds;
	private static int Checking;

	private static readonly List<IDisposable> Hooks = new();

	private static readonly Type WorldFileType = typeof(WorldFile);
	private static readonly FieldInfo HasCache = WorldFileType.GetField("_hasCache", BindingFlags.Static | BindingFlags.NonPublic)!;

	public override void Load()
	{
		MethodInfo? save = WorldFileType.GetMethod("InternalSaveWorld", BindingFlags.Static | BindingFlags.NonPublic);
		if (save != null)
			Hooks.Add(new ILHook(save, SaveEdit));

		MethodInfo? fromStream = typeof(TagIO).GetMethod(nameof(TagIO.FromStream), new[] { typeof(Stream), typeof(bool) });
		if (fromStream != null)
			Hooks.Add(new Hook(fromStream, StreamingTags));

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
		CleanedAt = -WorthBytes;
		Pause = PauseMilliseconds;
		GC.Collect(); // FreeBytes is as of the last collection
	}

	/// <summary>Every second during the generation, on a timer's thread</summary>
	public static void Check()
	{
		if (Interlocked.Exchange(ref Checking, 1) != 0)
			return; // Still cleaning
		try
		{
			// As of the last collection, minus what was allocated since
			long free = KnownLimits.FreeBytes() -
			            Math.Max(0, GC.GetTotalMemory(false) - GC.GetGCMemoryInfo().HeapSizeBytes);
			if (free >= LowBytes || GC.GetTotalAllocatedBytes() - CleanedAt < WorthBytes ||
			    Environment.TickCount64 - CleanedTime < Pause)
				return;
			GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
			CleanedAt = GC.GetTotalAllocatedBytes();
			CleanedTime = Environment.TickCount64;
			long after = KnownLimits.FreeBytes();
			Pause = after - free < WorthBytes ? Math.Min(Pause * 2, 600_000) : PauseMilliseconds;
			BigWorldMod.Instance.Logger.Info(
				$"Low memory: cleaned up, {free >> 20} MB free before, {after >> 20} MB after");
		}
		finally
		{
			Checking = 0;
		}
	}

	/// <summary>
	/// Unpacked as it is read instead of into memory first (at most 2 GB). Also files of a few MB: data that is the same for
	/// every tile is packed up to a thousand times smaller
	/// </summary>
	private static TagCompound StreamingTags(Func<Stream, bool, TagCompound> orig, Stream stream, bool compressed)
	{
		if (!compressed || !stream.CanSeek || stream.Length - stream.Position < 1 << 20)
			return orig(stream, compressed);
		return TagIO.Read(new BigEndianReader(new BufferedStream(new GZipStream(stream, CompressionMode.Decompress), 1 << 20)));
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
