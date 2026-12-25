using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal static class IconRenderScope
    {
        internal static void Install(Harmony patches)
        {
            // EFT 1.3.5.1 refactored IconCreatorBase and inlined CaptureSpriteOfModel/GetTexture into native code.
            return;
        }

        private static void SaveActiveBefore(out RenderTexture __state)
        {
            __state = RenderTexture.active;
        }

        private static void RestoreActiveAfter(RenderTexture __state)
        {
            var current = RenderTexture.active;
            if (current != __state)
                RenderTexture.active = __state ? __state : null;
        }
    }
}
