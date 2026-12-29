using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

public partial class Plugin {
    // Only these four audited native callbacks may be forwarded. The host
    // resolves the actual component, collider, mission and targets locally.
    Type startTrigger,destroyTrigger,spawnTrigger,dialogueTrigger,sceneMission;
    readonly Dictionary<Component,float> recentTrigger=new Dictionary<Component,float>();
    readonly List<Visit> visits=new List<Visit>();
    readonly List<Visit> pendingVisits=new List<Visit>();
    struct Visit { public Component root,action; public uint id; public float until; }
    Component invoking;
    string triggerNotice;
    float triggerNoticeUntil;
    void VisitNotice(string message,float now){
        triggerNotice=message;triggerNoticeUntil=now+5;
    }
    partial void InstallTriggerTypes(System.Reflection.Assembly game){
        startTrigger=game.GetType("WorldObjects.OnTrigger_StartMission",true);
        destroyTrigger=game.GetType("WorldObjects.OnTrigger_DestroyObject",true);
        spawnTrigger=game.GetType("WorldObjects.OnTrigger_SpawnObject",true);
        dialogueTrigger=game.GetType("WorldObjects.OnTrigger_ShowDialogue",true);
        sceneMission=game.GetType("Service.Mission.Mission",true);
    }
    partial void ClearTriggers(){
        visits.Clear();pendingVisits.Clear();recentTrigger.Clear();invoking=null;
        triggerNotice=null;triggerNoticeUntil=0;
    }
    partial void RemoveSceneMission(Component wo,ref bool handled){
        var m=wo.GetComponent(sceneMission);
        if(!m)return;
        handled=true;
        Call(m,"DeleteMission");
    }
    void MarkStoryOutput(GameObject prefab){
        if(prefab && !prefab.GetComponent(sceneMission) && !prefab.GetComponent(playerType))MarkProduct(prefab);
    }
    static void StoryProduct(object __instance){
        var p=self;
        if(!p || !p.recording || p.wire==null || !p.wire.Host || p.waiting.Count==0)return;
        try{
            if(__instance.GetType().Name=="MissionAction_SpawnRandomObject"){
                var prefabs=Field(__instance,"randomPrefabs") as GameObject[];
                if(prefabs!=null)foreach(var prefab in prefabs)p.MarkStoryOutput(prefab);
            }else p.MarkStoryOutput(Field(__instance,"prefab") as GameObject);
        }catch(Exception e){p.StoryError(e);}
    }
    static Component PlayerSensor(Component action){
        var sensor=Field(action,"trigger") as Behaviour;
        return sensor && sensor.isActiveAndEnabled && Convert.ToInt32(Field(sensor,"triggerObjectType"))==0?sensor:null;
    }
    bool WasVisited(Component action,float now){
        float until;
        return recentTrigger.TryGetValue(action,out until) && until>now;
    }
    void RecordVisit(Component action,float now){
        if(recentTrigger.Count>=64){
            var expired=new List<Component>();
            foreach(var x in recentTrigger)if(!x.Key || x.Value<=now)expired.Add(x.Key);
            foreach(var key in expired)recentTrigger.Remove(key);
        }
        if(recentTrigger.Count<128)recentTrigger[action]=now+2;
    }
    static bool SharedTrigger(Component __instance,GameObject __0){
        var p=self;
        if(!p || p.invoking==__instance)return true;
        if(!p.Playing && (Guest || p.abandonedLoad))return false;
        if(!p.peerStory || (!p.Playing && !p.loadingGuest))return true;
        if(!p.wire.Host && (p.replayingStory || p.replaying))return false;
        try{
            if(!__0 || !__0.GetComponentInParent(p.playerType) || !PlayerSensor(__instance))return p.wire.Host;
            float now=Time.unscaledTime;
            if(p.WasVisited(__instance,now))return false;
            if(p.wire.Host){p.RecordVisit(__instance,now);return true;}
            // Unity may only report Enter once, before state, story or the
            // first live pose. Keep component identity until all are ready.
            if(!p.CanRequest || !p.FollowingStory || !p.StoryCurrent(now)){
                foreach(var v in p.pendingVisits)if(v.action==__instance)return false;
                if(p.pendingVisits.Count<16)p.pendingVisits.Add(new Visit{
                    action=__instance,until=p.loadingGuest || !p.receivedState?0:now+10f
                });
                else p.VisitNotice("Trigger queue full · re-enter the area",now);
                return false;
            }
            p.RequestVisit(__instance,now);
        }catch(Exception e){p.StoryError(e);return p.wire!=null && p.wire.Host;}
        return false;
    }
    void RequestVisit(Component action,float now){
        var root=action.GetComponent(woType);
        uint id=root?NetworkId(root):0;
        Type type=action.GetType();
        if(id==0 || Lookup(id)!=root || destroying.Contains(root) || root.GetComponents(type).Length!=1){
            VisitNotice("Host must visit this trigger",now);return;
        }
        byte kind=(byte)(type==startTrigger?0:type==destroyTrigger?1:type==spawnTrigger?2:3);
        int asset=Model(root);
        RecordVisit(action,now);
        Request(Op.Trigger,w=>{w.Write(id);w.Write(asset);w.Write(kind);});
    }
    partial void FlushGuestVisits(float now){
        // Large checkpoint loads and the first paged state may take longer
        // than the retry window. Start that clock only after initial state.
        if(!receivedState)return;
        for(int i=0;i<pendingVisits.Count;){
            var v=pendingVisits[i];
            if(v.until==0){v.until=now+10f;pendingVisits[i]=v;}
            if(now<=v.until && v.action && v.action.gameObject.activeInHierarchy && !WasVisited(v.action,now)){
                if(!CanRequest || !FollowingStory || !StoryCurrent(now) || Time.timeScale<=0){i++;continue;}
                try{
                    var sensor=PlayerSensor(v.action);
                    if(sensor && player)foreach(var zone in sensor.GetComponents<Collider>()){
                        if(!InZone(zone,player.transform.position))continue;
                        RequestVisit(v.action,now);break;
                    }
                }catch(Exception e){StoryError(e);}
            }else if(now>v.until)VisitNotice("Trigger timed out · re-enter the area",now);
            pendingVisits.RemoveAt(i);
        }
    }
    partial void TriggerPacket(BinaryReader r){
        if(!StoryCurrent(Time.unscaledTime) || visits.Count>=16)return;
        uint id=r.ReadUInt32();int asset=r.ReadInt32();byte kind=r.ReadByte();
        var root=Lookup(id);
        if(!root || Model(root)!=asset || kind>3 || destroying.Contains(root) || root.GetComponent(playerType))return;
        var actions=root.GetComponents(kind==0?startTrigger:kind==1?destroyTrigger:kind==2?spawnTrigger:dialogueTrigger);
        if(actions.Length!=1 || WasVisited(actions[0],Time.unscaledTime))return;
        foreach(var v in visits)if(v.action==actions[0])return;
        visits.Add(new Visit{root=root,action=actions[0],id=id,until=Time.unscaledTime+.8f});
    }
    bool ValidTargets(Component action){
        if(action.GetType()==startTrigger){
            var service=Field(action,"missionService");var prefab=Field(action,"mission") as Component;
            if(service==null || !prefab)return false;
            var check=AccessTools.Method(service.GetType(),"IsAtLeastOneMissionActive",new[]{sceneMission});
            return !(bool)check.Invoke(service,new object[]{prefab});
        }
        if(action.GetType()==dialogueTrigger)return Field(action,"dialogue")!=null;
        if(action.GetType()==spawnTrigger){
            // The game falls back to the local player's position if missing.
            // Never place a remote result at the host's feet by accident.
            var prefab=Field(action,"prefab") as GameObject;
            return (Field(action,"targetPosition") as Transform) && prefab && prefab.GetComponent(woType) &&
                !prefab.GetComponent(playerType) && !prefab.GetComponent(sceneMission);
        }
        var targets=Field(action,"objectsToDestroy") as List<GameObject>;
        if(targets==null || targets.Count==0)return false;
        foreach(var target in targets){
            var wo=target?target.GetComponent(woType):null;
            if(!wo || wo.GetComponent(playerType) || wo.GetComponent(sceneMission) || destroying.Contains(wo) ||
                Lookup(NetworkId(wo))!=wo)return false;
        }
        return true;
    }
    partial void TriggerTick(float now){
        // Reliable trigger requests and unreliable poses travel separately.
        // Keep only a brief bounded window for a matching host-side overlap.
        for(int i=0;i<visits.Count;){
            var v=visits[i];
            try{
                if(now<=v.until && StoryCurrent(now) && v.root && v.action && v.action.gameObject.activeInHierarchy &&
                   Lookup(v.id)==v.root && !destroying.Contains(v.root) && !WasVisited(v.action,now)){
                    var sensor=PlayerSensor(v.action);
                    bool overlap=false;
                    if(sensor && Live && now-lastSeen<=.85f && Time.timeScale>0 && player)
                        foreach(var zone in sensor.GetComponents<Collider>())if(InZone(zone,remote)){overlap=true;break;}
                    if(!overlap){i++;continue;}
                    if(ValidTargets(v.action)){
                        RecordVisit(v.action,now);invoking=v.action;
                        // All four audited implementations ignore their GameObject argument.
                        Call(v.action,"TriggerEnter",player.gameObject);
                    }
                }
            }catch(Exception e){StoryError(e);}
            finally{invoking=null;}
            if(visits.Count>i)visits.RemoveAt(i);
        }
    }
}
