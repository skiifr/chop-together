using System;
class FrameTests {
    static void Check(bool value,string reason){if(!value)throw new Exception(reason);Console.WriteLine("PASS "+reason);}
    sealed class Loop:IPeerTransport {
        public string Me {get{return "fixture";}}
        public bool block;
        public int closed;
        public bool Enqueue(int channel,byte[] data,bool ordered){return !block && ordered;}
        public bool Poll(int channel,out byte[] bytes,out uint count){bytes=null;count=0;return false;}
        public void Close(int channel){closed++;}
    }
    public static void Main(){
        var h=new FrameStats.Histogram();
        h.Add(double.NaN);h.Add(-1);h.Add(double.PositiveInfinity);
        for(int i=1;i<=100;i++)h.Add(i);
        Check(h.Count==100 && h.Percentile(50)==50 && h.Percentile(99)==99,"frame histogram filters invalid values and computes median and p99");
        h.Add(1234);Check(h.Worst==1234 && h.Percentile(100)==1000,"long stalls retain true max beyond histogram cap");
        h.Clear();Check(h.Count==0 && h.Worst==0,"metrics window reset");
        var transport=new Loop();
        var stats=new FrameStats();
        var link=new Steam(transport);
        stats.Sample(0,"host",link,20,0,0);
        link.WorldSend(new byte[58]);transport.block=true;
        Check(!link.TryWorldSend(new byte[100]),"transport adapter propagates enqueue refusal");
        stats.Sample(1,"host",link,12,82,65536);
        var log=stats.Sample(30,"host",link,20,1,0);
        Check(log.Contains("worldOutBytes=58 ") && log.Contains("sendRefusals=1 ") && log.Contains("peakQueued=82 ") &&
              log.Contains("maxPacketBytes=58 ") && log.Contains("peakUnackedBytes=65536"),"session counters exclude refused bytes and capture queue high water");
        Check(stats.Sample(61,"guest",link,15,0,0)==null,"role changes cannot combine performance samples");
        log=stats.Sample(91,"guest",link,12,1,0);
        Check(log.Contains("role=guest ") && log.Contains("worldOutBytes=0 ") && log.Contains("maxPacketBytes=0 "),"new interval starts clean");
        link.Close();Check(transport.closed==3,"all three gameplay channels closed");
    }
}
