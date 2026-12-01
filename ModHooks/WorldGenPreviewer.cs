namespace AdvancedWorldGen.ModHooks;

public class WorldGenPreviewer : ModSystem
{
	private Hook? Hook;

	public override void Load()
	{
		if (ModLoader.TryGetMod("WorldGenPreviewer", out Mod mod) &&
		    mod.TryGetMethod("WorldGenPreviewer.UIWorldLoadSpecial", "CancelClick",
			    BindingFlags.NonPublic | BindingFlags.Instance, out MethodInfo? methodInfo))
			Hook = new Hook(methodInfo, CancelClick);
	}

	public override void Unload()
	{
		Hook?.Dispose();
	}

	private static void Unpause()
	{
		if (!ModLoader.TryGetMod("WorldGenPreviewer", out Mod mod))
			return;
		Type? type = mod.GetType().Assembly.GetType("WorldGenPreviewer.WorldGenPreviewerModWorld");
		FieldInfo? fieldInfo = type?.GetField("continueWorldGen",
			BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
		fieldInfo?.SetValue(null, true);
	}

	private static void CancelClick(Action<object, UIMouseEvent, UIElement> action, object self, UIMouseEvent evt,
		UIElement listeningElement)
	{
		Unpause();
		AdvancedWorldGenMod.Instance.UIChanger.Abort(evt, listeningElement);
	}
}