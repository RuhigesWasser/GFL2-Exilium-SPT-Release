namespace Gfl2.Destroyer
{
    internal static class DemoRoles
    {
        internal static EchelonRole Resolve(EchelonMemberState member) => ResolveSlug(member?.CharacterSlug);

        internal static EchelonRole ResolveSlug(string slug) =>
            EchelonOrders.RoleFromProfile(DemoEscortRoster.Lookup(slug).TacticalClass);
    }
}
