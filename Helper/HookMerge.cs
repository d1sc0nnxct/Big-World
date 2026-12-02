using MonoMod.Utils;

namespace BigWorld.Helper;

/// <summary>
/// Runs our replacement of a vanilla method together with other mods' hooks on it instead of choosing one of them.
/// <para />
/// A detour (<c>On_WorldGen.X</c>, <c>WorldGen.DetourPass</c>) wraps the method: whatever the method's body is, the
/// detour runs around it and calls it as "orig". Replacing the vanilla body itself (instead of adding one more detour)
/// puts our code at the bottom of that chain, so every other mod's detour still runs, before and after ours.
/// <para />
/// An IL edit (<c>IL_WorldGen.X</c>, <c>WorldGen.ModifyPass</c>) changes the vanilla instructions, which our version does
/// not have: those cannot be merged, the vanilla method is kept so their change applies.
/// </summary>
public static class HookMerge
{
	/// <summary>
	/// Makes <paramref name="replacement" /> the body of <paramref name="method" />. The replacement is static and takes
	/// the method's parameters (preceded by the instance for an instance method, and by <paramref name="id" /> when
	/// given). Returns null, leaving the vanilla body, when another mod IL-edited the method (unless
	/// <paramref name="force" />).
	/// </summary>
	public static ILHook? ReplaceBody(MethodBase method, MethodInfo replacement, string description, int? id = null,
		bool force = false)
	{
		HashSet<string> editors = ModCompatibility.ForeignILHookOwners(method);
		if (editors.Count > 0 && !force)
		{
			BigWorldMod.Instance.Logger.Info(
				$"{description} is IL-edited by {string.Join(", ", editors)}, keeping the vanilla version so their changes apply");
			return null;
		}

		if (editors.Count > 0)
			BigWorldMod.Instance.Logger.Warn(
				$"{description} is IL-edited by {string.Join(", ", editors)}, their changes are lost: \"Let other world generation mods win\" is off");

		HashSet<string> detours = ModCompatibility.ForeignHookOwners(method);
		if (detours.Count > 0)
			BigWorldMod.Instance.Logger.Info(
				$"{description} is hooked by {string.Join(", ", detours)}, running their hooks around the overhauled version");

		int arguments = method.GetParameters().Length + (method.IsStatic ? 0 : 1);
		try
		{
			return new ILHook(method, il =>
			{
				il.Body.ExceptionHandlers.Clear();
				il.Body.Variables.Clear();
				il.Instrs.Clear();
				ILCursor cursor = new(il);
				if (id != null)
					cursor.EmitLdcI4(id.Value);
				for (int i = 0; i < arguments; i++)
					cursor.EmitLdarg(i);
				cursor.EmitCall(replacement);
				cursor.EmitRet();
			});
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn($"{description}: could not merge, keeping vanilla: {exception.Message}");
			return null;
		}
	}

	/// <summary>
	/// A callable copy of the method's vanilla code, unaffected by any hook (ours or other mods'), for replacements that
	/// fall back to vanilla.
	/// </summary>
	public static T VanillaCopy<T>(MethodBase method) where T : Delegate
	{
		using DynamicMethodDefinition copy = new(method);
		return copy.Generate().CreateDelegate<T>();
	}
}
