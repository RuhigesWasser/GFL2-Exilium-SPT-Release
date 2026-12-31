using System;

namespace Gfl2.Destroyer;

[Serializable]
public sealed class EchelonConfigFile
{
	public int Version = 3;
	public int DemoTier = 3;
        public bool RecoverLootFromDownedDolls = true;
        public bool EnableMutualRescue = true;
        public float DollBleedoutSeconds = 120f;
        public float CommanderBleedoutSeconds = 90f;
        public int MaxCommanderRevivesPerRaid = 3;
        public int MaxDollRevivesPerRaid = 3;


	public bool MasterEnabled = true;

	public bool YieldToMcsWhenActive = true;

	public EchelonSlotConfig[] Slots = new EchelonSlotConfig[4]
	{
		new EchelonSlotConfig(),
		new EchelonSlotConfig(),
		new EchelonSlotConfig(),
		new EchelonSlotConfig()
	};
}
