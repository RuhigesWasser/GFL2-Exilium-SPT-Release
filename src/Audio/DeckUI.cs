using UnityEngine;

namespace Gfl2.ElmoAudio;

internal static class DeckUI
{
	internal static bool Play(Animator a, string state)
	{
		if (!a || !a.runtimeAnimatorController || !a.isActiveAndEnabled || !a.isInitialized)
		{
			return false;
		}
		int num = Animator.StringToHash(state);
		for (int i = 0; i < a.layerCount; i++)
		{
			int num2 = Animator.StringToHash(a.GetLayerName(i) + "." + state);
			if (a.HasState(i, num2))
			{
				a.Play(num2, i, 0f);
				return true;
			}
			if (a.HasState(i, num))
			{
				a.Play(num, i, 0f);
				return true;
			}
		}
		return false;
	}
}
