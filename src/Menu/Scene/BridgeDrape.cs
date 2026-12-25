using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The menu uses the standing rig. With no locomotion its long outerwear
        // can remain splayed in the bind pose. Settle only outward trailing chains,
        // preserving lengths and restoring the solver's pose before the next step.
        private sealed class HangingPanel
        {
            internal Transform Anchor;
            internal Transform Hem;
            internal Quaternion Unconstrained;
            internal bool Adjusted;
        }
        private readonly List<HangingPanel> _panels = new List<HangingPanel>();
        private GameObject _panelOwner;

        private void RestorePanelPose()
        {
            foreach(var panel in _panels)
            {
                if(panel.Adjusted && panel.Anchor!=null)
                    panel.Anchor.localRotation=panel.Unconstrained;
                panel.Adjusted=false;
            }
        }

        private void GatherHangingPanels(GameObject owner)
        {
            _panelOwner=owner;
            _panels.Clear();
            if (owner==null) return;
            var chains=new Dictionary<string,SortedDictionary<int,Transform>>();
            foreach(var renderer in owner.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                foreach(var bone in renderer.bones)
                {
                    if(bone==null) continue;
                    string key=bone.name;
                    if(key.IndexOf("PmxJacket_C",StringComparison.OrdinalIgnoreCase)<0)continue;
                    int row=key.LastIndexOf("_R",StringComparison.Ordinal);
                    if(row<=0 || !int.TryParse(key.Substring(row+2),out int i))continue;
                    key=key.Substring(0,row);
                    if(!chains.TryGetValue(key,out var group))
                        chains.Add(key,group=new SortedDictionary<int,Transform>());
                    group[i]=bone;
                }
            }
            foreach(var group in chains.Values)
            {
                if(group.Count<4)continue;
                Transform anchor=null,end=null;
                foreach(var b in group.Values)
                {
                    if(anchor==null && owner.transform.InverseTransformPoint(b.position).y<=1.08f)anchor=b;
                    end=b;
                }
                if(end!=null && anchor!=null && end!=anchor && end.IsChildOf(anchor))
                    _panels.Add(new HangingPanel{Anchor=anchor,Hem=end});
            }
            _log?.LogInfo("[Bridge] Standing outerwear panels: "+_panels.Count);
        }

        private void SettleHangingPanels()
        {
            var owner=_adjutantActor?.Root;
            if(!ReferenceEquals(_panelOwner,owner))GatherHangingPanels(owner);
            if(owner==null)return;
            Transform root=owner.transform;
            foreach(var panel in _panels)
            {
                if(panel.Anchor==null || panel.Hem==null)continue;
                Vector3 hi=root.InverseTransformPoint(panel.Anchor.position);
                Vector3 tip=root.InverseTransformPoint(panel.Hem.position);
                Vector3 span=tip-hi;
                if(span.y>-.16f || tip.z>-.14f) continue;
                float excess=Mathf.Max(0f,new Vector2(tip.x,tip.z).magnitude-.215f);
                if (excess<.003f)continue;
                float inward=Mathf.Min(.70f,1.25f*excess/Mathf.Max(.20f,new Vector2(tip.x,tip.z).magnitude));
                Vector3 target=new Vector3(tip.x*(1-inward*.96f),tip.y,tip.z*(1-inward))-hi;
                Vector3 axis=root.TransformDirection(span);
                Vector3 desired=root.TransformDirection(target);
                var delta=Quaternion.FromToRotation(axis,desired);
                panel.Unconstrained=panel.Anchor.localRotation;
                panel.Anchor.rotation=Quaternion.RotateTowards(Quaternion.identity,delta,42f)*panel.Anchor.rotation;
                panel.Adjusted=true;
            }
        }
    }
}
