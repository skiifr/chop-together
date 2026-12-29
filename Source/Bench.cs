using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// Native workbench minigames use local-only puzzle objects. Relay only the
// visual poses. Draw meshes from this computer's installed recipe without
// instantiating any puzzles, listeners, quest targets or collectible items.
public partial class Plugin {
    sealed class PieceVisual {
        public Mesh mesh;
        public Material[] paint;
    }
    const int PieceLimit=64;
    Component assemblyRoot,localStation,otherStation;
    uint otherStationId;
    int otherStationAsset;
    int localJob,otherJob;
    bool benchStarted,benchSent,benchWarning,peerBench;
    float nextBench,benchUntil;
    readonly List<MeshRenderer> localParts=new List<MeshRenderer>();
    readonly Dictionary<int,PieceVisual> palette=new Dictionary<int,PieceVisual>();
    readonly PieceVisual[] shapes=new PieceVisual[PieceLimit];
    readonly Matrix4x4[] matrices=new Matrix4x4[PieceLimit];
    int visiblePieces;
    readonly Dictionary<Mesh,List<MeshRenderer>> tableMeshes=new Dictionary<Mesh,List<MeshRenderer>>();
    float nextTableScan;
    static bool Coincident(Matrix4x4 a,Matrix4x4 b){
        return BenchRules.SamePose((a.GetColumn(3)-b.GetColumn(3)).sqrMagnitude,
            (a.GetColumn(0)-b.GetColumn(0)).sqrMagnitude,(a.GetColumn(1)-b.GetColumn(1)).sqrMagnitude,
            (a.GetColumn(2)-b.GetColumn(2)).sqrMagnitude);
    }
    // A puzzle can contain the very same frame/desktop mesh as the
    // underlying native workbench. Draw only the additional moving pieces.
    void ScanTables(float now){
        nextTableScan=now+1;
        tableMeshes.Clear();
        int budget=32;
        foreach(var c in machines.Values){
            if(!c || (c.transform.position-remote).sqrMagnitude>144)continue;
            if(--budget<0)break;
            foreach(var part in c.GetComponentsInChildren<MeshRenderer>(false)){
                var filter=part.GetComponent<MeshFilter>();
                if(!filter || !filter.sharedMesh)continue;
                var mesh=filter.sharedMesh;
                if(!palette.ContainsKey(MeshKey(mesh)))continue;
                List<MeshRenderer> list;
                if(!tableMeshes.TryGetValue(mesh,out list))tableMeshes[mesh]=list=new List<MeshRenderer>();
                list.Add(part);
            }
        }
    }
    bool AlreadyDrawn(Mesh mesh,Matrix4x4 pose){
        List<MeshRenderer> list;
        if(tableMeshes.TryGetValue(mesh,out list))
            foreach(var part in list)
                if(part && part.enabled && part.gameObject.activeInHierarchy && !part.forceRenderingOff &&
                   Coincident(pose,part.localToWorldMatrix))return true;
        return false;
    }
    static void InstallBench(Assembly game,Harmony h){
        var t=game.GetType("WorldObjects.Minigame.MinigameCraftingObject",true);
        h.Patch(AccessTools.Method(t,"Setup"),postfix:new HarmonyMethod(typeof(Plugin),"BenchOpened"));
        var picker=game.GetType("UI.Minigame.UIMinigameCraftingSelectRecipe",true);
        foreach(string method in new[]{"SetupRecipeList","SetupRecipe","Update","<Awake>b__18_0"})
            h.Patch(AccessTools.Method(picker,method),transpiler:new HarmonyMethod(typeof(Plugin),"WorkshopCalls"));
    }
    void ResetBench(){
        assemblyRoot=localStation=otherStation=null;localJob=otherJob=visiblePieces=0;
        benchStarted=benchSent=benchWarning=peerBench=false;
        localParts.Clear();palette.Clear();tableMeshes.Clear();nextTableScan=0;Array.Clear(shapes,0,shapes.Length);
        nextBench=benchUntil=0;
    }
    void BenchError(Exception ex){
        if(!benchWarning)Logger.LogWarning("Bench preview: "+ex.GetBaseException().Message);
        benchWarning=true;
    }
    static void BenchOpened(Component __instance,Component __0,object __1){
        if(!self || !self.Playing)return;
        self.localParts.Clear();self.assemblyRoot=self.localStation=null;
        if(!__instance || !__0 || __1==null)return;
        try{
            self.assemblyRoot=__instance;self.localStation=__0;
            self.localJob=RecipeId(__1);self.nextBench=0;
            self.AddParts(__instance);
            foreach(Component child in (IEnumerable)Prop(Prop(__instance,"WorldObject"),"ChildWorldObjectsUnparented"))
                if(child)self.AddParts(child);
        }catch(Exception e){self.localParts.Clear();self.BenchError(e);}
    }
    // DrawMesh bypasses Unity's LODGroup selection. Never draw all detail
    // levels together. This filter also applies to legacy preview packets.
    static HashSet<Renderer> HiddenLevels(Component root){
        var keep=new HashSet<Renderer>();
        var skip=new HashSet<Renderer>();
        foreach(var group in root.GetComponentsInChildren<LODGroup>(true)){
            if(!group.enabled)continue;
            bool chosen=false;
            foreach(var level in group.GetLODs()){
                bool found=false;
                foreach(var renderer in level.renderers){
                    if(!renderer)continue;
                    (chosen?skip:keep).Add(renderer);found=true;
                }
                chosen|=found;
            }
        }
        skip.ExceptWith(keep);return skip;
    }
    void AddParts(Component root){
        var hiddenLevels=HiddenLevels(root);
        foreach(var mesh in root.GetComponentsInChildren<MeshRenderer>(true)){
            if(localParts.Count>=PieceLimit)break;
            if(hiddenLevels.Contains(mesh))continue;
            var filter=mesh.GetComponent<MeshFilter>();
            if(filter && filter.sharedMesh && !localParts.Contains(mesh))localParts.Add(mesh);
        }
    }
    static int MeshKey(Mesh mesh){
        unchecked{
            int key=mesh.vertexCount*397+mesh.subMeshCount;
            foreach(char c in mesh.name)key=key*31+c;
            return key;
        }
    }
    void LoadPalette(int id){
        otherJob=0;palette.Clear();
        var recipe=Call(assets,"GetRecipe",id);
        if(recipe==null)return;
        object data=Field(recipe,"minigameData");
        var prefab=data==null?null:Field(data,"minigameCraftingPrefab") as Component;
        if(!prefab)return;
        var hiddenLevels=HiddenLevels(prefab);
        foreach(var renderer in prefab.GetComponentsInChildren<MeshRenderer>(true)){
            if(hiddenLevels.Contains(renderer) || renderer.forceRenderingOff ||
               renderer.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)continue;
            var filter=renderer.GetComponent<MeshFilter>();
            if(!filter || !filter.sharedMesh)continue;
            var mesh=filter.sharedMesh;
            int key=MeshKey(mesh);
            if(palette.ContainsKey(key) && !renderer.enabled)continue;
            palette[key]=new PieceVisual{mesh=mesh,paint=renderer.sharedMaterials};
        }
        otherJob=id;
    }
    partial void ReadBench(BinaryReader r){
        try{
            long bytes=r.BaseStream.Length-r.BaseStream.Position;
            if(bytes==0){peerBench=true;return;}
            visiblePieces=0;
            if(!peerBench || !FreshPose || bytes<5)return;
            int job=r.ReadInt32(),count=r.ReadByte();
            if(!BenchRules.Frame(bytes,job,count,BuildingSync) || count==0)return;
            if(BuildingSync){
                otherStationId=r.ReadUInt32();otherStationAsset=r.ReadInt32();
                var station=Station(otherStationId,otherStationAsset);
                if(!station || !BenchRules.AtStation((station.transform.position-remote).sqrMagnitude) ||
                   StationRecipe(station,job)==null)return;
                if(station!=otherStation)nextTableScan=0;
                otherStation=station;
            }
            if(job!=otherJob){LoadPalette(job);nextTableScan=0;}
            if(Time.unscaledTime>=nextTableScan)ScanTables(Time.unscaledTime);
            for(int i=0;i<count;i++){
                int key=r.ReadInt32();var p=ReadPosition(r);var a=ReadPosition(r);var scale=ReadPosition(r);
                PieceVisual part;
                if(!BenchRules.Near((p-remote).sqrMagnitude,scale.sqrMagnitude) ||
                   (BuildingSync && !BenchRules.AtStation((p-otherStation.transform.position).sqrMagnitude)) ||
                   !palette.TryGetValue(key,out part))continue;
                var matrix=Matrix4x4.TRS(p,Quaternion.Euler(a),scale);
                if(AlreadyDrawn(part.mesh,matrix))continue;
                bool duplicate=false;
                for(int j=0;j<visiblePieces;j++){
                    if(shapes[j].mesh==part.mesh && Coincident(matrices[j],matrix)){duplicate=true;break;}
                }
                if(duplicate)continue;
                shapes[visiblePieces]=part;matrices[visiblePieces++]=matrix;
            }
            benchUntil=Time.unscaledTime+.8f;
        }catch(Exception e){visiblePieces=0;BenchError(e);}
    }
    void WriteBench(BinaryWriter w){
        w.Write(localJob);
        long at=w.BaseStream.Position;w.Write((byte)0);
        byte count=0;
        foreach(var part in localParts){
            if(!part || !part.enabled || !part.gameObject.activeInHierarchy || part.forceRenderingOff ||
               part.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)continue;
            var filter=part.GetComponent<MeshFilter>();
            if(!filter || !filter.sharedMesh)continue;
            var t=part.transform;
            if(count==0 && BuildingSync){w.Write(StationKey(localStation));w.Write(Model(localStation));}
            w.Write(MeshKey(filter.sharedMesh));WritePosition(w,t.position);
            WritePosition(w,t.eulerAngles);WritePosition(w,t.lossyScale);count++;
        }
        long end=w.BaseStream.Position;
        w.BaseStream.Position=at;w.Write(count);w.BaseStream.Position=end;
    }
    void BenchTick(float now){
        if(!Live)return;
        try{
            if(!benchStarted){Send(Op.Bench);benchStarted=true;}
            if(!peerBench)return;
            if(now>=nextBench){
                nextBench=now+.125f;
                if(assemblyRoot && assemblyRoot.gameObject.activeInHierarchy && localParts.Count>0 &&
                   localStation && OwnsStation(StationKey(localStation),localStation)){
                    Send(Op.Bench,WriteBench);benchSent=true;
                }else if(benchSent){
                    Send(Op.Bench,w=>{w.Write(0);w.Write((byte)0);});benchSent=false;
                }
            }
            if(visiblePieces==0 || now>benchUntil || !FreshPose || assemblyRoot && assemblyRoot.gameObject.activeInHierarchy)return;
            if(BuildingSync && (!otherStation || Station(otherStationId,otherStationAsset)!=otherStation ||
               !BenchRules.AtStation((otherStation.transform.position-remote).sqrMagnitude))){
                visiblePieces=0;return;
            }
            // Never submit puzzle geometry to UI, reflection, secondary or
            // offscreen preview cameras. Shadows would double the native bench.
            var camera=Camera.main;
            if(!camera)return;
            for(int i=0;i<visiblePieces;i++){
                var p=shapes[i];
                if(!p.mesh)continue;
                int n=Math.Min(8,Math.Min(p.mesh.subMeshCount,p.paint.Length));
                for(int j=0;j<n;j++)if(p.paint[j])
                    Graphics.DrawMesh(p.mesh,matrices[i],p.paint[j],0,camera,j,null,
                        UnityEngine.Rendering.ShadowCastingMode.Off,true);
            }
        }catch(Exception e){visiblePieces=0;BenchError(e);}
    }
}
