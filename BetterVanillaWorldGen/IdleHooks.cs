using System.Collections;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.Graphics.Light;

namespace BigWorld.BetterVanillaWorldGen;

/// <summary>
/// Hooks of other mods on the lighting, the interface drawing and NPC updates that do nothing most of the time. They cost
/// for every call (thousands per frame), so each is taken off its method until its condition holds, checked once per
/// frame before the lighting (drawing) or once per tick (updates). Nothing is touched when a mod is missing or changed.
/// </summary>
public class IdleHooks : ModSystem
{
	private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	private sealed record Gate(DetourInfo[] Detours, Func<bool> Needed);

	private static readonly List<Gate> Gates = new(), UpdateGates = new();
	private static readonly List<IDisposable> Hooks = new();

	public override void PostSetupContent()
	{
		// Every NPC's collision goes through it, for the platforms on top of acacia trees
		AddGate("SpiritReforged", typeof(NPC).GetMethod("UpdateCollision", All), "SpiritReforged.Content.Savanna.Tiles.AcaciaTree.TreetopCollisionPlayer",
			"CheckNPCCollision", TreetopPlatforms, true);
		if (Main.dedServ)
			return;
		MethodInfo? tileLight = typeof(TileLightScanner).GetMethod("GetTileLight", All);
		MethodInfo? engineColor = typeof(LightingEngine).GetMethod("GetColor", new[] { typeof(int), typeof(int) });
		string stars = "StarsAbove.Projectiles.";
		AddGate("StarsAbove", tileLight, stars + "StellarNovas.UnlimitedBladeWorksLighting", "UBWLight",
			mod => OwnsProjectile(mod, "UnlimitedBladeWorksBackground"));
		AddGate("StarsAbove", tileLight, stars + "Ranged.QuisUtDeus.CallOfTheStarsLighting", "Light",
			mod => OwnsProjectile(mod, "CallOfTheStarsBackground"));
		AddGate("StarsAbove", tileLight, stars + "Bosses.WarriorOfLight.SpacePowerLighting", "Light",
			mod => OwnsProjectile(mod, "SpacePowerBackground"));
		AddGate("InfernumMode", tileLight, "InfernumMode.Core.GlobalInstances.Systems.EmpressUltimateAttackLightSystem", "ActLikeTheresNoMoon",
			mod => StaticField(mod, "InfernumMode.Core.GlobalInstances.Systems.EmpressUltimateAttackLightSystem", "CelestialObjectNotInSkyForNextFrame", Positive));
		AddGate("DragonLens", tileLight, "DragonLens.Content.Tools.Visualization.LightingSystem", "HackLight",
			mod => StaticField(mod, "DragonLens.Content.Tools.Visualization.Floodlight", "strength", Positive));
		AddGate("Spooky", tileLight, "Spooky.Content.Biomes.SpiderCaveBiome", "SpiderCaveLighting", InSpiderCave);
		AddGate("StarlightRiver", tileLight, "StarlightRiver.Content.Biomes.BiomePassiveLightingSystem", "VitricLightingNew", VitricLighting);
		AddGate("SOTS", engineColor, "SOTS.SOTSDetours", "LightingEngine_GetColor",
			mod => StaticField(mod, "SOTS.FakePlayer.FakePlayerProjectile", "FullBrightThisDrawCycle", Positive));
		// Lights the tiles its pinging tools (Wulfrum, Burrower...) show: only while one of their pings lasts
		AddGate("CalamityMod", typeof(TileDrawing).GetMethod("DrawTiles_GetLightOverride", All), "CalamityMod.Systems.TilePingerSystem",
			"ForceSufficientLight", PingActive);
		// Drawn every frame at no opacity unless an effect runs (it checks a list for null, never for empty)
		AddSkip("CalamityFables", "CalamityFables.Core.VignetteFadeEffects", "DrawVignette",
			mod => VignetteRuns(mod));
	}

	private static bool Positive(object? value) => value is true || value is float and > 0f || value is ICollection { Count: > 0 };

