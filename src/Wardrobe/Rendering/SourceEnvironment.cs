using System;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class SourceEnvironment
{
	public string id;

	public string scene;

	public AuthoredLight lighting;

	public AuthoredPost post;
}
