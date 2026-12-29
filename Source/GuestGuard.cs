using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Patch the actual game actions. A controller or another UI calling the
// UnityEvent directly reaches these same handlers, even before our menu binds.
public partial class Plugin {
    readonly HashSet<Component> guardedButtons=new HashSet<Component>();

    void InstallGuestGuard(Harmony harmony){
        var pause=menuType.Assembly.GetType("UI.UIIngameMenu",true);
        var solo=new HarmonyMethod(typeof(Plugin),"NativeSoloAction");
        // Main menu: both New Game paths, Load (also loads a single slot
        // directly), the manual slot and the autosave.
        foreach(int i in new[]{0,1,2,3,4})
            harmony.Patch(AccessTools.Method(menuType,"<Awake>b__16_"+i),
                prefix:i==3?new HarmonyMethod(typeof(Plugin),"GuardManualLoad"):solo);
        // Pause: Save, Load, both slots and Save & Quit. Leave the quit
        // dialogue, Quit Without Saving, Cancel and Continue untouched.
        foreach(int i in new[]{1,2,3,4,8})
            harmony.Patch(AccessTools.Method(pause,"<Awake>b__19_"+i),prefix:solo);
    }
    static bool NativeSoloAction(){
        if(ReferenceEquals(self,null))return !guestOrphan;
        if(self.guestLock)return false;
        // Starting a solo game withdraws an earlier Join click. Pause menu
        // actions keep a remembered join, since saving and quitting leads to it.
        self.joinConsent=null;
        if(!self.inWorld)self.soloChosen=true;
        return true;
    }
    static bool GuardManualLoad(){
        if(NativeSoloAction())return true;
        var p=self;
        if(ReferenceEquals(p,null))return false;
        // Consume once, synchronously inside LoadGuest. The longer-lived
        // loadingGuest flag must never act as permission for another click.
        if(!p.authorizingGuestLoad)return false;
        p.authorizingGuestLoad=false;
        return p.loadingGuest && !p.loaded && !p.inWorld && p.matched && p.wire!=null &&
            !p.wire.Host && p.wire.Paired && p.checkpoint!=null && p.checkpoint.Done;
    }
    void DisableSaveButton(object owner,string field){
        var button=Field(owner,field) as Component;
        if(!button || !(bool)Prop(button,"interactable"))return;
        guardedButtons.Add(button);
        Set(button,"interactable",false);
    }
    void GuardPauseButtons(){
        if(!guestLock || !atPause || !menuOwner || tradeButtons!=null)return;
        foreach(string field in new[]{"load","save","loadSave0","loadAutosave"})
            DisableSaveButton(menuOwner,field);
        DisableSaveButton(Field(menuOwner,"saveAndQuit"),"saveAndQuit");
    }
    void ReleaseGuestGuard(){
        foreach(var button in guardedButtons){
            if(!button)continue;
            try{Set(button,"interactable",true);}
            catch(Exception e){Logger.LogWarning("Pause button restore · "+e.GetBaseException().Message);}
        }
        guardedButtons.Clear();
    }
}
