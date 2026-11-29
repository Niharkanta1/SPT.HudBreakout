using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using HudBreakout;

namespace HudBreakout.FikaPatch
{
    [BepInPlugin("com.deadwolf.hudbreakout.fikapatch", "HudBreakout Fika Patch", PluginInfo.Version)]
    [BepInDependency("com.deadwolf.hudbreakout")]
    [BepInDependency("com.fika.core")]
    public sealed class FikaPatchPlugin : BaseUnityPlugin
    {
        private Harmony _harmony;

        private void Awake()
        {
            _harmony = new Harmony("com.deadwolf.hudbreakout.fikapatch");
            _harmony.PatchAll(typeof(FikaPatchPlugin).Assembly);
        }

        private void OnDestroy()
        {
            if (_harmony != null) _harmony.UnpatchSelf();
        }
    }

    [HarmonyPatch]
    internal static class ObservedPlayerHitPatch
    {
        private const string ObservedPlayerType = "Fika.Core.Main.Players.ObservedPlayer";
        private static MethodBase[] _targets;

        private static bool Prepare()
        {
            if (!Chainloader.PluginInfos.ContainsKey("com.fika.core")) return false;

            var observedPlayer = AccessTools.TypeByName(ObservedPlayerType);
            if (observedPlayer == null)
            {
                HudBreakoutPlugin.Log.LogError("Fika patch could not find " + ObservedPlayerType + ".");
                return false;
            }

            _targets = AccessTools.GetDeclaredMethods(observedPlayer)
                .Where(method => method.Name == "ApplyShot" || method.Name == "ApplyClientShot")
                .ToArray();

            if (!_targets.Any(method => method.Name == "ApplyShot") ||
                !_targets.Any(method => method.Name == "ApplyClientShot"))
            {
                HudBreakoutPlugin.Log.LogError("Fika observed-player hit methods were not found.");
                return false;
            }

            return true;
        }

        private static IEnumerable<MethodBase> TargetMethods() => _targets;

        [HarmonyPrefix]
        private static void Prefix(Player __instance, out bool __state)
        {
            __state = __instance.HealthController != null && __instance.HealthController.IsAlive;
        }

        [HarmonyPostfix]
        private static void Postfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, bool __state)
        {
            try
            {
                ApplyDamageInfoPatch.RaiseHit(__instance, damageInfo, bodyPartType, __state);
            }
            catch (Exception ex)
            {
                HudBreakoutPlugin.Log.LogError("Fika observed-player hit: " + ex);
            }
        }
    }
}
