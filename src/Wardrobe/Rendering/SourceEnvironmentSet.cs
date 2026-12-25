using System;
using Tarkov.CharacterRendering;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class SourceEnvironmentSet
{
	public float[] clock;

	public SourceEnvironment[] scenes;

	public EnvironmentSchedule schedule;
}
