using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gfl2.CharacterAppearance.Server
{
    // SPT 5.0 stores a grid position or a stack index in the same typed field.
    internal static class ItemPlacement
    {
        internal static ItemLocationOrIndex Wrap(ItemLocation position) => new(position);
        internal static ItemLocationOrIndex Wrap(int index) => new(index);
        internal static object? Unwrap(Item item) => item.Location?.Value;
    }
}