	private static Func<bool>? OwnsProjectile(Mod mod, string name) =>
		mod.Find<ModProjectile>(name) is { } projectile ? () => Main.LocalPlayer.ownedProjectileCounts[projectile.Type] > 0 : null;

	private static Func<bool>? StaticField(Mod mod, string type, string name, Func<object?, bool> test)
	{
		FieldInfo? field = mod.Code.GetType(type)?.GetField(name, All);
		return field == null ? null : () => test(field.GetValue(null));
	}

	/// <summary>The hook leaves every tile alone unless the player is in the spider cave</summary>
	private static Func<bool>? InSpiderCave(Mod mod) =>
		mod.Find<ModBiome>("SpiderCaveBiome") is { } biome ? () => Main.BackgroundEnabled && Main.LocalPlayer.InModBiome(biome) : null;

	/// <summary>The hook needs its squid dome, or the Vitric desert on the screen and ready</summary>
	private static Func<bool>? VitricLighting(Mod mod)
	{
		Type? system = mod.Code.GetType("StarlightRiver.Content.Biomes.BiomePassiveLightingSystem");
		FieldInfo? squid = system?.GetField("inSquidBiome", All), ready = system?.GetField("vitricReady", All);
		FieldInfo? onScreen = mod.Code.GetType("StarlightRiver.Content.Biomes.VitricDesertBiome")?.GetField("onScreen", All);
		ModSystem? instance = mod.GetContent<ModSystem>().FirstOrDefault(content => content.GetType() == system);
		if (instance == null || squid == null || ready == null || onScreen == null)
			return null;
		return () => squid.GetValue(instance) is true || onScreen.GetValue(null) is true && ready.GetValue(instance) is true;
	}

	private static Func<bool>? TreetopPlatforms(Mod mod)
	{
		MethodInfo? platforms = mod.Code.GetType("SpiritReforged.Content.Savanna.Tiles.AcaciaTree.AcaciaTree")?.GetProperty("Platforms", All)?.GetGetMethod(true);
		if (platforms == null)
			return null;
		return () => platforms.Invoke(null, null) is not IEnumerable list || list.GetEnumerator().MoveNext();
	}

	private static Func<bool>? PingActive(Mod mod)
	{
		FieldInfo? effects = mod.Code.GetType("CalamityMod.Systems.TilePingerSystem")?.GetField("tileEffects", All);
		PropertyInfo? active = mod.Code.GetType("CalamityMod.Systems.IPingedTileEffect")?.GetProperty("Active");
		if (effects == null || active == null)
			return null;
		return () => effects.GetValue(null) is not Array array || array.Cast<object>().Any(effect => active.GetValue(effect) is true);
	}

	private static Func<bool>? VignetteRuns(Mod mod)
	{
		Type? type = mod.Code.GetType("CalamityFables.Core.VignetteFadeEffects");
		FieldInfo? vignette = type?.GetField("vignetteOpacityOverride", All), fade = type?.GetField("fadeOpacityOverride", All);
		FieldInfo? vignettes = type?.GetField("vignetteEffects", All), fades = type?.GetField("fadeEffects", All);
		if (vignette == null || fade == null || vignettes == null || fades == null)
			return null;
		return () => Positive(vignette.GetValue(null)) || Positive(fade.GetValue(null)) || Positive(vignettes.GetValue(null)) || Positive(fades.GetValue(null));
	}

