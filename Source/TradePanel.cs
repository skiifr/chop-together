using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

// On the Trade page the real pause buttons stay in their original hierarchy.
// Swap their UnityEvents, never clear listeners from the original event objects.
// Collect every snapshot before the first change. Roll back on a failed bind.
public partial class Plugin {
    sealed class TradeButton {
        internal Component button,label;
        readonly Plugin panel;
        object original,temporary;
        string text,fit;
        bool enabled,labelEnabled,interactable,hit,auto;
        Action command;
        internal TradeButton(Plugin owner,Component b){
            panel=owner;
            button=b;label=TextOf(b.gameObject);
            // TextOf also searches hidden descendants. Some skins keep a
            // second, inactive text object before the visible caption.
            if(!label.gameObject.activeInHierarchy){
                foreach(var child in b.gameObject.GetComponentsInChildren<Component>())
                    if(child && (Inherits(child.GetType(),"TMPro.TMP_Text") || Inherits(child.GetType(),"UnityEngine.UI.Text"))){
                        label=child;break;
                    }
            }
            if(!label.gameObject.activeInHierarchy)throw new InvalidOperationException("No visible pause caption");
            original=Prop(b,"onClick");
            temporary=Activator.CreateInstance(original.GetType());
            ((UnityEvent)temporary).AddListener(Click);
            text=(string)Prop(label,"text");
            enabled=(bool)Prop(b,"enabled");
            labelEnabled=(bool)Prop(label,"enabled");
            interactable=(bool)Prop(b,"interactable");
            hit=(bool)Prop(label,"raycastTarget");
            fit=Inherits(label.GetType(),"UnityEngine.UI.Text")?"resizeTextForBestFit":"enableAutoSizing";
            auto=(bool)Prop(label,fit);
        }
        void Click(){
            var run=command;
            if(run==null || !Application.isFocused || !button || !button.gameObject.activeInHierarchy ||
                !panel.menuOwner || !panel.menuOwner.gameObject.activeInHierarchy || panel.tradeButtons==null)return;
            // Navigation changes the meaning of sibling buttons, too. Ignore
            // further submissions from this layout until the next draw.
            foreach(var row in panel.tradeButtons)row.command=null;
            panel.menuRefresh=0;
            run();
        }
        internal void Bind(){
            Set(button,"onClick",temporary);
            if(!auto)Set(label,fit,true);
            if(!labelEnabled)Set(label,"enabled",true);
            if(!enabled)Set(button,"enabled",true);
        }
        internal void Draw(string title,Action run){
            command=run;
            if((string)Prop(label,"text")!=title)Set(label,"text",title);
            bool active=run!=null;
            if((bool)Prop(button,"interactable")!=active)Set(button,"interactable",active);
            SetHitTarget(label,active);
        }
        internal void Restore(){
            command=null;
            if(button){
                if(ReferenceEquals(Prop(button,"onClick"),temporary))Set(button,"onClick",original);
                Set(button,"interactable",interactable);
                if(!enabled)Set(button,"enabled",false);
            }
            if(label){
                if(!labelEnabled)Set(label,"enabled",false);
                if(!auto)Set(label,fit,false);
                SetHitTarget(label,hit);
                Set(label,"text",text);
            }
        }
    }
    List<TradeButton> tradeButtons;
    void RestoreTrade(){
        var rows=tradeButtons;tradeButtons=null;
        tradeBrowse=tradeQuantity=false;tradePage=0;
        if(rows==null)return;
        foreach(var r in rows)try{r.Restore();}
            catch(Exception e){Logger.LogWarning("Trade restore · "+e.GetBaseException().Message);}
    }
    void BindTrade(float now){
        var visible=new List<Component>();
        foreach(var name in new[]{"continueGame","load","save","options","unstuck","quit"}){
            var b=Field(menuOwner,name) as Component;
            if(b && b.gameObject.activeInHierarchy && !visible.Contains(b))visible.Add(b);
        }
        if(tradeButtons!=null && tradeButtons.Count==visible.Count){
            int i=0;
            foreach(var row in tradeButtons){
                if(row.button!=visible[i] || !row.label || !row.label.gameObject.activeInHierarchy)break;
                i++;
            }
            if(i==visible.Count)return;
        }
        RestoreTrade();RestoreSlot();
        if(visible.Count<4)throw new InvalidOperationException("Fewer than four visible pause buttons");
        var slots=visible.ConvertAll(b=>new TradeButton(this,b));
        tradeButtons=slots;
        foreach(var slot in slots)slot.Bind();
        tradeArmAt=now+.35f;
        try{Call(slots[0].button,"Select");}catch(Exception){}
        Logger.LogInfo("Trade bound to "+slots.Count+" native pause buttons");
    }
    void DrawTrade(float now){
        try{
            BindTrade(now);
            focusNext=false;
            int i=0;
            TradeOptions(now,tradeButtons.Count,(title,action)=>tradeButtons[i++].Draw(title,action));
            while(i<tradeButtons.Count)tradeButtons[i++].Draw("",null);
        }catch{
            RestoreTrade();
            throw;
        }
    }
}
