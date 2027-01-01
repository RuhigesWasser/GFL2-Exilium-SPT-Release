using System;
using EFT;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        public static Player TransitCommander => EchelonRaidManager.TransitCommander416();
        public static int ActiveTransitSeat(IPlayer player, Player commander)
        {
            if (commander == null || player == null || !player.IsAI ||
                !TryGetMember(player.ProfileId, out var member) ||
                member == null || member.Seat < 1 || member.Seat > 4 ||
                !ReferenceEquals(member.Player, player) || !ReferenceEquals(member.Commander, commander)) return 0;
            foreach (var active in ActiveMembers)
                if (ReferenceEquals(member, active)) return 1 << (member.Seat - 1);
            return 0;
        }
    }
}
