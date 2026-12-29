using System.Collections.Generic;

namespace Gfl2.Destroyer
{
    public enum EchelonRole { Unknown, Medic, Defender, Vanguard, Sniper, Melee }
    public enum EchelonTarget { Squad, Vanguard, Specialist, Everyone, Defender, Medic }
    public enum EchelonLock { None, SniperOverwatch, GuardSniper }
    public enum EchelonSweepMode { None = 0, AroundPlayer = 1, AtPoint = 2 }

    public enum EchelonWheelActionKind
    {
        Regroup = 0,
        HoldPosition = 1,
        MoveToPoint = 2,
        PushAssault = 3,
        HoldFire = 4,
        ReturnFire = 5,
        WeaponsFree = 6,
        FocusOrSuppress = 7,
        BreachOrGrenade = 8,
        SmokeCover = 9,
        RequestMedic = 10,
        SniperOverwatch = 11,
        GuardSniper = 12,
        SweepAroundPlayer = 13,
        SweepAtPoint = 14,
        RequestSupply = 15,
        SniperPriorityZone = 16
    }

    public struct EchelonWheelAction
    {
        public readonly EchelonWheelActionKind Kind;
        public readonly string Label;

        public EchelonWheelAction(EchelonWheelActionKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }
    }

    public static class EchelonOrders
    {
        public static bool RescueThreat(float visibleThreatDistance, float shootableDistance) =>
            visibleThreatDistance <= 15f || shootableDistance <= 35f;

        // A longer bleedout never makes a live firing lane safe.
        public static int RescuePriority(EchelonRole role, EchelonLock seatLock, bool underFire,
            float visibleThreatDistance, float shootableDistance, bool patientExposed,
            bool combat, int standing, int assigned)
        {
            if (underFire || RescueThreat(visibleThreatDistance, shootableDistance) || patientExposed) return -1;
            if (combat && (standing <= 1 || assigned > 0 || seatLock == EchelonLock.SniperOverwatch)) return -1;
            if (seatLock == EchelonLock.SniperOverwatch) return 4;
            if (role == EchelonRole.Medic) return 0;
            if (role == EchelonRole.Defender) return 1;
            if (role == EchelonRole.Sniper) return 3;
            return 2;
        }

        public static float SniperRange(int tier, bool deployed)
        {
            if (!deployed) return 100f;
            return tier >= 6 ? 320f : tier <= 1 ? 200f : 200f + 25f * (tier - 1);
        }

        public static EchelonRole RoleFromProfile(string key)
        {
            switch (key)
            {
                case "bulwark": return EchelonRole.Defender;
                case "support_medic": return EchelonRole.Medic;
                case "vanguard_assault":
                case "firepower": return EchelonRole.Vanguard;
                case "sniper": return EchelonRole.Sniper;
                case "vanguard_melee": return EchelonRole.Melee;
                default: return EchelonRole.Unknown;
            }
        }

        public static bool AcceptsOrder(EchelonRole role, EchelonLock seatLock, EchelonTarget target, bool offensive, bool standalone)
        {
            if (target == EchelonTarget.Squad && seatLock != EchelonLock.None) return false;
            if (target == EchelonTarget.Medic && role != EchelonRole.Medic ||
                target == EchelonTarget.Defender && role != EchelonRole.Defender ||
                target == EchelonTarget.Vanguard && role != EchelonRole.Vanguard ||
                target == EchelonTarget.Specialist && role != EchelonRole.Sniper && role != EchelonRole.Melee)
                return false;
            if (!offensive) return true;
            if (role == EchelonRole.Medic || role == EchelonRole.Sniper) return false;
            if (role == EchelonRole.Melee) return target == EchelonTarget.Specialist || target == EchelonTarget.Everyone;
            return role != EchelonRole.Unknown || standalone;
        }

