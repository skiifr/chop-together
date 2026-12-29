using System;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using TimberMotion;
using UnityEngine;

// Visuals only. No remote action can call a local gameplay method.
public partial class Plugin {
    Type motionMoveType,motionGroundType;
    Component motionActor,motionMove,motionGround,motionHand;
    long motionSession,motionRemote;
    int motionSeq,motionId;
    byte motionKind;
    float motionNext,motionUntil,motionFresh;
    bool motionEnabled;
    Snap motionSnap;
    Action<byte[],uint> readGesture;

    void InstallMotion(Assembly game,Harmony h){
        try {
            motionMoveType=game.GetType("WorldObjects.Player.Move",true);
            motionGroundType=game.GetType("WorldObjects.Player.GroundCheck",true);
            h.Patch(AccessTools.Method(itemType,"Use"),prefix:new HarmonyMethod(typeof(Plugin),"MotionTool"));
            h.Patch(AccessTools.Method(game.GetType("WorldObjects.Useables.Useable",true),"Use"),
                prefix:new HarmonyMethod(typeof(Plugin),"MotionReach"));
            readGesture=ReadGesture;
            motionEnabled=true;
        }catch(Exception e){StopMotion(e);}
    }
    static void MotionTool(Component __instance){
        var p=self;
        if(!p || !p.motionEnabled || !p.motionHand || !p.Live)return;
        try{
            if((Component)Field(p.motionHand,"item")!=__instance)return;
            string name=__instance.name;
            if(name.IndexOf("axe",StringComparison.OrdinalIgnoreCase)>=0 ||
               name.IndexOf("hatchet",StringComparison.OrdinalIgnoreCase)>=0){p.Gesture(1);return;}
            var actions=Field(__instance,"actions") as GameObject[];
            if(actions!=null)foreach(var obj in actions){
                if(!obj)continue;
                var effect=obj.GetComponent(p.toolType);
                if(effect && (int)Field(effect,"delta")<0){p.Gesture(1);return;}
            }
        }catch(Exception e){p.StopMotion(e);}
    }
    static void MotionReach(Component __instance,Component __0,ref RaycastHit __1){
        var p=self;
        if(!p || !p.motionEnabled || !p.Live || p.motionActor!=__0)return;
        try{
            if(__1.distance<=(float)Field(__instance,"maxDistance"))p.Gesture(2);
        }catch(Exception e){p.StopMotion(e);}
    }
    void Gesture(byte kind){
        motionKind=kind;motionId++;motionUntil=Time.unscaledTime+.32f;motionNext=0;
    }
    void ResetMotion(){
        motionActor=motionMove=motionGround=motionHand=null;
        motionSession=motionRemote=0;motionId=motionSeq=0;motionKind=0;
        motionUntil=motionNext=motionFresh=0;motionSnap=null;
    }
    void StopMotion(Exception e){
        motionEnabled=false;ResetMotion();
        Logger.LogWarning("Partner motion disabled. Using basic movement. "+e);
    }
    void ReadGesture(byte[] data,uint length){
        byte trigger;
        if(!motionSnap.Read(data,length,motionRemote,out trigger))return;
        motionFresh=Time.unscaledTime+.45f;
        if(worker!=null && trigger!=0)worker.Act(trigger);
    }
    void LateUpdate(){
        KeepGuestHolds();
        if(!motionEnabled || !Live || !player || steam==null)return;
        try{TickMotion();}catch(Exception e){StopMotion(e);}
    }
    void TickMotion(){
        if(motionSnap==null || motionSession!=link.Local || motionRemote!=link.Peer){
            ResetMotion();motionSession=link.Local;motionRemote=link.Peer;motionSnap=new Snap();
        }
        if(motionActor!=player){
            motionActor=player;motionMove=player.GetComponent(motionMoveType);
            motionGround=player.GetComponent(motionGroundType);motionHand=player.GetComponent(heldType);
        }
        float now=Time.unscaledTime;
        if(now>=motionNext){
            bool run=motionMove && (bool)Field(Field(motionMove,"currentInput"),"isRunning");
            bool air=motionGround && !(bool)Prop(motionGround,"IsGrounded");
            var data=Snap.Encode(motionSession,++motionSeq,motionId,now<motionUntil?motionKind:(byte)0,run,air);
            steam.MotionSend(data);
            motionNext=now+.05f;
        }
        steam.MotionRead(readGesture);
    }
}
