using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.Ballistics;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace HudBreakout
{
    // Patches only raise HudEvents, all the UI work happens in HudRoot
    [HarmonyPatch(typeof(Player), nameof(Player.ApplyDamageInfo))]
    internal static class ApplyDamageInfoPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Player __instance, out bool __state)
        {
            __state = __instance.HealthController != null && __instance.HealthController.IsAlive;
        }

        [HarmonyPostfix]
        private static void Postfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, bool __state)
        {
            if (!__state) return;

            try
            {
                var player = HudRoot.MainPlayer;
                if (player == null) return;

                var attacker = damageInfo.Player?.iPlayer;

                if (__instance == player)
                {
                    // fall back to the bullet direction for self damage / unknown attackers
                    var fromOther = attacker != null && attacker.ProfileId != player.ProfileId;
                    HudEvents.Raise(new DamageTakenEvent
                    {
                        Damage = damageInfo.Damage,
                        Part = bodyPartType,
                        SourceDirection = fromOther ? attacker.Position - player.Position : -damageInfo.Direction
                    });
                }
                else RaiseHit(__instance, damageInfo, bodyPartType, __state);
            }
            catch (Exception ex)
            {
                HudBreakoutPlugin.LogSource.LogError("ApplyDamageInfo: " + ex);
            }
        }

        internal static void RaiseHit(Player victim, DamageInfo damageInfo, EBodyPart bodyPartType, bool wasAlive)
        {
            if (!wasAlive) return;

            var player = HudRoot.MainPlayer;
            var attacker = damageInfo.Player?.iPlayer;
            if (player == null || victim == player || attacker == null || attacker.ProfileId != player.ProfileId)
                return;

            HudEvents.Raise(new HitEvent
            {
                Damage = damageInfo.Damage,
                Part = bodyPartType,
                Killed = !victim.HealthController.IsAlive,
                Victim = victim.Pointer
            });
        }

        // For Fika clients: the server decides the death, so it arrives after the hit was already shown.
        // No damage, so it only turns the marker and the last damage number into a kill
        internal static void RaiseLateKill(Player victim, EBodyPart bodyPartType)
        {
            HudEvents.Raise(new HitEvent { Part = bodyPartType, Killed = true, Victim = victim.Pointer });
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.OnBeenKilledByAggressor))]
    internal static class KilledPatch
    {
        // Fika puts every human in this group, bots never get it
        private const string FikaGroup = "Fika";

        [HarmonyPostfix]
        private static void Postfix(Player __instance, IPlayer aggressor, DamageInfo damageInfo, EBodyPart bodyPart)
        {
            RaiseKill(__instance, aggressor, damageInfo, bodyPart);
        }

        internal static void RaiseKill(Player victim, IPlayer aggressor, DamageInfo damageInfo, EBodyPart bodyPart)
        {
            try
            {
                var player = HudRoot.MainPlayer;
                if (player == null || aggressor == null || victim == player) return;

                // teammates only count when they kill bots
                var byTeammate = aggressor.ProfileId != player.ProfileId;
                if (byTeammate && (aggressor.GroupId != FikaGroup || victim.GroupId == FikaGroup)) return;

                var info = victim.Profile.Info;
                HudEvents.Raise(new KillEvent
                {
                    Name = HudLocalization.Localized(victim.Profile.Nickname),
                    Weapon = HudLocalization.Localized(damageInfo.Weapon?.ShortName ?? ""),
                    Part = bodyPart,
                    Distance = Vector3.Distance(aggressor.Position, victim.Position),
                    Level = info.Level,
                    Headshot = bodyPart == EBodyPart.Head,
                    ByTeammate = byTeammate,
                    Tag = GetTag(victim),
                    Type = GetVictimType(info.Side, info.Settings.Role)
                });
            }
            catch (Exception ex)
            {
                HudBreakoutPlugin.LogSource.LogError("Kill: " + ex);
            }
        }

        private static string GetTag(Player victim)
        {
            var info = victim.Profile.Info;
            if (info.Settings.Role.ToString().StartsWith("boss", StringComparison.OrdinalIgnoreCase)) return "BOSS";
            if (!victim.IsAI) return "PMC";
            return info.Side == EPlayerSide.Savage ? "SCAV" : "PMC BOT";
        }

        private static VictimType GetVictimType(EPlayerSide side, WildSpawnType role)
        {
            // PMCs first: real players carry a leftover scav role
            if (side == EPlayerSide.Usec) return VictimType.Usec;
            if (side == EPlayerSide.Bear) return VictimType.Bear;

            switch (role)
            {
                case WildSpawnType.pmcUSEC: return VictimType.Usec;
                case WildSpawnType.pmcBEAR: return VictimType.Bear;
                case WildSpawnType.pmcBot: return VictimType.Raider;
                case WildSpawnType.exUsec:
                case WildSpawnType.exUsecFree: return VictimType.Rogue;
                // roles whose names don't match what they are
                case WildSpawnType.followerBigPipe:
                case WildSpawnType.followerBirdEye:
                case WildSpawnType.peacefullZryachiyEvent:
                case WildSpawnType.ravangeZryachiyEvent: return VictimType.Boss;
                case WildSpawnType.bossBoarSniper:
                case WildSpawnType.tagillaHelperAgro: return VictimType.Guard;
                case WildSpawnType.sectactPriestEvent: return VictimType.Cultist;
            }

            var name = role.ToString();
            // before boss/follower, bossBullyBlackDiv and friends are regular Black Division squads
            if (name.IndexOf("blackDiv", StringComparison.OrdinalIgnoreCase) >= 0) return VictimType.BlackDivision;
            if (name.StartsWith("boss", StringComparison.OrdinalIgnoreCase)) return VictimType.Boss;
            if (name.StartsWith("follower", StringComparison.OrdinalIgnoreCase)) return VictimType.Guard;
            if (name.StartsWith("sectant", StringComparison.OrdinalIgnoreCase)) return VictimType.Cultist;
            return VictimType.Scav;
        }
    }

    [HarmonyPatch]
    internal static class InventoryScreenPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return AccessTools.GetDeclaredMethods(typeof(InventoryScreen))
                .Where(m => m.Name == "Show" || m.Name == "Close");
        }

        [HarmonyPostfix]
        private static void Postfix(MethodBase __originalMethod)
        {
            HudRoot.SetInventoryOpen(__originalMethod.Name == "Show");
        }
    }

    // Optional: only patched when Fika is installed. Fika calls this once when the local player extracts
    [HarmonyPatch]
    internal static class FikaExtractPatch
    {
        internal const string FikaGuid = "com.fika.core";
        private static MethodBase _target;

        private static bool Prepare()
        {
            // TypeByName logs a warning when the type is missing, so only look it up with Fika loaded
            if (_target == null && IL2CPPChainloader.Instance.Plugins.Any(plugin => plugin.Key == FikaGuid))
                _target = AccessTools.Method(AccessTools.TypeByName("Fika.Core.Main.GameMode.CoopGame"), "Extract");
            return _target != null;
        }

        private static MethodBase TargetMethod() => _target;

        [HarmonyPostfix]
        private static void Postfix(Player player)
        {
            if (player != null && player == HudRoot.MainPlayer)
                HudRoot.SetExtracted();
        }
    }
}