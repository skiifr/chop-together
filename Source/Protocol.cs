using System;
using System.IO;

internal class Packet {
    public long session, echo;
    public int sequence, asset, damage, kind;
    public float x,y,z,yaw;
    public bool Hit { get { return damage > 0; } }
    public byte[] Encode() {
        var bytes=new byte[52];
        using(var stream=new MemoryStream(bytes))
        using(var w=new BinaryWriter(stream)) {
            w.Write(0x43545001);
            w.Write(session); w.Write(echo); w.Write(sequence);
            w.Write(asset); w.Write(damage); w.Write(kind);
            w.Write(x); w.Write(y); w.Write(z); w.Write(yaw);
            if(stream.Position!=bytes.Length)throw new InvalidDataException("Pose size changed");
            return bytes;
        }
    }
    public static Packet Parse(byte[] bytes, uint count) {
        if(bytes==null || count!=52 || bytes.Length<count) return null;
        using(var r=new BinaryReader(new MemoryStream(bytes))) {
            if(r.ReadInt32()!=0x43545001) return null;
            var p=new Packet { session=r.ReadInt64(), echo=r.ReadInt64(), sequence=r.ReadInt32(),
                asset=r.ReadInt32(), damage=r.ReadInt32(), kind=r.ReadInt32(),
                x=r.ReadSingle(), y=r.ReadSingle(), z=r.ReadSingle(), yaw=r.ReadSingle() };
            if(p.session==0 || p.sequence<=0 || p.damage<0 || p.damage>100000 ||
               p.kind<0 || p.kind>15 || !(Math.Abs(p.x)<100000 && Math.Abs(p.y)<100000 &&
               Math.Abs(p.z)<100000 && Math.Abs(p.yaw)<=360)) return null;
            return p;
        }
    }
}

internal class Link {
    public readonly long Local=BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0);
    public long Peer;
    public bool Ready;
    public int PartnerAsset;
    int lastHit,lastPose;
    long retired;
    public bool Accept(Packet p,int selected) {
        if(p==null) return false;
        if(p.Hit) {
            if(!Ready || p.session!=Peer || p.echo!=Local || p.sequence<=lastHit) return false;
            lastHit=p.sequence;
            return selected!=0 && selected==PartnerAsset && selected==p.asset;
        }
        // Delayed poses must not undo a handshake or consume a newer sequence.
        if(p.echo!=0 && p.echo!=Local) return false;
        if(Peer!=p.session) {
            if(p.session==retired)return false;
            retired=Peer;
            Peer=p.session;
            lastPose=lastHit=0;
        }else if(Ready && p.echo==0)return false;
        if(p.sequence<=lastPose) return false;
        lastPose=p.sequence;
        Ready=p.echo==Local;
        PartnerAsset=p.asset;
        return true;
    }
}

// Sample a small delayed timeline for rendering. Interaction checks use the newest pose.
internal sealed class PoseBuffer {
    internal struct Pose { internal float time,x,y,z,yaw; internal bool active; }
    // The deadline starts on the frame that sent the pose. Allow 0.1 ms for
    // float rounding so exactly three frames at 60 Hz don't turn into four.
    internal static float NextSend(float now,float interval){
        return now+(interval-.0001f);
    }
    const float BaseDelay=.065f,MaxDelay=.2f,Recovery=.015f;
    // Keep the sample before the oldest display time even through bursts.
    readonly Pose[] ring=new Pose[16];
    int head,count,sequence;
    long session;
    float cadence,arrived,frame,target=BaseDelay,delay=BaseDelay;
    bool idle;
    Pose shown;

