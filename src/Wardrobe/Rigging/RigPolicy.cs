using System;

namespace Gfl2.Destroyer
{
#pragma warning disable 0649
    [Serializable] internal sealed class RigPolicy
    {
        public int version,sourceBoneCount;
        public string model,source,actorRoot;
        public float shoulderLeft,shoulderRight;
        public bool mascotMode;
        public bool hideAllWeapons;
        public bool wearTarkovGear;
        public bool headOnlyMode;
        public RigAlias[] aliases;
        [Serializable] internal sealed class RigAlias {public string role,bone;}
    }
#pragma warning restore 0649
}
