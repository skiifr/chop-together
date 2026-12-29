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
    Type trackerType,objectiveRowType;
    Component tracker,rowTemplate;
    float nextObjectiveCheck,nextObjectiveRefresh,nextTrackerSearch,cardDeadline;
    ObjectiveCard hostCard;
    byte[] previousCard;
    bool objectiveWarning;
    Collider playerBody;
    readonly HashSet<Component> guestZones=new HashSet<Component>();
    readonly List<Component> extraRows=new List<Component>();
    readonly List<Component> visibleRows=new List<Component>();
    readonly HashSet<GameObject> hiddenRows=new HashSet<GameObject>();
    Component titleTarget;
    string originalTitle;
    bool exposedTracker;

    partial void InstallStory(Assembly game,Harmony harmony);
    partial void StoryTick(float now);
    partial void ClearStory();
    void InstallObjectives(Assembly game,Harmony harmony){
        InstallStory(game,harmony);
        trackerType=game.GetType("UI.Mission.UICurrentMission",true);
        objectiveRowType=game.GetType("UI.Mission.UIMissionContent",true);
        var position=game.GetType("Service.Mission.MissionChecks.MissionCheck_PlayerPosition",true);
        harmony.Patch(AccessTools.Method(position,"Tick"),prefix:new HarmonyMethod(typeof(Plugin),"PositionTick"));
        harmony.Patch(AccessTools.Method(trackerType,"SetMission"),postfix:new HarmonyMethod(typeof(Plugin),"TrackerChanged"));
        foreach(string suffix in new[]{"ChangeInventory","ChangeInventoryWorth","SellInventoryContent"}){
            Type t=game.GetType("Service.Mission.MissionActions.MissionAction_"+suffix,true);
            harmony.Patch(AccessTools.Method(t,"Trigger"),prefix:new HarmonyMethod(typeof(Plugin),"LocalMissionEconomy"));
        }
    }
    static bool LocalMissionEconomy(){return !Guest;}
    void ObjectiveError(Exception e){
        if(!objectiveWarning){Logger.LogWarning("Mission tracker: "+e.GetBaseException().Message);objectiveWarning=true;}
    }
    static void TrackerChanged(Component __instance){
        if(!self)return;
        self.tracker=__instance;
        self.titleTarget=null;
        self.nextObjectiveCheck=0;
        self.exposedTracker=false;
    }

    // Test the same physical player collider at the last guest position. This
    // also works for floor triggers below the player's torso and rotated zones.
    bool InZone(Collider zone,Vector3 feet){
        if(!zone || !zone.enabled || !zone.gameObject.activeInHierarchy || !zone.isTrigger || !player)return false;
        if(!playerBody)playerBody=player.GetComponent<CapsuleCollider>() as Collider ?? player.GetComponent<Collider>();
        if(playerBody && (playerBody is CapsuleCollider || playerBody is BoxCollider || playerBody is SphereCollider)){
            Vector3 diff=feet-player.transform.position;
            var bounds=playerBody.bounds;
            bounds.center+=diff;
            if(playerBody.enabled && !bounds.Intersects(zone.bounds))return false;
            Vector3 normal;float depth;
            return Physics.ComputePenetration(playerBody,playerBody.transform.position+diff,playerBody.transform.rotation,
                zone,zone.transform.position,zone.transform.rotation,out normal,out depth);
        }
        if(!(zone is BoxCollider || zone is SphereCollider || zone is CapsuleCollider ||
            (zone is MeshCollider && ((MeshCollider)zone).convex)))return false;
        for(int i=0;i<3;i++){
            Vector3 point=feet+Vector3.up*(.08f+i*.65f);
            if(zone.bounds.Contains(point) && (zone.ClosestPoint(point)-point).sqrMagnitude<.000001f)return true;
        }
        return false;
    }
    // Runs before the game's check.Tick, including when another mission is
    // selected. Only reverse checks credited to a guest, never a host-only hit.
    static void PositionTick(Component __instance){
        if(!self || !self.Playing || !self.wire.Host || !self.player || Time.timeScale<=0)return;
        try{self.EvaluatePosition(__instance,self.Live && Time.unscaledTime-self.lastSeen<=.85f);}
        catch(Exception e){self.ObjectiveError(e);}
    }
    void EvaluatePosition(Component check,bool fresh){
        bool claimed=guestZones.Contains(check);
        if(!fresh && !claimed && !player)return;
        var zone=Field(check,"trigger") as Collider;
        bool stay=(bool)Field(check,"playerMustStayInTrigger");
        bool solved=(bool)Call(check,"IsSolved");
        if(!stay && solved)return;
        if(fresh && InZone(zone,remote)){
            if(!solved)Call(check,"SetIsSolved",true);
            if(stay)guestZones.Add(check);
        }else if(player && (!solved || claimed)){
            // Activation while already inside the zone can miss OnTriggerEnter.
            bool local=InZone(zone,player.transform.position);
            if(local && !solved)Call(check,"SetIsSolved",true);
            if(stay && claimed && !local && solved)Call(check,"SetIsSolved",false);
            guestZones.Remove(check);
        }
    }
    void ResetObjectives(){
        ClearStory();
        if(player)foreach(var check in guestZones.ToArray()){
            if(check)try{EvaluatePosition(check,false);}catch(Exception e){ObjectiveError(e);}
        }
        guestZones.Clear();playerBody=null;
        try{RestoreTracker();}catch(Exception e){ObjectiveError(e);}
        tracker=rowTemplate=null;hostCard=null;previousCard=null;
        nextTrackerSearch=nextObjectiveCheck=nextObjectiveRefresh=0;
        objectiveWarning=false;
    }
    bool FindTracker(float now){
        if(tracker && tracker.gameObject.activeInHierarchy)return true;
        if(now<nextTrackerSearch)return false;
        nextTrackerSearch=now+2;
        tracker=Object.FindObjectOfType(trackerType) as Component;
        return tracker;
    }
    static string TrackerText(Component tmp){return tmp?(string)Prop(tmp,"text"):"";}
    ObjectiveCard CaptureObjectives(){
        var card=new ObjectiveCard();
        var current=Field(tracker,"currentMission") as Component;
        if(!current)return card;
        card.Title=ObjectiveCard.Plain(TrackerText(Field(tracker,"missionName") as Component));
        var views=Field(tracker,"checkUIs") as IDictionary;
        var checks=Prop(current,"Checks") as Array;
        if(views==null || checks==null)return card;
        foreach(Component check in checks){
            if(!check || !views.Contains(check))continue;
            var view=views[check] as Component;
            if(!view)continue;
            string text=TrackerText(Field(view,"text") as Component);
            if(string.IsNullOrEmpty(text)){
                try{text=(string)Call(check,"GetLoca");}
                catch(Exception){text="";}
            }
            card.Add(text,(bool)Call(check,"IsSolved"));
        }
        return card;
    }
    void ObjectiveTick(float now){
        StoryTick(now);
        if(!Playing || now<nextObjectiveCheck)return;
        nextObjectiveCheck=now+.15f;
        byte[] data;
        try{
            if(!wire.Host && hostCard!=null && now>cardDeadline){
                RestoreTracker();hostCard=null;
            }
            if(!Live || !FindTracker(now))return;
            if(!wire.Host){
                if(hostCard!=null)PaintTracker(hostCard);
                return;
            }
            data=CaptureObjectives().Encode();
        }catch(Exception e){
            ObjectiveError(e);nextObjectiveCheck=now+2;return;
        }
        if(now<nextObjectiveRefresh && previousCard!=null && previousCard.SequenceEqual(data))return;
        previousCard=data;nextObjectiveRefresh=now+5;
        Send(Op.Objectives,w=>w.Write(data));
    }
    partial void ObjectivePacket(BinaryReader r){
        if(Playing && !wire.Host){hostCard=ObjectiveCard.Decode(r);cardDeadline=Time.unscaledTime+12;nextObjectiveCheck=0;}
    }

    // Reuse the game's own TMP label and UIMissionContent rows. A different
    // local mission can have fewer rows, so borrow the native row prefab only
    // for the shortfall. Never apply remote flags to guest mission save data.
    static string SafeText(string value){return value.Replace('<','‹').Replace('>','›');}
    static void MirrorText(Component label,string requested){
        if(!label)return;
        var local=TrackerText(label);
        if(local!=requested && ObjectiveCard.Plain(local)!=requested)Set(label,"text",SafeText(requested));
    }
    void PaintTracker(ObjectiveCard card){
        var current=Field(tracker,"currentMission") as Component;
        var title=Field(tracker,"missionName") as Component;
        if(title!=titleTarget){titleTarget=title;originalTitle=TrackerText(title);}
        if(!current && !exposedTracker && card.Title.Length>0){
            exposedTracker=true;Call(tracker,"EnableObjects",true);
        }
        if(exposedTracker && !current && card.Title.Length==0){
            exposedTracker=false;Call(tracker,"EnableObjects",false);
        }
        MirrorText(title,card.Title);
        var parent=Field(tracker,"checksContainer") as Transform;
        var views=Field(tracker,"checkUIs") as IDictionary;
        if(!parent || views==null)return;
        visibleRows.Clear();
        if(current)foreach(Component check in (Array)Prop(current,"Checks")){
            if(!check || !views.Contains(check))continue;
            var row=views[check] as Component;
            if(!row)continue;
            visibleRows.Add(row);
            if(!rowTemplate)rowTemplate=Call(check,"GetUIPrefab") as Component;
        }
        hiddenRows.RemoveWhere(x=>!x);
        extraRows.RemoveAll(x=>!x || x.transform.parent!=parent);
        int missing=Math.Max(0,card.Count-visibleRows.Count);
        if(missing>extraRows.Count && !rowTemplate){
            foreach(var obj in Resources.FindObjectsOfTypeAll(objectiveRowType)){
                var candidate=obj as Component;
                if(candidate && !candidate.gameObject.scene.IsValid()){rowTemplate=candidate;break;}
            }
        }
        while(extraRows.Count<missing && rowTemplate){
            var row=Object.Instantiate(rowTemplate.gameObject,parent,false).GetComponent(objectiveRowType);
            extraRows.Add(row);
        }
        foreach(var row in extraRows){
            row.transform.SetAsLastSibling();
            visibleRows.Add(row);
        }
        for(int i=0;i<visibleRows.Count;i++){
            var row=visibleRows[i];
            var go=row.gameObject;
            if(i>=card.Count){
                if(go.activeSelf){hiddenRows.Add(go);go.SetActive(false);}
                continue;
            }
            if(hiddenRows.Remove(go) || !go.activeSelf)go.SetActive(true);
            MirrorText(Field(row,"text") as Component,card.Text[i]);
            var toggle=Field(row,"isSolved");
            if((bool)Prop(toggle,"isOn")!=card.Solved[i])Call(toggle,"SetIsOnWithoutNotify",card.Solved[i]);
        }
    }
    void RestoreTracker(){
        foreach(var row in extraRows)if(row)Object.Destroy(row.gameObject);
        extraRows.Clear();visibleRows.Clear();
        foreach(var go in hiddenRows)if(go)go.SetActive(true);
        hiddenRows.Clear();
        if(titleTarget)Set(titleTarget,"text",originalTitle);
        titleTarget=null;
        if(exposedTracker && tracker)Call(tracker,"EnableObjects",false);
        exposedTracker=false;
        if(tracker && hostCard!=null){
            var views=Field(tracker,"checkUIs") as IDictionary;
            if(views!=null)foreach(Component check in views.Keys)if(check)Call(check,"UpdateUI");
        }
    }
}
