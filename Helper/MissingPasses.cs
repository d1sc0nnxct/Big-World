namespace BigWorld.Helper;

/// <summary>
/// A mod that removes vanilla passes (Remnants) makes another mod that looks for them fail, which stops the generation
/// (SOTS, "Create Ocean Caves"). When a mod fails on the pass list, it runs again with empty passes instead of the
/// removed ones, which are then removed.
/// </summary>
public class MissingPasses : ModSystem
{
	private static string[] Vanilla = Array.Empty<string>();
	private static ILHook? Hook;

	public override void Load()
	{
		MethodInfo? method = typeof(SystemLoader).GetMethod(nameof(SystemLoader.ModifyWorldGenTasks));
		if (method != null)
			Hook = new ILHook(method, Edit);
	}

	public override void Unload()
	{
		Hook?.Dispose();
		Hook = null;
	}

	private void Edit(ILContext il)
	{
		ILCursor cursor = new(il);
		if (!cursor.TryGotoNext(MoveType.Before, i => i.MatchCallvirt<ModSystem>(nameof(ModifyWorldGenTasks))))
		{
			Mod.Logger.Warn("SystemLoader.ModifyWorldGenTasks changed, passes removed by other mods are not handled");
			return;
		}

		cursor.Remove();
		cursor.EmitCall(typeof(MissingPasses).GetMethod(nameof(Run), BindingFlags.Static | BindingFlags.NonPublic)!);
		cursor.Index = 0;
		cursor.EmitLdarg0();
		cursor.EmitDelegate((List<GenPass> passes) => { Vanilla = passes.Select(pass => pass.Name).ToArray(); });
	}

	private static void Run(ModSystem system, List<GenPass> passes, ref double totalWeight)
	{
		GenPass[] before = passes.ToArray();
		double weight = totalWeight;
		try
		{
			system.ModifyWorldGenTasks(passes, ref totalWeight);
		}
		catch (Exception exception) when (Vanilla.Any(name => Array.TrueForAll(before, pass => pass.Name != name)))
		{
			passes.Clear();
			passes.AddRange(before);
			totalWeight = weight;
			List<GenPass> added = AddMissing(passes);
			BigWorldMod.Instance.Logger.Warn($"{system.FullName} failed to add its generation steps, trying again with the steps " +
			                                 $"other mods removed ({string.Join(", ", added.Select(pass => pass.Name))})", exception);
			system.ModifyWorldGenTasks(passes, ref totalWeight);
			passes.RemoveAll(added.Contains);
		}
	}

	/// <summary>At the place they have in vanilla</summary>
	private static List<GenPass> AddMissing(List<GenPass> passes)
	{
		List<GenPass> added = new();
		int previous = -1;
		foreach (string name in Vanilla)
		{
			int index = passes.FindIndex(pass => pass.Name == name);
			if (index < 0)
			{
				index = previous + 1;
				PassLegacy empty = new(name, (_, _) => { });
				passes.Insert(index, empty);
				added.Add(empty);
			}

			previous = index;
		}

		return added;
	}
}