    internal float Delay {get{return delay;}}
    public void Reset(){head=count=0;target=delay=BaseDelay;idle=false;}
    public Pose Display(float now){
        // Follow the recent peak gap. Slew the clock at 92.5-101.5% speed,
        // including when several packets were read during the same frame.
        now=Math.Max(frame,now);
        float dt=Math.Min(.1f,now-frame);
        frame=now;
        delay=Math.Min(delay+dt*.075f,Math.Max(delay-dt*Recovery,target));
        target=Math.Max(BaseDelay,target-dt*Recovery);
        float when=now-delay;
        // Slow near the 40 ms prediction limit instead of stopping abruptly.
        // Only ease back after the 240 ms heartbeat window.
        if(count!=0){
            float end=ring[head].time;
            float lead=Math.Min(.04f,.03f+.1f*(when-end));
            when=Math.Min(when,end+Math.Max(lead,now-arrived-.24f));
        }
        shown=At(when);
        return shown;
    }
    Pose Previous(int age){return ring[(head+ring.Length-age)%ring.Length];}
    public void Push(float now,Packet p,float interval=.05f){
        float time=now;
        bool active=false;
        if(count!=0){
            var last=ring[head];
            float x=last.x-p.x,y=last.y-p.y,z=last.z-p.z;
            float gap=now-arrived;
            if(session!=p.session || gap<0 || gap>.3f || x*x+y*y+z*z>25)Reset();
            else{
                // Ignore heartbeats and the first move out of idle. Allow
                // a frame of sampling jitter on the normal send interval.
                float turn=Math.Abs(last.yaw-p.yaw)%360;
                bool moving=x*x+y*y+z*z>.000025f || Math.Min(turn,360-turn)>.4f;
                int ticks=p.sequence-sequence;
                active=moving && !idle && (gap<.22f || ticks>1);
                idle=!moving;
                // Polling once per frame already adds half a frame on average.
                if(active && gap>interval+.02f)
                    target=Math.Max(target,Math.Min(MaxDelay,gap-(now-frame)*.5f));

                if(active && ticks>0){
                    // Average the gap per sequence over roughly a ring of poses.
                    // One tick may take two 30 Hz frames, and the receiver may
                    // read regular sends on alternating short and long frames.
                    float error=gap-cadence*ticks;
                    float offset=last.time-arrived-error;
                    cadence+=error/Math.Max(ticks,count);
                    cadence=Math.Max(interval-.015f,Math.Min(interval+.035f,cadence));
                    // Trust the previous estimate, pulling 10% toward arrival.
                    // Bound the correction because hits also consume sequences.
                    if(count>1)time=now+Math.Max(-BaseDelay,Math.Min(BaseDelay,.9f*offset));
                }
                // If a delayed packet arrived together with its successor, keep
                // the intermediate turn instead of drawing a chord around it.
                else if(count>=2 && now-last.time<.020f){
                    var prior=Previous(1);
                    float span=now-prior.time;
                    if(span>=.075f && span<=.18f)
                        ring[head].time=last.time=prior.time+span*.5f;
                }
                // If we ran out of samples, start from what was drawn.
                // Keep at least half the interval to avoid a catch-up jump.
                float played=frame-delay;
                if(played>last.time){
                    time=Math.Max(time,played+(time-last.time)*.5f);
                    shown.time=played;
                    ring[head]=last=shown;
                }
                time=Math.Min(time,now+(MaxDelay-delay));
                if(time>last.time)head=(head+1)%ring.Length;
                else{time=last.time;count--;}
            }
        }
        if(count==0){frame=now;cadence=interval;}
        session=p.session;sequence=p.sequence;arrived=now;
        ring[head]=new Pose{active=active,time=time,x=p.x,y=p.y,z=p.z,yaw=p.yaw};
        count=Math.Min(count+1,ring.Length);
    }
    Pose Predict(Pose current,float lag){
        // A missing 20 Hz sample should not cause a one-frame stop. Only extend
        // steady horizontal motion. Y, facing, and the interaction pose stay exact.
        if(count<3 || lag>=.14f)return current;
        var prev=Previous(1);var older=Previous(2);
        float dt=current.time-prev.time,prior=prev.time-older.time;
        if(dt<.025f || dt>.115f || prior<.025f || prior>.115f)return current;
        float vx=(current.x-prev.x)/dt,vz=(current.z-prev.z)/dt;
        float dx=vx-(prev.x-older.x)/prior,dz=vz-(prev.z-older.z)/prior;
        float speed2=vx*vx+vz*vz;
        if(speed2<.01f || speed2>196 || dx*dx+dz*dz>speed2*.25f)return current;
        // Limit visual lead to 40 ms or 18 cm. Ease back to the last received
        // position on idle/longer gaps instead of accumulating drift.
        float lead=Math.Min(.04f,.18f/(float)Math.Sqrt(speed2));
        lead=Math.Min(lead,lag)*Math.Min(1f,(.14f-lag)/.08f);
        current.x+=vx*lead;current.z+=vz*lead;
        return current;
    }
    public Pose At(float when){
        if(count==0)return default(Pose);
        var b=ring[head];
        if(when>b.time)return Predict(b,when-b.time);
        for(int i=1;i<count && when<b.time;i++){
            var a=Previous(i);
            if(when>=a.time){
                float span=b.time-a.time;
                // Idle heartbeats can be 240 ms apart. On movement resuming,
                // interpolate over one render delay instead of jumping ahead.
                float f=!b.active && span>.18f?Math.Max(0,1-(b.time-when)/Math.Min(delay,span)):(when-a.time)/span;
                float turn=(b.yaw-a.yaw)%360;
                if(turn>180)turn-=360;if(turn< -180)turn+=360;
                return new Pose{x=a.x+(b.x-a.x)*f,y=a.y+(b.y-a.y)*f,z=a.z+(b.z-a.z)*f,yaw=a.yaw+turn*f};
            }
            b=a;
        }
        return b;
    }
}
