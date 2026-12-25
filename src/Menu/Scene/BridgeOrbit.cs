using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // The room editor is an absolute-pointer UI except for the two places
    // where it consumes a right-button camera orbit. Let the editor decide
    // whether a panel, a confirmation or a text field blocks that gesture.
    internal static class BridgeOrbit
    {
        private static int _lookFrame=-2;
        private static Func<bool> _editorOrbiting;
        private static bool _resolvedEditor;

        internal static void Install(Harmony patch)
        {
            // IL2CPP does not support Harmony IL transpilers; ElmoFurnitureEditorUI exposes IsRightButtonOrbiting directly.
            TryBindEditorOrbit();
            return;
        }

        private static void TryBindEditorOrbit()
        {
            if(_resolvedEditor)return;
            foreach(var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t=asm.GetType("Gfl2HideoutExpansion.ElmoFurnitureEditorUI",false);
                if(t==null)continue;
                var getter=t.GetProperty("IsRightButtonOrbiting",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)?.GetGetMethod(true);
                if(getter!=null)
                    _editorOrbiting=(Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),getter);
                _resolvedEditor=true;
                return;
            }
        }

        private static IEnumerable<CodeInstruction> Observe(IEnumerable<CodeInstruction> source,MethodBase __originalMethod)
        {
            var code=source.ToList();
            var right=AccessTools.Method(typeof(Input),nameof(Input.GetMouseButton),new[]{typeof(int)});
            var mode=AccessTools.PropertySetter(typeof(Cursor),nameof(Cursor.lockState));
            var visible=AccessTools.PropertySetter(typeof(Cursor),nameof(Cursor.visible));
            // Keep the original branches and labels. If the editor's input
            // contract changes, do not redirect unrelated calls.
            int Single(MethodInfo api,OpCode value)
            {
                int result=-1;
                for(int i=1;i<code.Count;i++)
                    if(code[i-1].opcode==value && code[i].Calls(api))
                    {
                        if(result!=-1)return -1;
                        result=i;
                    }
                return result;
            }
            if(__originalMethod.Name=="LateUpdate")
            {
                int a=Single(mode,OpCodes.Ldc_I4_0);
                int b=Single(visible,OpCodes.Ldc_I4_1);
                if(a>=0 && b>a)
                {
                    code[a].operand=AccessTools.Method(typeof(BridgeOrbit),nameof(WriteMode));
                    code[b].operand=AccessTools.Method(typeof(BridgeOrbit),nameof(WriteVisible));
                }
            }
            else
            {
                int hit=Single(right,OpCodes.Ldc_I4_1);
                if(hit>=0)code[hit].operand=AccessTools.Method(typeof(BridgeOrbit),nameof(OrbitButton));
            }
            return code;
        }

        private static bool OrbitButton(int button)
        {
            bool down=Input.GetMouseButton(button);
            if(down && BridgeFocus.CanOrbit)_lookFrame=Time.frameCount;
            return down;
        }

        internal static bool Holding
        {
            get
            {
                if(!BridgeFocus.CanOrbit || !Input.GetMouseButton(1))return false;
                if(!_resolvedEditor)TryBindEditorOrbit();
                return _editorOrbiting!=null && _editorOrbiting();
            }
        }
        internal static void Reset()=>_lookFrame=-2;
        private static bool Turning=>_lookFrame==Time.frameCount && BridgeFocus.CanOrbit;
        private static void WriteMode(CursorLockMode value)
        {
            var desired=Turning?CursorLockMode.Locked:value;
            if(Cursor.lockState!=desired)Cursor.lockState=desired;
        }
        private static void WriteVisible(bool value)
        {
            bool show=value&&!Turning;
            if(Cursor.visible!=show)Cursor.visible=show;
        }
    }
}
