using System;
using System.Globalization;

// Reused histograms. Sampling allocates no per-frame containers or strings.
// These are local observations, never serialized into the multiplayer protocol.
internal sealed class FrameStats {
    internal sealed class Histogram {
        readonly int[] buckets=new int[4001]; // 0.25 ms bins, last bin includes stalls >= 1 s
        internal int Count {get;private set;}
        internal double Worst {get;private set;}
        internal void Add(double ms){
            if(ms<0 || double.IsNaN(ms) || double.IsInfinity(ms))return;
            buckets[(int)Math.Min(4000,Math.Ceiling(ms*4))]++;Count++;
            Worst=Math.Max(Worst,ms);
        }
        internal double Percentile(int p){
            if(Count==0)return 0;
            int need=(int)Math.Ceiling(Count*p/100d);
            for(int i=0;i<buckets.Length;i++)if((need-=buckets[i])<=0)return i*.25;
            return Worst;
        }
        internal void Clear(){Array.Clear(buckets,0,buckets.Length);Count=0;Worst=0;}
    }
    readonly Histogram frames=new Histogram(),world=new Histogram();
    readonly Func<long> allocated=AllocationCounter();
    static Func<long> AllocationCounter(){
        try{
            var m=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
            if(m==null)return null;
            var read=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),m);
            read();return read;
        }catch(Exception){return null;}
    }
    long allocationBase;
    int collections,queuePeak,outstanding;
    float started;
    string mode;
    Steam session;
    long initialIn,initialOut;
    int initialRefused;
    internal void WorldSample(long start){
        world.Add(1000d*(System.Diagnostics.Stopwatch.GetTimestamp()-start)/System.Diagnostics.Stopwatch.Frequency);
    }
    void Reset(float now,string role,Steam source){
        frames.Clear();world.Clear();queuePeak=outstanding=0;
        started=now;mode=role;session=source;
        initialIn=session==null?0:session.worldIn;
        initialOut=session==null?0:session.worldOut;
        initialRefused=session==null?0:session.refused;
        if(source!=null)source.peakPacket=0;
        collections=GC.CollectionCount(0);
        allocationBase=allocated==null?-1:allocated();
    }
    internal string Sample(float now,string role,Steam source,double frameMs,int queued,int unacked){
        if(mode!=role || source!=session || now<started){Reset(now,role,source);return null;}
        if(role==null)return null;
        frames.Add(frameMs);queuePeak=Math.Max(queuePeak,queued);outstanding=Math.Max(outstanding,unacked);
        if(now-started<30)return null;
        string line=string.Format(CultureInfo.InvariantCulture,
            "CT metrics role={0} seconds={1:F2} frames={2} frameMsP50={3:F2} frameMsP99={4:F2} frameMsMax={5:F2} "+
            "worldMsP99={6:F2} worldMsMax={7:F2} heapBytes={8} mainThreadAllocBytes={9} gen0={10} "+
            "worldInBytes={11} worldOutBytes={12} maxPacketBytes={13} sendRefusals={14} peakQueued={15} peakUnackedBytes={16}",
            mode,now-started,frames.Count,frames.Percentile(50),frames.Percentile(99),frames.Worst,
            world.Percentile(99),world.Worst,GC.GetTotalMemory(false),allocated==null?-1:allocated()-allocationBase,
            GC.CollectionCount(0)-collections,source==null?0:source.worldIn-initialIn,
            source==null?0:source.worldOut-initialOut,source==null?0:source.peakPacket,source==null?0:source.refused-initialRefused,
            queuePeak,outstanding);
        Reset(now,role,source);
        return line;
    }
}