	/// <summary>The detour made by <paramref name="type" />.<paramref name="entry" /> on <paramref name="method" /> goes off while <paramref name="needed" /> is false</summary>
	private void AddGate(string modName, MethodInfo? method, string type, string entry, Func<Mod, Func<bool>?> needed, bool update = false)
	{
		if (!ModLoader.TryGetMod(modName, out Mod mod))
			return;
		try
		{
			DetourInfo[] detours = method == null ? [] : DetourManager.GetDetourInfo(method).Detours
				.Where(detour => detour.Entry.DeclaringType?.FullName == type && detour.Entry.Name == entry).ToArray();
			if (needed(mod) is { } condition && detours.Length == 1)
				(update ? UpdateGates : Gates).Add(new Gate(detours, condition));
			else
				Mod.Logger.Info($"{modName} changed, its {type}.{entry} is left alone");
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"{type}.{entry} is left alone", exception);
		}
	}

	/// <summary>A hook that calls the original and nothing else while <paramref name="needed" /> is false</summary>
	private void AddSkip(string modName, string type, string entry, Func<Mod, Func<bool>?> needed)
	{
		if (!ModLoader.TryGetMod(modName, out Mod mod))
			return;
		try
		{
			MethodInfo? hook = mod.Code.GetType(type)?.GetMethod(entry, All);
			MethodInfo? invoke = typeof(On_Main.orig_DrawInterface).GetMethod("Invoke");
			if (hook == null || invoke == null || needed(mod) is not { } condition ||
			    hook.GetParameters() is not [{ ParameterType: var origType }, _, _] || origType != typeof(On_Main.orig_DrawInterface))
			{
				Mod.Logger.Info($"{modName} changed, its {type}.{entry} is left alone");
				return;
			}
			Hooks.Add(new ILHook(hook, il =>
			{
				ILCursor cursor = new(il);
				ILLabel run = cursor.DefineLabel();
				cursor.EmitDelegate(condition);
				cursor.Emit(OpCodes.Brtrue, run);
				cursor.Emit(OpCodes.Ldarg_1);
				cursor.Emit(OpCodes.Ldarg_2);
				cursor.Emit(OpCodes.Ldarg_3);
				cursor.Emit(OpCodes.Callvirt, invoke);
				cursor.Emit(OpCodes.Ret);
				cursor.MarkLabel(run);
			}));
		}
		catch (Exception exception)
		{
			Mod.Logger.Warn($"{type}.{entry} is left alone", exception);
		}
	}

	/// <summary>Every frame, before the lighting of the tiles</summary>
	public override void ModifyTransformMatrix(ref SpriteViewMatrix transform)
	{
		// Also drawn while mods unload, on another thread: re-applying a detour tModLoader is removing broke its unloading.
		// Leaving the world already restored them all.
		if (!Main.gameMenu)
			Sync(Gates, false);
	}

	/// <summary>Every tick, before the NPCs</summary>
	public override void PreUpdateNPCs()
	{
		Sync(UpdateGates, false);
	}

	public override void OnWorldUnload()
	{
		Sync(Gates, true);
		Sync(UpdateGates, true);
	}

	public override void Unload()
	{
		// Not restored here: their mod may have unloaded them already, and they would point to its unloaded code
		Gates.Clear();
		UpdateGates.Clear();
		foreach (IDisposable hook in Hooks)
			hook.Dispose();
		Hooks.Clear();
	}

	private static void Sync(List<Gate> gates, bool restore)
	{
		foreach (Gate gate in gates)
		{
			bool wanted = restore || Needed(gate);
			foreach (DetourInfo detour in gate.Detours)
			{
				try
				{
					if (detour.IsApplied == wanted)
						continue;
					if (wanted)
					{
						detour.Apply();
						Forget(detour);
					}
					else
						detour.Undo();
				}
				catch (InvalidOperationException)
				{
					// The other mod unloaded it already
				}
			}
		}
	}

	private static readonly FieldInfo? AssemblyDetours = typeof(MonoModHooks).GetField("assemblyDetours", All);

	/// <summary>tModLoader lists a detour of a mod each time it is applied: the copy just added is taken off its list</summary>
	private static void Forget(DetourInfo detour)
	{
		if (AssemblyDetours?.GetValue(null) is not IDictionary lists || detour.Entry.DeclaringType?.Assembly is not { } assembly ||
		    lists[assembly] is not { } list || list.GetType().GetField("detours")?.GetValue(list) is not List<DetourInfo> detours)
			return;
		int last = detours.LastIndexOf(detour);
		if (detours.IndexOf(detour) != last)
			detours.RemoveAt(last);
	}

	private static bool Needed(Gate gate)
	{
		try
		{
			return gate.Needed();
		}
		catch (Exception)
		{
			return true;
		}
	}
}