        public static List<EchelonWheelAction> BuildWheelActions(
            EchelonTarget target,
            EchelonRole singleRoleOverride,
            bool hasSniperInSquad,
            bool hasMeleeInSquad,
            bool hasActiveOverwatchSniper,
            bool standalone = false)
        {
            var list = new List<EchelonWheelAction>(12)
            {
                new EchelonWheelAction(EchelonWheelActionKind.Regroup, "跟随 / 集结"),
                new EchelonWheelAction(EchelonWheelActionKind.HoldPosition, "原地驻守"),
                new EchelonWheelAction(EchelonWheelActionKind.MoveToPoint, "定点驻守")
            };

            EchelonRole resolvedSingle = singleRoleOverride;
            if (resolvedSingle == EchelonRole.Unknown)
            {
                if (target == EchelonTarget.Medic) resolvedSingle = EchelonRole.Medic;
                else if (target == EchelonTarget.Defender) resolvedSingle = EchelonRole.Defender;
                else if (target == EchelonTarget.Vanguard) resolvedSingle = EchelonRole.Vanguard;
                else if (target == EchelonTarget.Specialist)
                {
                    if (hasSniperInSquad && !hasMeleeInSquad) resolvedSingle = EchelonRole.Sniper;
                    else if (hasMeleeInSquad && !hasSniperInSquad) resolvedSingle = EchelonRole.Melee;
                }
            }

            if (resolvedSingle == EchelonRole.Medic)
            {
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.RequestMedic, "呼叫急救"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SmokeCover, "拉烟掩护"));
            }
            else if (resolvedSingle == EchelonRole.Sniper)
            {
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SniperOverwatch, "指定架枪点"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SniperPriorityZone, "定点优先攻击"));
            }
            else if (resolvedSingle == EchelonRole.Melee)
            {
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.PushAssault, "突击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAroundPlayer, "周边清理"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAtPoint, "定点清理"));
            }
            else if (resolvedSingle == EchelonRole.Defender)
            {
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.PushAssault, "突击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.FocusOrSuppress, "集火 / 压制"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.BreachOrGrenade, "破门 / 投雷"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAroundPlayer, "周边清理"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAtPoint, "定点清理"));
                if (hasActiveOverwatchSniper)
                    list.Add(new EchelonWheelAction(EchelonWheelActionKind.GuardSniper, "护卫架枪队员"));
            }
            else if (resolvedSingle == EchelonRole.Vanguard)
            {
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.PushAssault, "突击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.FocusOrSuppress, "集火 / 压制"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.BreachOrGrenade, "破门 / 投雷"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAroundPlayer, "周边清理"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAtPoint, "定点清理"));
            }
            else if (target == EchelonTarget.Specialist)
            {
                // Mixed Sniper + Melee (or empty fallback)
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.PushAssault, "突击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SniperOverwatch, "指定架枪点"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SniperPriorityZone, "狙击优先攻击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAroundPlayer, "周边清理"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAtPoint, "定点清理"));
            }
            else
            {
                // Squad / Everyone (or standalone / Demo without class roles)
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.PushAssault, "突击"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.FocusOrSuppress, "集火 / 压制"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.BreachOrGrenade, "破门 / 投雷"));
                if (standalone)
                    list.Add(new EchelonWheelAction(EchelonWheelActionKind.SniperOverwatch, "指定架枪点"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAroundPlayer, "周边清理"));
                list.Add(new EchelonWheelAction(EchelonWheelActionKind.SweepAtPoint, "定点清理"));
            }

            list.Add(new EchelonWheelAction(EchelonWheelActionKind.RequestSupply, "呼叫补给"));
            list.Add(new EchelonWheelAction(EchelonWheelActionKind.HoldFire, "停火"));
            list.Add(new EchelonWheelAction(EchelonWheelActionKind.ReturnFire, "受击还击"));
            list.Add(new EchelonWheelAction(EchelonWheelActionKind.WeaponsFree, "自由开火"));
            return list;
        }
    }
}
