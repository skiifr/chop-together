using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// This payload contains data only. A peer cannot select an action, method,
// check type, Unity path, save-data object or reward to execute.
internal sealed class StoryState {
    internal struct Check {
        internal ulong Id;
        internal bool Solved;
        internal int Count; // NoCount for checks without a counter, signed for inventory deltas.
    }
    internal sealed class Mission {
        internal uint World;
        internal int Asset;
        internal float[] Pose=new float[6];
        internal Check[] Checks;
        // The quest's own objects, for one that started after the guest's save.
        internal uint[] Parts=new uint[0];
        internal int[] Models=new int[0];
    }
    internal readonly List<Mission> Running=new List<Mission>();
    internal HashSet<int> Recipes,Items,Unlocked,Available;
    internal const int NoCount=int.MinValue;
    // A young world already runs over 100, most of them in the background.
    const int MaxBytes=500*1024,MaxMissions=512,MaxChecks=128,MaxParts=1024,MaxIds=4096;
    static void Require(bool valid){
        if(!valid)throw new InvalidDataException("Invalid story snapshot");
    }
    static bool ValidPose(float value){return Math.Abs(value)<=1000000f;}
    static void WriteSet(BinaryWriter w,HashSet<int> set){
        Require(set.Count<=MaxIds);
        w.Write((ushort)set.Count);
        foreach(int id in set.OrderBy(x=>x))w.Write(id);
    }
    static HashSet<int> ReadSet(BinaryReader r){
        var set=new HashSet<int>();
        int n=r.ReadUInt16();Require(n<=MaxIds);
        for(int i=0;i<n;i++)Require(set.Add(r.ReadInt32()));
        return set;
    }
    internal byte[] Encode(){
        using(var output=new MemoryStream())
        using(var w=new BinaryWriter(output)){
            Require(Running.Count<=MaxMissions);
            w.Write((ushort)Running.Count);
            var seen=new HashSet<uint>();
            foreach(var m in Running){
                Require(m.World!=0 && seen.Add(m.World) && m.Pose.Length==6 && m.Checks.Length<=MaxChecks);
                w.Write(m.World);w.Write(m.Asset);
                foreach(float value in m.Pose){Require(ValidPose(value));w.Write(value);}
                w.Write((ushort)m.Checks.Length);
                foreach(var c in m.Checks){
                    w.Write(c.Solved);w.Write(c.Count);w.Write(c.Id);
                }
                Require(m.Parts.Length<=MaxParts && m.Parts.Length==m.Models.Length);
                w.Write((ushort)m.Parts.Length);
                for(int i=0;i<m.Parts.Length;i++){w.Write(m.Parts[i]);w.Write(m.Models[i]);}
            }
            WriteSet(w,Recipes);WriteSet(w,Items);WriteSet(w,Unlocked);WriteSet(w,Available);
            Require(output.Length<=MaxBytes);
            return output.ToArray();
        }
    }
    internal static StoryState Read(BinaryReader r){
        var state=new StoryState();
        int n=r.ReadUInt16();Require(n<=MaxMissions);
        var seen=new HashSet<uint>();
        for(int i=0;i<n;i++){
            var m=new Mission{World=r.ReadUInt32(),Asset=r.ReadInt32()};
            Require(m.World!=0 && seen.Add(m.World));
            for(int k=0;k<6;k++)Require(ValidPose(m.Pose[k]=r.ReadSingle()));
            int length=r.ReadUInt16();Require(length<=MaxChecks);
            m.Checks=new Check[length];
            for(int j=0;j<length;j++){
                byte b=r.ReadByte();int count=r.ReadInt32();
                Require(b<=1);
                m.Checks[j]=new Check{Solved=b==1,Count=count,Id=r.ReadUInt64()};
            }
            length=r.ReadUInt16();Require(length<=MaxParts);
            m.Parts=new uint[length];m.Models=new int[length];
            for(int j=0;j<length;j++){m.Parts[j]=r.ReadUInt32();m.Models[j]=r.ReadInt32();}
            state.Running.Add(m);
        }
        state.Recipes=ReadSet(r);state.Items=ReadSet(r);state.Unlocked=ReadSet(r);state.Available=ReadSet(r);
        Require(r.BaseStream.Position==r.BaseStream.Length);
        return state;
    }

    // Game callbacks can change other entries, so enumerate a stable plan.
    internal static void Reconcile(HashSet<int> local,HashSet<int> target,Action<int,bool> apply){
        foreach(int id in local.Except(target).ToArray())apply(id,false);
        foreach(int id in target.Except(local).ToArray())apply(id,true);
    }
}
