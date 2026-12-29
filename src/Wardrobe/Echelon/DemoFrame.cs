using EFT;
using Gfl2.ExiliumProgression.Client;

namespace Gfl2.Destroyer
{
    internal static class DemoFrame
    {
        internal static int Tier { get; private set; } = DemoEscortRoster.DefaultTier;
        private static float Head => 35f + 13f * (Tier - 1);
        private static float Chest => 85f + 47f * (Tier - 1);
        private static float Stomach => 70f + 38f * (Tier - 1);
        private static float Arm => 60f + 14f * (Tier - 1);
        private static float Leg => 65f + 15f * (Tier - 1);

        internal static void BeginRaid(int tier) => Tier = DemoEscortRoster.NormalizeTier(tier);
        internal static void ResetRaid() => Tier = DemoEscortRoster.DefaultTier;
        private static int TierOf(EchelonMemberState m) => DemoRoles.Resolve(m) == EchelonRole.Unknown ? 1 : Tier;

        internal static void Bind()
        {
            EchelonRuntime.ResolveRole = DemoRoles.Resolve;
            EchelonRuntime.FrameTier = TierOf;
            EchelonRuntime.RoleTier = TierOf;
            EchelonRuntime.PrepareGrowthProfile = Apply;
        }

        private static float Scale(EchelonRole role) => role == EchelonRole.Defender ? 1.2f : 1f;

        internal static float MaxHealth(EchelonRole role) => role == EchelonRole.Unknown
            ? 440f : (Head + Chest + Stomach + 2f * (Arm + Leg)) * Scale(role);

        internal static float BladeDamage(bool stab) => RoleCombatRules.BladeDamage(Tier, stab);

        private static void Apply(ProfileDescriptor descriptor, string dollId)
        {
            if (descriptor == null || string.IsNullOrEmpty(dollId)) return;
            // Registration happens after the profile is built. Resolve the same slug without constructing a member.
            var role = DemoRoles.ResolveSlug(EchelonRaidManager.ExtractSlug(dollId));
            if (role == EchelonRole.Unknown) return;

            var skills = descriptor.Skills?.Common;
            if (skills != null)
            {
                for (int i = 0; i < skills.Length; i++)
                {
                    var skill = skills[i];
                    if (skill != null) skill.Progress = Tier * 1000f;
                }
            }

            var parts = descriptor.Health?.BodyParts;
            if (parts == null) return;
            float scale = Scale(role);
            void SetHealth(EBodyPart part, float basis)
            {
                if (!parts.TryGetValue(part, out var entry)) return;
                var hp = entry?.Health;
                if (hp != null) hp.Current = hp.Maximum = basis * scale;
            }

            SetHealth(EBodyPart.Head, Head);
            SetHealth(EBodyPart.Chest, Chest);
            SetHealth(EBodyPart.Stomach, Stomach);
            SetHealth(EBodyPart.LeftArm, Arm);
            SetHealth(EBodyPart.RightArm, Arm);
            SetHealth(EBodyPart.LeftLeg, Leg);
            SetHealth(EBodyPart.RightLeg, Leg);
        }
    }
}
