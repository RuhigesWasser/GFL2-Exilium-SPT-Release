using System;
using EFT;
using Gfl2.Destroyer;

namespace Gfl2.ExiliumProgression.Client
{
    internal static class DemoFrame
    {
        internal const int Tier = 3;
        // R6 ApplyFrameToProfile at (tier - 1) / 5 = 0.4, without key bonuses.
        private const float Head = 61f, Chest = 179f, Stomach = 146f, Arm = 88f, Leg = 95f;

        internal static void Bind()
        {
            EchelonRuntime.ResolveRole = DemoRoles.Resolve;
            EchelonRuntime.FrameTier = m => Tier;
            EchelonRuntime.PrepareGrowthProfile = Apply;
        }

        private static float Scale(EchelonRole role) => role == EchelonRole.Defender ? 1.2f : 1f;

        internal static float MaxHealth(EchelonRole role) => role == EchelonRole.Unknown
            ? 440f : (Head + Chest + Stomach + 2f * (Arm + Leg)) * Scale(role);

        internal static float BladeDamage(bool stab) => stab ? 101f : 84f;

        private static void Apply(ProfileDescriptor descriptor, string dollId)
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
                    if (skill != null) skill.Progress = Tier * 1000f;
            if (descriptor.Health?.BodyParts == null) return;
            float scale = Scale(role);
            foreach (var part in descriptor.Health.BodyParts)
            {
                var hp = part.Value?.Health;
                if (hp == null) continue;
                float maximum;
                switch (part.Key)
                {
                    case EBodyPart.Head: maximum = Head; break;
                    case EBodyPart.Chest: maximum = Chest; break;
                    case EBodyPart.Stomach: maximum = Stomach; break;
                    case EBodyPart.LeftArm:
                    case EBodyPart.RightArm: maximum = Arm; break;
                    case EBodyPart.LeftLeg:
                    case EBodyPart.RightLeg: maximum = Leg; break;
                    default: continue;
                }
                hp.Current = hp.Maximum = maximum * scale;
            }
        }
    }
}
