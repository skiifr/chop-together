using Steamworks;
using System;
class MockTest{
static void Main(){
 SteamUser.current=1;var a=new Steam(2);var la=new Link();
 SteamUser.current=2;var b=new Steam(1);var lb=new Link();
 int hits=0;
 for(int i=1;i<=6;i++){
 bool left=i%2==1;
 var l=left?la:lb;var r=left?lb:la;
 SteamUser.current=left?1UL:2UL;
 (left?a:b).Send(new Packet{session=l.Local,echo=l.Peer,sequence=i,asset=8,damage=i>4?1:0});
 SteamUser.current=left?2UL:1UL;
 (left?b:a).Read(p=>{if(r.Accept(p,8)&&p.Hit)hits++;});
 }
 if(hits!=2)throw new Exception();
 SteamUser.current=3; new Steam(2).Send(new Packet{session=la.Local,echo=lb.Local,sequence=10,asset=8,damage=1});
 SteamUser.current=2; b.Read(p=>{throw new Exception();});
 bool blocked=false;
 try{new Steam(9);}catch{blocked=true;}
 if(!blocked)throw new Exception();
 a.Close();b.Close();Console.WriteLine("PASS mock Steam peers, bidirectional hits, sender filter and friend gate");
}}
