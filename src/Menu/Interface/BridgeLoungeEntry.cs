using System;
using System.Collections;

namespace Gfl2.MainMenu
{
    public static partial class ElmoMainMenuApi
    {
        /// <summary>
        /// Call on the game thread inside the expansion's lounge transition,
        /// after EnsureLoungeLoaded succeeds and before TeleportPlayerSafely.
        /// True once for an explicit bridge to lounge trip. No profile state,
        /// spawn positions or normal drydock routes are changed here.
        /// </summary>
        public static bool TryConsumeLoungeEntry()
        {
            var scope=_step;
            if(scope==null||scope.Taken)return false;
            scope.Taken=true;
            return true;
        }

        // Never leave a global "next visit" flag across coroutine yields.
        // A cold load can take a while. Discarding a failed, cancelled or
        // unconsumed enumerator cannot affect a later ordinary visit.
        private sealed class LoungeStep { internal bool Taken; }
        [ThreadStatic]private static LoungeStep _step;
        internal static IEnumerator FromBridge(IEnumerator sequence)
        {
            if(sequence==null)yield break;
            var scope=new LoungeStep();
            try{
                for(;;){
                    bool moved;var outer=_step;
                    try{_step=scope;moved=sequence.MoveNext();}
                    finally{_step=outer;}
                    if(!moved)yield break;
                    yield return sequence.Current;
                }
            }finally{(sequence as IDisposable)?.Dispose();}
        }
    }
}
