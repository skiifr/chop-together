using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

// Only negotiated peers use the revision envelope. The existing Wire nonces
// bind both directions to this checkpoint, including after a reconnect.
public partial class Plugin {
    bool BuildingSync {get;set;}
    readonly BuildingLedger buildings=new BuildingLedger();
    ulong buildRevision,verifiedRevision,probeRevision;
    ulong repairBuckets;
    int repairCursor;
    float nextDigest,verifiedAt;
    StatePages pages;
    float retryPage;
    ulong? deferredDigest;
    bool buildMismatch;
    // A guest moves its held structure ahead of the host. Remember only drags
    // received by the host, in channel order with the replies they affect.
    struct GuestDrag { public float at; public bool released; }
    readonly Dictionary<uint,GuestDrag> guestDrags=new Dictionary<uint,GuestDrag>();
    float probeAt,inconclusiveAt;
    ulong probeDrags;
    bool buildPending;
    uint BuildingEpoch {
        get{
            ulong session=unchecked((ulong)(wire.Host?wire.Local:wire.Remote));
            return (uint)(session^(session>>32));
        }
    }
    // Ordered StateAck covers exactly the scene bytes preceding that state.
    SceneWindow sceneWindow;
    bool TrySceneFrame(Action<BinaryWriter> write){
        if(sceneWindow.Full)return false;
        if(pages!=null)throw new InvalidOperationException("Scene interrupted a paged state");
        ulong revision=checked(buildRevision+1);
        byte[] bytes=BuildingSync?wire.Write(Op.BuildFrame,w=>{
            w.Write(revision);w.Write((byte)Op.Scene);write(w);
        }):wire.Write(Op.Scene,write);
        if(!sceneWindow.TrySend(bytes,steam.TryWorldSend))return false;
        if(BuildingSync)buildRevision=revision;
        return true;
    }
    void ResetBuildingSync(){
        sceneWindow=new SceneWindow();
        BuildingSync=buildMismatch=buildPending=false;
        buildRevision=verifiedRevision=probeRevision=repairBuckets=0;
        pages=null;deferredDigest=null;probeDrags=0;
        repairCursor=0;retryPage=nextDigest=verifiedAt=probeAt=inconclusiveAt=0;buildings.Clear();guestDrags.Clear();
    }
    void Send(Op op,Action<BinaryWriter> write=null){
        if(BuildingSync && wire.Host && BuildingLedger.Frame(op)){
            if(pages!=null)throw new InvalidOperationException("Building frame interrupted a paged state");
            ulong revision=checked(buildRevision+1);
            steam.WorldSend(wire.Write(Op.BuildFrame,w=>{
                w.Write(revision);w.Write((byte)op);write(w);
            }));
            buildRevision=revision;
        }else steam.WorldSend(wire.Write(op,write));
    }
    void SendState(float now){
        sceneWindow.MarkState();
        var snapshot=new StatePages(checked(buildRevision+1));
        snapshot.Capture(WriteState);
        if(snapshot.Length<=StatePages.InlineLimit){Send(Op.State,snapshot.WriteInline);return;}
        if(!BuildingSync)throw new InvalidDataException("Paged state requires building sync");
        pages=snapshot;retryPage=now;
        PumpStatePages(now);
    }
    // Hold subsequent scene/site revisions behind this state, retaining the
    // digest of the same tick even when the host changes during transmission.
    partial void ScenePressure(ref bool busy);
    bool PumpStatePages(float now){
        if(pages==null)return false;
        bool busy=false;
        ScenePressure(ref busy);
        if(now<retryPage)return true;
        for(int i=0;i<2 && pages.CanSend;i++){
            if(!pages.TryQueue(wire,steam.TryWorldSend)){retryPage=now+.1f;return true;}
        }
        if(!pages.Complete)return true;
        buildRevision=pages.Revision;
        pages=null;
        if(deferredDigest.HasValue){SendDigest(deferredDigest.Value);deferredDigest=null;}
        // A slow full transfer must not immediately trigger another full
        // transfer at the expense of deltas. Preserve explicit repair requests.
        if(fullAt>0 && now>=fullAt)fullAt=now+2;
        return false;
    }
    bool HandleStatePage(Op op,BinaryReader r){
        if(op==Op.StatePageAck){
            if(wire.Host && pages!=null && pages.Confirm(r.ReadUInt64(),r.ReadInt32()))
                lastProgress=lastWorld;
            return true;
        }
        if(op!=Op.StatePage){
            if(pages==null)return false;
            if(wire.Host)return op==Op.StateAck; // A premature ACK cannot release the barrier.
            if(op==Op.BuildFrame || op==Op.BuildDigest || BuildingLedger.Frame(op))
                throw new InvalidDataException("Interrupted paged state");
            return false;
        }
        if(wire.Host || !BuildingSync)throw new InvalidDataException("Unexpected paged state");
        if(pages==null)pages=new StatePages(checked(buildRevision+1));
        pages.Receive(r);
        lastProgress=lastWorld;
        if(!pages.Complete){
            Send(Op.StatePageAck,w=>{w.Write(pages.Revision);w.Write(pages.Offset);});
            return true;
        }
        using(var body=pages.Open())ApplyHostFrame(Op.State,body);
        buildRevision=pages.Revision;
        pages=null;
        return true;
    }
    // ReadState applies native mutations as it goes. Preflight all records
    // before committing either an inline or a reassembled state.
    void ValidateState(BinaryReader r){
        long start=r.BaseStream.Position;
        bool split=r.ReadBoolean();int epoch=r.ReadInt32();
        if(DeltaEnabled && stateEpoch.HasValue &&
            (epoch<stateEpoch.Value || (epoch==stateEpoch.Value && split!=splitBags)))
            throw new InvalidDataException("Invalid inventory epoch");
        if(r.ReadByte()%2!=0)ReadOffer(r);
        var seen=new HashSet<long>();
        int n=Rules.Count(r,16384);
        for(int i=0;i<n;i++){
            long key=r.ReadInt64();int asset=r.ReadInt32(),token=r.ReadInt32();
            if(!seen.Add(key) || token==0)throw new InvalidDataException("Invalid inventory record");
            bool patch;
            var items=ReadStacks(r,DeltaEnabled,out patch);
            Bin b;
            if(patch && epoch==stateEpoch && bins.TryGetValue(key,out b) && b.Asset==asset &&
               b.Token==token && b.BaselineToken==token && b.Baseline!=null)
                MergeStacks(b.Baseline,items);
        }
        seen.Clear();
        n=Rules.Count(r,4096);
        for(int i=0;i<n;i++){
            if(!seen.Add(r.ReadUInt32()))throw new InvalidDataException("Duplicate machine");
            r.ReadInt32();r.ReadInt32();r.ReadSingle();r.ReadBoolean();
            if(!r.ReadBoolean())continue;
            int index=r.ReadInt32(),count=Rules.Count(r,512);
            if(index < -1 || index>=count)throw new InvalidDataException("Queue index");
            for(int j=0;j<count;j++)new Entry(r);
        }
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing state bytes");
        r.BaseStream.Position=start;
    }
    ulong AppliedBuildings(){
        buildings.Clear();
        AddSceneHashes(buildings);
        AddSiteHashes(buildings);
        AddMachineHashes(buildings);
        // Positive keys identify world storage. Never include personal bags,
        // local-only equipment, transport tokens or native instance references.
        foreach(var pair in bins){
            var bin=pair.Value;
            if(pair.Key<=0 || !bin.Owner || Despawning(bin.Owner))continue;
            object bag=Field(bin.Owner,"inventory");
            if(bag==null)continue;
            foreach(DictionaryEntry stack in (IDictionary)Call(bag,"GetContent")){
                int amount=(int)Field(stack.Value,"amount");
                if(amount==0)continue;
                ulong value=BuildingLedger.Mix(BuildingLedger.Mix(0,(int)stack.Key),amount);
                buildings.Add((uint)pair.Key,bin.Asset,-3,value);
            }
            buildings.Add((uint)pair.Key,bin.Asset,-4,0);
        }
        return buildings.Digest();
    }
    bool ProbeDue(float now){return BuildingSync && now>=nextDigest && repairBuckets==0;}
    // Publish exact poses of moved structures ahead of the state and digest.
    partial void PrepareProbe(float now);
    partial void HoldingRoot(ref bool holding);
    partial void SceneRoom(ref int frames);
    partial void SceneRoom(ref int frames){frames=sceneWindow.Frames;}
    partial void GuestDragged(uint id,bool released);
    // Refused drags count too. The guest keeps holding the object locally,
    // whatever the host decided, so its pose still differs on purpose.
    partial void GuestDragged(uint id,bool released){
        guestDrags[id]=new GuestDrag{at=UnityEngine.Time.unscaledTime,released=released};
    }
    // Releases before this digest are settled. Expire a hold whose guest
    // stopped sending. Also keeps the table at the few recent drags.
    void PruneDrags(float now){
        probeDrags=0;
        if(guestDrags.Count==0)return;
        var done=new List<uint>();
        foreach(var pair in guestDrags)if(pair.Value.released || now-pair.Value.at>=1f)done.Add(pair.Key);
        foreach(uint id in done)guestDrags.Remove(id);
        foreach(uint id in guestDrags.Keys)probeDrags|=1UL<<(int)(id%64);
    }
    // A hold active when the digest was captured, or a drag received since,
    // makes that structure's bucket inconclusive. Other buckets still count.
    ulong DraggedBuckets(){
        ulong mask=probeDrags;
        foreach(var pair in guestDrags)
            if(pair.Value.at>probeAt)mask|=1UL<<(int)(pair.Key%64);
        return mask;
    }
    // Emit a barrier after a State on the same reliable channel. The guest
    // compares before dispatching any later frame. StateAck remains flow
    // control only. Only a matching BuildReply can advance verifiedRevision.
    void ProbeBuildings(float now){
        if(!ProbeDue(now))return;
        bool busy=false;
        ScenePressure(ref busy);
        if(busy)return;
        nextDigest=now+2;probeAt=now;PruneDrags(now);
        ulong digest=AppliedBuildings();
        if(pages!=null){probeRevision=0;deferredDigest=digest;return;}
        SendDigest(digest);
    }
    void SendDigest(ulong digest){
        probeRevision=buildRevision;
        Send(Op.BuildDigest,w=>{
            w.Write(BuildingEpoch);w.Write(probeRevision);w.Write(buildings.Count);w.Write(digest);
        });
    }
    void ReadBuildingDigest(BinaryReader r){
        uint epoch=r.ReadUInt32();ulong rev=r.ReadUInt64();
        int count=r.ReadInt32();ulong digest=r.ReadUInt64();
        if(epoch!=BuildingEpoch || rev!=buildRevision || rev==0 || rev<=verifiedRevision)return;
        ulong local=AppliedBuildings();
        byte result=(byte)(digest!=local || count!=buildings.Count?1:skips!=0?2:0);
        bool holding=false;
        if(result==1)HoldingRoot(ref holding);
        // Always send the buckets. The host decides which are inconclusive.
        if(holding)buildPending=true;else SetBuildingStatus(rev,result);
        Send(Op.BuildReply,w=>{
            w.Write(epoch);w.Write(rev);w.Write(result);
            if(result==1)foreach(ulong bucket in buildings.Buckets)w.Write(bucket);
        });
    }
    void SetBuildingStatus(ulong rev,byte result){
        buildPending=false;
        if(result==0){verifiedRevision=rev;verifiedAt=UnityEngine.Time.unscaledTime;}
        if(buildMismatch!=(result!=0)){
            buildMismatch=result!=0;
            if(buildMismatch)Logger.LogWarning("Building state diverged at revision "+rev+"; requesting repair");
            else Logger.LogInfo("Building state matched at revision "+rev);
        }
    }
    void ReadBuildingReply(BinaryReader r){
        uint epoch=r.ReadUInt32();ulong rev=r.ReadUInt64();byte result=r.ReadByte();
        if(epoch!=BuildingEpoch || rev==0 || rev!=probeRevision)return;
        probeRevision=0;
        ulong differs=0;
        if(result==1){
            for(int i=0;i<64;i++)if(r.ReadUInt64()!=buildings.Buckets[i])differs|=1UL<<i;
            ulong unsure=differs&DraggedBuckets();
            float now=UnityEngine.Time.unscaledTime;
            // A very long hold still gets a full verdict every 30 seconds.
            // Repairs never move an object while the guest is holding it.
            if(unsure==0 || (inconclusiveAt!=0 && now-inconclusiveAt>=30f))inconclusiveAt=0;
            else{
                if(inconclusiveAt==0)inconclusiveAt=now;
                differs&=~unsure;
                if(differs==0){buildPending=true;return;}
            }
        }else inconclusiveAt=0;
        SetBuildingStatus(rev,result);
        if(result==0)return;
        if(result==1){
            repairBuckets|=differs;
            Logger.LogWarning("Building repair buckets "+repairBuckets.ToString("X16")+" at revision "+rev);
        }
        // Also refresh stale machine bindings and resend actual inventory.
        indexDirty=true;nextState=fullAt=0;
    }
    void QueueBuildingRepairs(){
        // A guest can request only authoritative data, never supply a pose,
        // an object path or a replacement. Pace a full-world divergence.
        int budget=2;
        for(int i=0;i<64 && repairBuckets!=0 && budget>0;i++){
            int bucket=repairCursor++ & 63;
            ulong bit=1UL<<bucket;
            if((repairBuckets&bit)==0)continue;
            RepairScene(bucket);RepairSites(bucket);
            repairBuckets&=~bit;budget--;
        }
    }
}
