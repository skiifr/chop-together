using System;
using System.IO;
using TimberMotion;
class Test {
 static void Check(bool pass){if(!pass)throw new Exception("check failed");}
 static void Main(){
  Steamworks.SteamUser.current=1;
  var host=new Steam(2);
  Steamworks.SteamUser.current=2;
  var guest=new Steam(1);
  Steamworks.SteamUser.current=3;
  new Steam(2).MotionSend(Snap.Encode(11,1,1,2,true,false));
  Steamworks.SteamUser.current=1;
  host.MotionSend(Snap.Encode(11,1,1,1,true,false));
  host.MotionSend(Snap.Encode(11,2,1,1,false,true));
  Steamworks.SteamUser.current=2;
  var receiver=new Snap();
  int count=0,triggers=0;
  guest.MotionRead((data,len)=>{
    byte kind;Check(receiver.Read(data,len,11,out kind));count++;
    if(kind!=0){Check(kind==1);triggers++;}
  });
  Check(count==2 && triggers==1 && receiver.air);
  guest.MotionSend(Snap.Encode(-33,1,1,2,false,false));
  Steamworks.SteamUser.current=1;
  host.MotionRead((data,len)=>{
    byte kind;Check(new Snap().Read(data,len,-33,out kind)&&kind==2);count++;
  });
  Check(count==3);
  Console.WriteLine("PASS bidirectional mock Steam motion, trusted sender, independent unreliable channel, gesture deduplication");
  var s=new Snap();byte k;
  var b=Snap.Encode(33,1,1,1,true,false);
  Check(!s.Read(b,22,32,out k));Check(!s.Read(b,21,33,out k));
  Check(s.Read(b,22,33,out k)&&k==1&&s.run&&!s.air);
  Check(!s.Read(b,22,33,out k));
  Check(s.Read(Snap.Encode(33,4,1,1,false,true),22,33,out k)&&k==0&&s.air&&!s.run);
  Check(s.Read(Snap.Encode(33,6,2,2,false,false),22,33,out k)&&k==2);
  Check(!s.Read(Snap.Encode(33,5,1,1,false,false),22,33,out k));
  Check(!s.Read(Snap.Encode(33,7,3,3,false,false),22,33,out k));
  Console.WriteLine("PASS snapshot validation, dropped packets, deduplication, ordering and session isolation");
  using(var w=new BinaryWriter(Stream.Null)){
   for(int mode=0;mode<5;mode++)for(int person=0;person<2;person++){
    var m=new Motion();float peak=0,tool=0;
    for(int i=0;i<60;i++){
     int f=i-person*5;float u=(f-10)/23f;
     bool air=mode==2 && u>=0&&u<1;
     if((f==6||f==32)&&mode>=3)m.Trigger((byte)(mode-2));
     m.Step(1/30f,0,air?4.5f*(1-2*u):0,mode==0?3:mode==1?7:0,mode==1,air);
     tool=Math.Max(tool,m.axe);Check(Math.Abs(m.side)<.2 && Math.Abs(m.lift)<.35);
     w.Write(m.side);w.Write(m.lift+(air?3.45f*u*(1-u):0));w.Write(m.axe);
     foreach(var a in m.pose){Check(Math.Abs(a.x)<180 && Math.Abs(a.y)<90 && Math.Abs(a.z)<90);w.Write(a.x);w.Write(a.y);w.Write(a.z);}
     peak=Math.Max(peak,Math.Abs(m.pose[mode==2?4:2].x));
    }
    Check(peak>new float[]{19,48,45,120,80}[mode]);Check(m.axe==0 && (mode==3?tool>.9f:tool==0));
    Console.WriteLine("PASS motion "+new[]{"walk","sprint","jump and land","axe swing","interaction"}[mode]+" peak "+peak);
   }
  }
 }
}
