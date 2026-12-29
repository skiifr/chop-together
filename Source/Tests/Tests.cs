using System;
using System.Collections.Generic;
class Tests {
    static int count;
    static void Check(bool ok,string name) {
        if(!ok) throw new Exception(name);
        Console.WriteLine("PASS "+name); count++;
    }
    static Packet Pose(Link a,int seq,int type=5){
        var p=new Packet{session=a.Local,echo=a.Peer,sequence=seq,asset=type,x=2,y=1,z=3};
        return Packet.Parse(p.Encode(),52);
    }
    // Ten one-minute walks at 4 m/s, measured after a second of startup.
    // Sort by arrival time so Link also rejects poses overtaken in flight.
    static void Walk(int sender,int fps,int jitter,int loss){
        const int seconds=61;
        string name=sender+" to "+fps+" FPS, jitter "+jitter+" ms, loss "+loss+"%";
        float smallest=float.MaxValue,largest=0,peakDelay=0;
        double age=0,delay=0;
        int stalls=0,frames=0;
        for(int seed=1;seed<=10;seed++){
            var random=new Random(seed);
            var link=new Link();
            var buffer=new PoseBuffer();
            var arrivals=new List<KeyValuePair<double,Packet>>();
            // As in Update, schedule from the actual send frame, even on loss.
            float nextSend=0;
            int sequence=0;
            for(int i=0;i<seconds*sender;i++){
                float now=i/(float)sender;
                if(now<nextSend)continue;
                if(i!=sequence*((sender+19)/20))throw new Exception("wrong send frame "+i+" at "+sender+" FPS");
                nextSend=PoseBuffer.NextSend(now,.05f);
                sequence++;
                double ms=50+1000d*i/sender+jitter*(2*random.NextDouble()-1);
                if(random.NextDouble()*100<loss)continue;
                var pose=new Packet{session=1,echo=link.Local,sequence=sequence,x=4*now};
                arrivals.Add(new KeyValuePair<double,Packet>(ms,pose));
            }
            arrivals.Sort((a,b)=>a.Key.CompareTo(b.Key));
            int next=0;
            float previous=0;
            for(int i=0;i<fps*seconds;i++){
                float now=i/(float)fps;
                while(next<arrivals.Count && arrivals[next].Key<=1000d*i/fps+1e-6){
                    var p=arrivals[next++].Value;
                    if(link.Accept(p,0))buffer.Push(now,p);
                }
                float x=buffer.Display(now).x;
                if(x<previous)throw new Exception("backwards at "+name+", seed "+seed+", frame "+i);
                peakDelay=Math.Max(peakDelay,buffer.Delay);
                if(i>=fps){
                    smallest=Math.Min(smallest,x-previous);
                    delay+=buffer.Delay;
                    largest=Math.Max(largest,Math.Abs(x-previous));
                    if(x<=previous)stalls++;
                    age+=now-x/4;
                    frames++;
                }
                previous=x;
            }
        }
        Console.WriteLine("Walk {0}: {1:F2}-{2:F2} cm, {3}/{4} stalled frames, mean age {5:F2} ms, mean delay {6:F2} ms",
            name,smallest*100,largest*100,stalls,frames,1000*age/frames,1000*delay/frames);
        float step=4f/fps;
        if(jitter==0 && loss==0)
            Check(peakDelay==.065f && smallest>step*.95f && largest<step*1.05f,"even steps at 65 ms, "+name);
        else
            Check(peakDelay<=.2f && stalls<frames/2000 && largest<step*3,"bounded steps and stalls, "+name);
        // With no network jitter, a missing packet must not shift the timeline
        // by a whole send interval. Allow one receiver frame for polling.
        if(jitter==0 && loss!=0)
            Check(largest<2*step && (age-delay)/frames>=.049 && (age-delay)/frames<=.051+1d/fps,"loss preserves learned delay, "+name);

        if(sender!=60 || fps!=60)return;
        if(jitter==0 && loss==0)
            Check(stalls==0 && largest<.067f && Math.Abs(age/frames-.115)<.00001,"clean walk keeps the 65 ms display delay");
        else
            Check(stalls<6 && largest<.2f && age/frames<.19,"smooth walk at jitter "+jitter+" ms and loss "+loss+"%");
    }
    // Four send intervals between arrivals, enough to reach the delay cap.
    static PoseBuffer Lossy(){
        var b=new PoseBuffer();
        for(int i=0;i<=200;i++){
            if(i%20==0)b.Push(.1f+i*.01f,new Packet{session=1,sequence=1+i/5,x=.4f+i*.04f});
            b.Display(.1f+i*.01f);
        }
        return b;
    }
    static void Timing(){
        var b=new PoseBuffer();
        for(int i=0;i<=20;i++){
            b.Push(i*.08f,new Packet{x=i*.2f},.08f);
            b.Display(i*.08f);
        }
        b.Push(1.84f,new Packet{x=4});
        b.Display(1.84f);
        b.Push(1.96f,new Packet{x=4.1f});
        b.Display(1.96f);
        b.Push(2.2f,new Packet{x=4.2f});
        b.Display(2.2f);
        Check(b.Delay==.065f,"classic cadence, idle heartbeats and resuming movement add no lag");

        b.Reset();
        bool smooth=true;
        float peak=0;
        for(int i=0;i<=1300;i++){
            float now=i*.01f,prior=b.Delay;
            if(i<=210 && i%21==0 || i>210 && i%5==0)
                b.Push(now,new Packet{x=now*4});
            b.Display(now);
            peak=Math.Max(peak,b.Delay);
            float step=.01f+prior-b.Delay;
            if(step<.00849f || step>.01016f)smooth=false;
        }
        Check(smooth && peak>.19f && peak<=.2f && b.Delay==.065f,"display clock slews to a bounded delay and returns slowly");

        b=Lossy();
        b.Push(2.34f,new Packet{session=1,x=8.4f});
        b.Push(2.58f,new Packet{session=1,x=9.4f});
        float resume=b.Display(2.66f).x;
        Check(resume>8.7f && resume<8.9f,"idle interpolation uses the longer display window");
        b=Lossy();
        for(int i=1;i<=7;i++)b.Push(2.1f+.025f*i,new Packet{session=1,sequence=41+i,x=8.4f+.2f*i});
        Check(b.Display(2.275f).x<8.4f,"burst retains the pose before the delayed sample");

        b=Lossy();
        b.Reset();
        Check(b.Delay==.065f && b.Display(2.11f).x==0,"explicit reset clears delay and history");
        b=Lossy();
        b.Push(2.15f,new Packet{session=1,x=20});
        Check(b.Display(2.15f).x==20 && b.Delay==.065f,"teleport clears learned delay");
        b=Lossy();
        b.Push(2.15f,new Packet{session=2,x=9});
        Check(b.Display(2.15f).x==9 && b.Delay==.065f,"new session clears learned delay even nearby");
    }
    static void Main(){
        Timing();
        int[] rates={30,60,144};
        foreach(int sender in rates)foreach(int fps in rates)
            foreach(int jitter in new int[]{0,20,50})foreach(int loss in new int[]{0,3})Walk(sender,fps,jitter,loss);
        var a=new Link(); var b=new Link();
        var first=Pose(a,1);
        Check(first!=null && first.x==2 && first.z==3 && first.asset==5,"wire round trip");
        Check(b.Accept(first,5)&&!b.Ready,"first greeting");
        Check(a.Accept(Pose(b,1),5)&&a.Ready,"first reply");
        Check(b.Accept(Pose(a,2),5)&&b.Ready,"both ready");
        var late=Pose(a,99);
        late.echo++;
        Check(!b.Accept(late,5) && b.Ready,"foreign echo cannot supersede live pose");
        late.echo=0;
        Check(!b.Accept(late,5) && b.Accept(Pose(a,3),5) && b.Ready,"delayed greeting cannot reset movement");
        Check(!b.Accept(first,5),"old pose");
        var hit=Pose(a,3); hit.damage=4;
        Check(b.Accept(Packet.Parse(hit.Encode(),52),5),"matching hit");
        Check(!b.Accept(hit,5),"duplicate");
        hit.sequence++; Check(!b.Accept(hit,0),"disarmed");
        hit.sequence++; Check(!b.Accept(hit,6),"wrong asset");
        hit.sequence++; hit.echo++; Check(!b.Accept(hit,5),"wrong session");
        Check(!new Link().Accept(hit,5),"no handshake");
        Check(Packet.Parse(hit.Encode(),51)==null,"short packet");
        var bytes=hit.Encode(); bytes[0]=0;
        Check(Packet.Parse(bytes,52)==null,"wrong protocol");
        hit.x=float.NaN; Check(Packet.Parse(hit.Encode(),52)==null,"NaN");
        hit.x=0; hit.damage=-1; Check(Packet.Parse(hit.Encode(),52)==null,"negative damage");
        hit.damage=100001; Check(Packet.Parse(hit.Encode(),52)==null,"oversized damage");
        Check(b.Accept(Pose(new Link(),1),5)&&!b.Ready,"peer restarted");
        Check(!b.Accept(Pose(a,100),5),"retired peer cannot recover movement ownership");
        hit.damage=1; hit.echo=b.Local; Check(!b.Accept(hit,5),"old peer hit");
        var buffer=new PoseBuffer();
        buffer.Push(1,new Packet{x=0,yaw=350});buffer.Push(1.1f,new Packet{x=2,yaw=10});
        var mid=buffer.At(1.05f);
        Check(Math.Abs(mid.x-1)<.001f && Math.Abs(mid.yaw-360)<.001f,"movement and shortest yaw interpolation");
        buffer.Push(1.1f,new Packet{x=3});
        Check(buffer.At(2).x==3,"packet burst keeps latest without extrapolation");
        buffer.Push(1.2f,new Packet{x=40});
        Check(buffer.At(1.1f).x==40,"teleport resets movement history");
        buffer.Reset();
        Check(buffer.At(2).x==0,"disconnect clears previous position");
        buffer.Push(0,new Packet());
        buffer.Push(.10f,new Packet{x=.2f,yaw=75});
        buffer.Push(.10f,new Packet{x=.2f,z=.2f,yaw=160});
        var corner=buffer.At(.05f);
        Check(corner.x==.2f && corner.z==0 && corner.yaw==75,"same-frame arrival keeps intermediate corner");
        Check(buffer.At(.13f).z==.2f,"sharp turn disables prediction");
        buffer.Push(.15f,new Packet{x=.2f,z=.4f,y=1,yaw=180});
        var bridge=buffer.At(.18f);
        Check(Math.Abs(bridge.z-.52f)<.001f && bridge.y==1 && bridge.yaw==180,"bridge one missed pose without vertical or facing drift");
        Check(buffer.At(.20f).z<=.561f && buffer.At(.30f).z==.4f,"short prediction returns to stationary position");
        buffer.Push(.39f,new Packet{x=.2f,z=.6f,y=1});
        Check(Math.Abs(buffer.At(.325f).z-.4f)<.001f && buffer.At(.41f).z==.6f,"idle resumes smoothly without speculative motion");
        buffer.Reset();
        for(int i=0;i<15;i++)buffer.Push(.05f*i,new Packet{x=.5f*i});
        Check(buffer.At(.75f).x>7 && buffer.At(.75f).x<=7.181f,"sprint prediction limited to 18 cm after ring wraps");
        Console.WriteLine(count+" checks passed");
    }
}
