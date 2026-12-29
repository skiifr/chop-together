using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

public partial class Plugin {
    // Send only the host's current presentation. Text, voices and cameras
    // belong to the guest's own game. Mission effects remain host-only.
    struct DialogueView {
        public int asset,run;
        public ushort line,page;
        public bool choices;
        public void Write(BinaryWriter w){
            w.Write(asset);w.Write(run);w.Write(line);w.Write(page);w.Write(choices);
        }
    }
    Component hostDialogue,guestDialogue;
    int dialogueRun;
    DialogueView sentDialogue,shownDialogue;
    float nextDialoguePoll,refreshDialogue,dialogueUntil;
    bool presentingDialogue,dialogueWarning;
    Type dialogueType,dialogueAsset,dialogueData;
    MethodInfo openDialogue,closeDialogue;
    readonly Dictionary<int,Object> dialogueLibrary=new Dictionary<int,Object>();

    void InstallDialogue(Assembly game,Harmony harmony){
        dialogueType=game.GetType("UI.Dialogue.UIDialogue",true);
        dialogueAsset=game.GetType("ScriptableObjects.Dialogue",true);
        harmony.Patch(AccessTools.Method(dialogueType,"SetNewDialogue"),
            postfix:new HarmonyMethod(typeof(Plugin),"DialogueOpened"));
        harmony.Patch(AccessTools.Method(dialogueType,"OnClose"),
            postfix:new HarmonyMethod(typeof(Plugin),"DialogueClosed"));
        harmony.Patch(AccessTools.Method(dialogueType,"Update"),
            prefix:new HarmonyMethod(typeof(Plugin),"DialogueInput"));
        var service=game.GetType("Service.Mission.MissionServiceImpl",true);
        var start=service.GetMethods().Single(m=>m.Name=="StartMission" && m.GetParameters().Length==1);
        harmony.Patch(start,prefix:new HarmonyMethod(typeof(Plugin),"DialogueMission"));
    }
    // SetNewDialogue normally calls StartMission before showing its first
    // line. Never let a mirrored scene create another mission instance.
    static bool DialogueMission(){return !self || !self.presentingDialogue;}
    static bool DialogueInput(Component __instance){
        return !self || self.guestDialogue!=__instance;
    }
    static void DialogueOpened(Component __instance){
        if(!self)return;
        if(self.presentingDialogue){self.guestDialogue=__instance;return;}
        if(Guest)return;
        self.hostDialogue=__instance;
        self.dialogueRun=self.dialogueRun==int.MaxValue?1:self.dialogueRun+1;
        self.nextDialoguePoll=0;
    }
    static void DialogueClosed(Component __instance){
        if(!self)return;
        if(self.hostDialogue==__instance){self.hostDialogue=null;self.nextDialoguePoll=0;}
        if(self.guestDialogue==__instance){self.guestDialogue=null;self.shownDialogue=default(DialogueView);}
    }
    void DialogueError(Exception e){
        if(!dialogueWarning)Logger.LogWarning("Dialogue sync: "+e.GetBaseException().Message);
        dialogueWarning=true;
    }
    DialogueView HostView(){
        var ui=hostDialogue;
        if(!ui || !ui.gameObject.activeInHierarchy)return default(DialogueView);
        var asset=Field(ui,"currentDialogue") as Object;
        if(!asset)return default(DialogueView);
        return new DialogueView{
            asset=(int)Call(asset,"GetAssetID"),run=dialogueRun,
            line=checked((ushort)(int)Field(ui,"currentDialogueDataIndex")),
            page=checked((ushort)Math.Max(1,(int)Prop(Field(ui,"text"),"pageToDisplay"))),
            choices=((IList)Field(ui,"choiceObjects")).Count>0
        };
    }
    partial void DialogueTick(float now){
        if(!wire.Host){
            if(guestDialogue && now>dialogueUntil)CloseGuestDialogue();
            return;
        }
        if(snapshots==0 || now<nextDialoguePoll)return;
        nextDialoguePoll=now+.05f;
        if(!hostDialogue && sentDialogue.asset==0)return;
        DialogueView view;
        try{view=HostView();}catch(Exception e){DialogueError(e);return;}
        if(view.Equals(sentDialogue) && now<refreshDialogue)return;
        Send(Op.Dialogue,view.Write);
        sentDialogue=view;refreshDialogue=now+2;
    }
    void BindDialogue(){
        if(openDialogue!=null && closeDialogue!=null)return;
        dialogueData=dialogueType.GetNestedType("Data",BindingFlags.NonPublic|BindingFlags.Public);
        var methods=dialogueType.Assembly.GetType("Service.UI.IUIService",true).GetMethods()
            .Where(m=>m.GetGenericArguments().Length==2 && m.GetParameters().Length==1);
        openDialogue=methods.Single(m=>m.Name=="OpenUI").MakeGenericMethod(dialogueType,dialogueData);
        closeDialogue=methods.Single(m=>m.Name=="CloseUI").MakeGenericMethod(dialogueType,dialogueData);
    }
    Object LocalDialogue(int id){
        if(dialogueLibrary.Count==0){
            foreach(var asset in Resources.LoadAll("Dialogues",dialogueAsset)){
                int key=(int)Call(asset,"GetAssetID");
                dialogueLibrary[key]=dialogueLibrary.ContainsKey(key)?null:asset;
            }
        }
        Object result;
        if(!dialogueLibrary.TryGetValue(id,out result) || !result)
            throw new InvalidDataException("Unknown local dialogue "+id);
        return result;
    }
    void CloseGuestDialogue(){
        var ui=guestDialogue;
        if(!ui){guestDialogue=null;shownDialogue=default(DialogueView);return;}
        try{closeDialogue.Invoke(Field(ui,"uiService"),new object[]{ui});}
        catch(Exception e){DialogueError(e);}
        finally{guestDialogue=null;shownDialogue=default(DialogueView);}
    }
    // Display the host's choices without accepting an independent click.
    void ShowChoices(Component ui,object line,int index){
        var choices=Field(line,"choices") as IList;
        var buttons=(IList)Field(ui,"choiceObjects");
        if(choices==null || choices.Count==0 || buttons.Count!=0)return;
        var prefab=(Component)Field(ui,"choicePrefab");
        var parent=(Transform)Field(ui,"choiceContent");
        foreach(var option in choices){
            var row=Object.Instantiate(prefab,parent);
            buttons.Add(row);
            Call(row,"Setup",ui,option,index+1);
            var button=Field(row,"button");
            Call(Prop(button,"onClick"),"RemoveAllListeners");
            Set(button,"interactable",false);
        }
    }
    partial void DialoguePacket(BinaryReader r){
        if(!Guest || wire.Host || !receivedState || !player)return;
        var v=new DialogueView{asset=r.ReadInt32(),run=r.ReadInt32(),line=r.ReadUInt16(),
            page=r.ReadUInt16(),choices=r.ReadBoolean()};
        if(v.asset==0){CloseGuestDialogue();return;}
        dialogueUntil=Time.unscaledTime+6;
        if(guestDialogue && v.Equals(shownDialogue))return;
        try{
            BindDialogue();
            var asset=LocalDialogue(v.asset);
            var lines=(IList)Field(asset,"dialogueData");
            if(v.line>=lines.Count)throw new InvalidDataException("Dialogue line outside local script");
            presentingDialogue=true;
            bool opening=!guestDialogue || v.asset!=shownDialogue.asset || v.run!=shownDialogue.run;
            if(opening){
                var data=Activator.CreateInstance(dialogueData,new object[]{asset,true});
                guestDialogue=(Component)openDialogue.Invoke(Field(player,"uiService"),new[]{data});
                if(!guestDialogue || !ReferenceEquals(Field(guestDialogue,"currentDialogue"),asset))
                    throw new InvalidOperationException("Dialogue did not open");
            }
            if(opening?v.line!=0:v.line!=shownDialogue.line || (shownDialogue.choices && !v.choices))
                Call(guestDialogue,"SetDialogueData",(int)v.line);
            var text=Field(guestDialogue,"text");
            int pages=Math.Max(1,(int)Field(Prop(text,"textInfo"),"pageCount"));
            Set(text,"pageToDisplay",Math.Min((int)v.page,pages));
            if(v.choices)ShowChoices(guestDialogue,lines[v.line],v.line);
            shownDialogue=v;
        }catch(Exception e){DialogueError(e);CloseGuestDialogue();}
        finally{presentingDialogue=false;}
    }
    partial void ClearDialogue(){
        CloseGuestDialogue();
        sentDialogue=default(DialogueView);nextDialoguePoll=refreshDialogue=dialogueUntil=0;
        dialogueWarning=false;dialogueLibrary.Clear();
    }
}
