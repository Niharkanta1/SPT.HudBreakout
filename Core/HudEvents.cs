using System;
using EFT;
using UnityEngine;

namespace HudBreakout
{
    internal struct HitEvent
    {
        public float Damage;
        public EBodyPart Part;
        public bool Killed;
        public IntPtr Victim; // only an identity, never dereferenced
    }

    internal struct DamageTakenEvent
    {
        public float Damage;
        public EBodyPart Part;
        public Vector3 SourceDirection;
    }

    // Each one has a Themes/Minimal/Icons/kill_<type>.png icon and a killfeed.type.<type> text
    internal enum VictimType { Usec, Bear, Scav, Raider, BlackDivision, Boss, Guard, Cultist, Rogue }

    internal struct KillEvent
    {
        public string Name, Weapon, Tag;
        public VictimType Type;
        public EBodyPart Part;
        public float Distance;
        public int Level;
        public bool Headshot;
        public bool ByTeammate; // Fika co-op, someone else in the group made the kill
    }

    internal static class HudEvents
    {
        public static event Action<HitEvent> HitDealt;
        public static event Action<DamageTakenEvent> DamageTaken;
        public static event Action<KillEvent> Kill;

        public static void Raise(HitEvent hitEvent) => HitDealt?.Invoke(hitEvent);
        public static void Raise(DamageTakenEvent damageEvent) => DamageTaken?.Invoke(damageEvent);
        public static void Raise(KillEvent killEvent) => Kill?.Invoke(killEvent);
    }
}
