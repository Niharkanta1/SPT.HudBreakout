using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using HudBreakout;

namespace HudBreakout.FikaPatch
{
    [BepInPlugin("com.deadwolf.hudbreakout.fikapatch", "HudBreakout Fika Patch", PluginInfo.Version)]
    [BepInDependency("com.deadwolf.hudbreakout")]
    // Hooks verified against Fika.Core 3.0.0 (ObservedPlayer.ApplyShot/ApplyClientShot/OnBeenKilledByAggressor, CoopGame.Extract)
    [BepInDependency("com.fika.core", ">=3.0.0")]
    public sealed class FikaPatchPlugin : BasePlugin
    {
        public override void Load()
        {
            var harmony = new Harmony("com.deadwolf.hudbreakout.fikapatch");
            harmony.PatchAll(typeof(FikaPatchPlugin).Assembly);
        }
    }

    [HarmonyPatch]
    internal static class ObservedPlayerHitPatch
    {
        internal const string ObservedPlayerType = "Fika.Core.Main.Players.ObservedPlayer";
        private static MethodBase[] _targets;

        private static bool Prepare()
        {
            if (!IL2CPPChainloader.Instance.Plugins.Any(plugin => plugin.Key == "com.fika.core")) return false;

            var observedPlayer = AccessTools.TypeByName(ObservedPlayerType);
            if (observedPlayer == null)
            {
                HudBreakoutPlugin.LogSource.LogError("Fika patch could not find " + ObservedPlayerType + ".");
                return false;
            }

            _targets = AccessTools.GetDeclaredMethods(observedPlayer)
                .Where(method => method.Name == "ApplyShot" || method.Name == "ApplyClientShot")
                .ToArray();

            if (!_targets.Any(method => method.Name == "ApplyShot") ||
                !_targets.Any(method => method.Name == "ApplyClientShot"))
            {
                HudBreakoutPlugin.LogSource.LogError("Fika observed-player hit methods were not found.");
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
                HudBreakoutPlugin.LogSource.LogError("Fika observed-player hit: " + ex);
            }
        }
    }

    // On clients bots are ObservedPlayers, and Fika only calls the base game method for your own kills.
    // KilledPatch covers the kill feed for those, so here they only need the late kill marker.
    // Everything teammates and other bots killed goes to the kill feed from here
    [HarmonyPatch]
    internal static class ObservedPlayerKilledPatch
    {
        private static MethodBase _target;

        private static bool Prepare()
        {
            if (_target != null) return true;
            if (!IL2CPPChainloader.Instance.Plugins.Any(plugin => plugin.Key == "com.fika.core")) return false;

            var observedPlayer = AccessTools.TypeByName(ObservedPlayerHitPatch.ObservedPlayerType);
            if (observedPlayer != null)
                _target = AccessTools.DeclaredMethod(observedPlayer, nameof(Player.OnBeenKilledByAggressor));
            if (_target == null)
                HudBreakoutPlugin.LogSource.LogError("Fika observed-player kill method was not found.");
            return _target != null;
        }

        private static MethodBase TargetMethod() => _target;

        [HarmonyPostfix]
        private static void Postfix(Player __instance, IPlayer aggressor, DamageInfo damageInfo, EBodyPart bodyPart,
            EDamageType lethalDamageType)
        {
            if (aggressor == null) return;
            if (aggressor.IsYourPlayer)
            {
                // bleeding out later isn't a hit
                if (lethalDamageType == EDamageType.LightBleeding || lethalDamageType == EDamageType.HeavyBleeding) return;

                try
                {
                    ApplyDamageInfoPatch.RaiseLateKill(__instance, bodyPart);
                }
                catch (Exception ex)
                {
                    HudBreakoutPlugin.LogSource.LogError("Fika observed-player kill: " + ex);
                }
                return;
            }
            KilledPatch.RaiseKill(__instance, aggressor, damageInfo, bodyPart);
        }
    }
}
