// Isolated offline tracker fixture. Do not compile with Unity assemblies or the mod.
using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
namespace UnityEngine {
    public class Object{
        public static implicit operator bool(Object o){return o!=null;}
        public static Object FindObjectOfType(Type t){return null;}
        public static GameObject Instantiate(GameObject go,Transform p,bool active){throw new Exception("unexpected fallback");}
        public static void Destroy(GameObject g){}
    }
    public static class Resources {public static Object[] FindObjectsOfTypeAll(Type t){return new Object[0];}}
    public class GameObject:Object{
        public bool activeSelf=true,activeInHierarchy=true;
        public GameObject scene{get{return this;}}
        public bool IsValid(){return true;}
        public void SetActive(bool active){activeSelf=active;}
        public Component GetComponent(Type t){return null;}
    }
    public class Component:Object{
        public GameObject gameObject=new GameObject();public Transform transform;
        public T GetComponent<T>()where T:Component{return null;}
    }
    public class Transform:Component{public Vector3 position;public int rotation;public Transform parent;public void SetAsLastSibling(){}}
    public struct Vector3{
        public float x;
        public static Vector3 up;
        public float sqrMagnitude{get{return x*x;}}
        public static Vector3 operator+(Vector3 a,Vector3 b){return new Vector3{x=a.x+b.x};}
        public static Vector3 operator-(Vector3 a,Vector3 b){return new Vector3{x=a.x-b.x};}
        public static Vector3 operator*(Vector3 a,float v){return new Vector3{x=a.x*v};}
    }
    public struct Bounds{
        public Vector3 center;
        public bool Contains(Vector3 point){return Math.Abs(point.x-center.x)<1;}
        public bool Intersects(Bounds other){return Contains(other.center);}
    }
    public class Collider:Component{
        public bool enabled=true,isTrigger=true;public Bounds bounds;
        public Vector3 ClosestPoint(Vector3 p){return p;}
    }
    public class BoxCollider:Collider{}
    public class SphereCollider:Collider{}
    public class CapsuleCollider:Collider{}
    public class MeshCollider:Collider{public bool convex;}
    public static class Time{public static float unscaledTime,timeScale=1;}
    public static class Physics{
        public static bool ComputePenetration(Collider body,Vector3 pos,int rot,Collider zone,Vector3 z,int zr,out Vector3 normal,out float depth){
            normal=pos;depth=0;return zone.bounds.Contains(pos);
        }
    }
}
public partial class Plugin:Component{
    enum Op{Objectives}
    class Wire{public bool Host=true;}
    class Check:Component{
        public Collider trigger=new BoxCollider{transform=new Transform()};
        public bool playerMustStayInTrigger=true,done;
        public bool IsSolved(){return done;}
        public void SetIsSolved(bool v){done=v;}
        public void UpdateUI(){}
    }
    class Mission:Component{public Component[] Checks{get;set;}}
    class Text:Component{public string text{get;set;}}
    class Toggle{public bool isOn{get;set;}public void SetIsOnWithoutNotify(bool v){isOn=v;}}
    class Row:Component{public Text text=new Text();public Toggle isSolved=new Toggle();}
    class Hud:Component{
        public Text missionName=new Text();
        public Mission currentMission=new Mission();
        public Transform checksContainer=new Transform();
        public IDictionary checkUIs=new Hashtable();
    }
    static Plugin self; bool Playing=true,receivedState=true,Live=true;static bool Guest=false;
    float lastSeen; Vector3 remote; Wire wire=new Wire();
    Component player=new Component{transform=new Transform()};
    static object Field(object o,string name){return AccessTools.Field(o.GetType(),name).GetValue(o);}
    static object Call(object o,string name,params object[] args){return AccessTools.Method(o.GetType(),name).Invoke(o,args);}
    static object Prop(object o,string name){return Call(o,"get_"+name);}
    static void Set(object o,string name,object v){Call(o,"set_"+name,v);}
    static class Logger {public static void LogWarning(string msg){throw new Exception(msg);}}
    partial void ObjectivePacket(BinaryReader r);
    byte[] cardBytes;int cards;
    void Send(Op op,Action<BinaryWriter> write){
        using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){write(w);cardBytes=m.ToArray();cards++;}
    }
    static void Assert(bool success,string msg){if(!success)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
    static void Main(){
        var p=self=new Plugin();
        var c=new Check();
        p.playerBody=new CapsuleCollider{transform=p.player.transform};
        p.player.transform.position.x=p.playerBody.bounds.center.x=10;
        PositionTick(c);Assert(c.done,"guest arrival satisfies stay check");
        c.done=false;PositionTick(c);Assert(c.done,"guest retains stay after host exits");
        p.remote.x=10;p.player.transform.position.x=p.playerBody.bounds.center.x=0;
        PositionTick(c);Assert(c.done,"host retains stay after guest exits");
        c.done=false;PositionTick(c);Assert(c.done,"host overlap reasserts a spuriously cleared stay");
        c.done=false;p.remote.x=0;p.player.transform.position.x=p.playerBody.bounds.center.x=10;
        PositionTick(c);p.remote.x=10;PositionTick(c);Assert(!c.done,"both leave clears stay");
        p.remote.x=0;PositionTick(c);Time.unscaledTime=1;PositionTick(c);Assert(!c.done,"expired guest clears stay");
        Time.unscaledTime=0;c.playerMustStayInTrigger=false;PositionTick(c);p.remote.x=10;PositionTick(c);
        Assert(c.done,"one-shot arrival remains complete");
        c.done=false;p.player.transform.position.x=p.playerBody.bounds.center.x=0;
        PositionTick(c);Assert(c.done,"host already inside newly activated one-shot zone");
        var hud=new Hud();p.tracker=hud;p.rowTemplate=new Row();hud.missionName.text="PC";
        var rows=new Row[4];var checks=new Check[4];
        for(int i=0;i<4;i++){
            rows[i]=new Row();rows[i].text.text="Goal "+i;
            checks[i]=new Check{done=i==2};hud.checkUIs[checks[i]]=rows[i];
        }
        hud.currentMission.Checks=checks;
        var data=p.CaptureObjectives().Encode();p.wire.Host=false;
        p.ObjectivePacket(new BinaryReader(new MemoryStream(data)));
        rows[1].text.text="wrong";checks[2].done=false;hud.missionName.text="local";p.ObjectiveTick(3);
        Assert(hud.missionName.text=="PC" && rows[1].text.text=="Goal 1" && rows[2].isSolved.isOn && !checks[2].done,"4 native rows and host toggles without local progression");
        p.ObjectiveTick(13);Assert(p.hostCard==null && hud.missionName.text=="local","expired card cleared");
        p.ResetObjectives();Assert(hud.missionName.text=="local","disconnect restores original title");
        // Leave and rejoin in the middle of a quest, on both PCs.
        var h=self=new Plugin();var live=new Hud();h.tracker=live;live.missionName.text="PC";
        for(int i=0;i<2;i++)live.checkUIs[checks[i]]=new Row{text=new Text{text="Step "+i}};
        live.currentMission.Checks=new[]{checks[0],checks[1]};
        checks[0].done=true;checks[1].done=false;
        h.ObjectiveTick(1);h.ObjectiveTick(1.2f);
        Assert(h.cards==1,"unchanged tracker is sent once");
        var stay=new Check();
        h.playerBody=new CapsuleCollider{transform=h.player.transform};
        h.player.transform.position.x=h.playerBody.bounds.center.x=10;
        Time.unscaledTime=h.lastSeen=20;PositionTick(stay);
        Assert(stay.done && h.guestZones.Contains(stay),"guest holds a stay marker");
        h.ResetObjectives();
        Assert(!stay.done && h.guestZones.Count==0,"leaving the session releases a marker only the guest held");
        // The last known position still lies inside. It must not count until
        // the returning guest sends a new one.
        h.lastSeen=-100;PositionTick(stay);
        Assert(!stay.done,"old position cannot hold the marker during a rejoin");
        h.lastSeen=20;PositionTick(stay);Assert(stay.done,"returning guest holds the marker again");
        h.tracker=live;h.ObjectiveTick(21);
        Assert(h.cards==2,"rejoin sends the unchanged tracker again at once");
        var g=self=new Plugin();g.wire.Host=false;var old=new Hud();g.tracker=old;old.missionName.text="Old quest";
        var oldRow=new Row{text=new Text{text="Old step"}};var oldCheck=new Check();
        old.checkUIs[oldCheck]=oldRow;old.currentMission.Checks=new[]{oldCheck};
        g.hostCard=new ObjectiveCard{Title="Earlier session"};g.cardDeadline=30;
        g.ResetObjectives();g.tracker=old;g.rowTemplate=new Row();g.ObjectiveTick(21);
        Assert(old.missionName.text=="Old quest" && oldRow.text.text=="Old step","card from the previous session never returns");
        live.currentMission.Checks=new[]{checks[1]};live.missionName.text="Next quest";
        self=h;h.ObjectiveTick(22);
        self=g;g.ObjectivePacket(new BinaryReader(new MemoryStream(h.cardBytes)));g.ObjectiveTick(22);
        Assert(old.missionName.text=="Next quest" && oldRow.text.text=="Step 1" && !oldRow.isSolved.isOn && !oldCheck.done,
            "a step finished while loading shows without completing the old local check");
    }
}
