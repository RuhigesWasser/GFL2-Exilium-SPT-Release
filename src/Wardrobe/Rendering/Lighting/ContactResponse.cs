using System.Runtime.CompilerServices;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering
{
    // This switch is shared by the material and the two receiver passes.
    // Excludes portrait renderers, hands, sensors and first-person body echoes.
    internal static class ContactResponse
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float Strength(SubjectEnvironment subject)
        {
            if(subject==null || subject.IsPortrait || !RaidWorldReady.IsBattleRaid ||
               !BattleLighting.ReadyForWorld)return 0f;
            if(subject.IsLocal && subject.OwnerPlayer!=null && subject.OwnerPlayer.FirstPersonPointOfView)return 0f;
            return RaidRelight.Unit(BattleLighting.Definition*1.25f);
        }

        // Avoid amplifying the vertical seam in the authored mirrored face map.
        // A high oblique key and its reflected partner should give equal weights.
        internal static float Lateral(float facing)
        {
            float f=Mathf.Abs(facing);
            return RaidRelight.Band(.10f,.38f,f)*(1f-RaidRelight.Band(.51f,.78f,f));
        }
    }
}
