using System;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;
namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        private Action frontAction;
        private string frontTitle,frontDetail,frontCommit;
        private void AskOnDesk(string title,string body,string apply,Action confirm)
        {
            if(frontAction!=null || confirm==null)return;
            frontTitle=title; frontDetail=body; frontCommit=apply; frontAction=confirm;
            RenderActiveModals();
        }
        private void CancelFrontPopup()
        {
            if(frontAction==null)return;
            frontAction=null;
            RenderActiveModals();
        }
        private void BuildFrontPopup()
        {
            var fog=Box(modalHost,"DeskScrim",0,0,LogicW,LogicH);
            Image(fog,"Dusk",0,0,LogicW,LogicH,C(3,8,15,197));
            HitButton(fog).onClick.AddListener(CancelFrontPopup);
            var pane=Box(modalHost,"DeskPrompt",317,293,574,296);
            pane.pivot=Vector2.one*.5f;
            pane.anchoredPosition=new Vector2(604,-441);
            activeModalDialogRect=pane;
            Surface(pane,"modal",0,0,574,296);
            Image(pane,"Shield",2,2,570,292,Color.clear,true);
            Mark(pane,"info",28,27,27,ConsoleAmber);
            ConsoleText(pane,"Title",frontTitle,67,22,474,38,21,ConsolePale);
            Image(pane,"Divide",32,74,510,1,BorderBright);
            V5Paragraph(pane,"Detail",frontDetail,34,93,502,115,16,ConsolePale,1.13f);
            ConsoleButton(pane,"Cancel","secondary",188,225,148,40,null,"取消",CancelFrontPopup,15);
            ConsoleButton(pane,"Confirm","recharge",350,221,188,48,"check",frontCommit,()=>{
                var pending=frontAction;
                CancelFrontPopup();
                pending?.Invoke();
            },16);
        }
    }
}
