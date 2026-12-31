using System;
using EFT;
using Gfl2.Destroyer;

namespace Gfl2.ExiliumProgression.Client
{
    internal static class DemoFrame
    {
        internal static int Tier { get; private set; } = 3;
        internal static int NormalizeTier(int value) => value == 5 ? 5 : 3;
        internal static void BeginRaid(int confirmedTier) => Tier = NormalizeTier(confirmedTier);
        internal static void ResetRaid() => Tier = 3;

        private static float Health(EBodyPart part, int tier)
        {
            switch (part)
            {
                case EBodyPart.Head: return tier == 5 ? 87f : 61f;
                case EBodyPart.Chest: return tier == 5 ? 273f : 179f;
                case EBodyPart.Stomach: return tier == 5 ? 222f : 146f;
                case EBodyPart.LeftArm:
                case EBodyPart.RightArm: return tier == 5 ? 116f : 88f;
                case EBodyPart.LeftLeg:
                case EBodyPart.RightLeg: return tier == 5 ? 125f : 95f;
                default: return 0f;
            }
        }

        internal static void Bind()
        {
            EchelonRuntime.ResolveRole = DemoRoles.Resolve;
            EchelonRuntime.FrameTier = EchelonRuntime.RoleTier =
                m => DemoRoles.Resolve(m) == EchelonRole.Unknown ? 1 : Tier;
            EchelonRuntime.PrepareGrowthProfile = Apply;
        }

        private static float Scale(EchelonRole role) => role == EchelonRole.Defender ? 1.2f : 1f;

        internal static float MaxHealth(EchelonRole role) => role == EchelonRole.Unknown
            ? 440f : (Health(EBodyPart.Head, Tier) + Health(EBodyPart.Chest, Tier) + Health(EBodyPart.Stomach, Tier)
                + 2f * (Health(EBodyPart.LeftArm, Tier) + Health(EBodyPart.LeftLeg, Tier))) * Scale(role);

        internal static float BladeDamage(bool stab) => Tier == 5 ? (stab ? 199f : 166f) : (stab ? 101f : 84f);

        // Profile preparation may finish after cancellation. Keep the requested rank local until deployment.
        internal static void PrepareProfile(ProfileDescriptor descriptor, string dollId, int confirmedTier)
        {
            var prepare = EchelonRuntime.PrepareGrowthProfile;
            if (prepare == Apply) ApplyAtTier(descriptor, dollId, NormalizeTier(confirmedTier));
            else prepare?.Invoke(descriptor, dollId);
        }

        private static void Apply(ProfileDescriptor descriptor, string dollId)
            => ApplyAtTier(descriptor, dollId, Tier);

        private static void ApplyAtTier(ProfileDescriptor descriptor, string dollId, int tier)
        {
            if (descriptor == null || string.IsNullOrEmpty(dollId)) return;
            // The member is registered only after the game constructs the profile.
            var parts = dollId.Split('.');
            string slug = parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase)
                ? parts[1] : parts[0];
            var role = EchelonRuntime.RoleOf(new EchelonMemberState { DollId = dollId, CharacterSlug = slug });
            if (role == EchelonRole.Unknown) return;
            if (descriptor.Skills?.Common != null)
                foreach (var skill in descriptor.Skills.Common)
                    if (skill != null) skill.Progress = tier * 1000f;
            if (descriptor.Health?.BodyParts == null) return;
            float scale = Scale(role);
            foreach (var part in descriptor.Health.BodyParts)
            {
                var hp = part.Value?.Health;
                if (hp == null) continue;
                float maximum = Health(part.Key, tier);
                if (maximum > 0f) hp.Current = hp.Maximum = maximum * scale;
            }
        }
    }
}
