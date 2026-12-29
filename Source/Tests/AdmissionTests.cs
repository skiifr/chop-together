using System;
using System.IO;
using Steamworks;
using UnityEngine;
class AdmissionTests {public static void Main(){Plugin.CheckAdmission();}}
public partial class Plugin {
    static byte[] DescribePeer(){
        using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
            PeerProfile.FromSteam().Write(w);
            return stream.ToArray();
        }
    }
    static void RejectProfile(PeerProfile local,byte[] body,string name){
        bool rejected=false;
        using(var r=new BinaryReader(new MemoryStream(body))){
            try{local.Match(r);}catch(CompatibilityException){rejected=true;}
        }
        Assert(rejected,name);
    }
    public static void CheckAdmission(){
        SteamApps.dlc=new uint[]{12,19,31};
        SteamApps.installed=new uint[]{31,12};
        var local=PeerProfile.FromSteam();
        SteamApps.dlc=new uint[]{31,19,12};
        var valid=DescribePeer();
        local.Match(new BinaryReader(new MemoryStream(valid)));
        Assert(valid.Length==40,"DLC enumeration order does not matter and uninstalled IDs are excluded");
        foreach(var check in new[]{"game","mod","build","features","DLC count","DLC IDs"}){
            int offset=check=="game"?0:check=="mod"?16:check=="build"?20:check=="features"?24:check=="DLC count"?28:32;
            var body=(byte[])valid.Clone();body[offset]^=1;
            RejectProfile(local,body,"reject mismatched "+check);
        }
        var host=new Plugin(true);
        SteamApps.installed=new uint[]{12};
        var guest=new Plugin(false);
        bool blocked=false,other=false;
        for(int n=0;n<30;n++){
            Time.unscaledTime+=.1f;
            if(!blocked)try{host.Tick();}catch(CompatibilityException){blocked=true;}
            if(!other)try{guest.Tick();}catch(CompatibilityException){other=true;}
        }
        Assert(blocked && other && !host.matched && !guest.matched && host.saving==null &&
               host.checkpoint.Length==0 && !File.Exists(host.tempPath) && !File.Exists(guest.tempPath),
               "different installed DLC stops both peers before host saves or guest stages a checkpoint");
        bool refused=false;
        try{guest.WorldMessage(Op.Chunk,null);}catch(CompatibilityException){refused=true;}
        Assert(refused && !guest.guestLock,"checkpoint cannot bypass a failed admission");
        guest.Select();guest.Disconnect();host.Select();host.Disconnect();
        SteamApps.build=0;
        refused=false;
        try{PeerProfile.FromSteam();}catch(CompatibilityException){refused=true;}
        Assert(refused,"unavailable Steam build fails closed");
        guest.Select();guest.guestLock=true;guest.loadingGuest=false;Entered();
        Assert(Guest,"late native guest load remains isolated after disconnect");
        var h=new Wire(true,1);var g=new Wire(false,2);
        var old=h.Write(Op.Hello);old[0]=4;
        g.Read(old,old.Length,(op,r)=>{throw new Exception();});
        Assert(g.LegacyPeer && !g.Paired && g.Remote==0,"v4 hello diagnostic does not establish a session");
        Action<Op,BinaryReader> ignore=(op,r)=>{};
        var data=g.Write(Op.Hello);h.Read(data,data.Length,ignore);
        data=h.Write(Op.Hello);g.Read(data,data.Length,ignore);
        data=g.Write(Op.Hello);h.Read(data,data.Length,ignore);
        int calls=0;
        var install=g.Write(Op.Install,w=>w.Write(valid));
        var invalid=(byte[])install.Clone();invalid[54]=33;
        Action<Op,BinaryReader> admit=(op,r)=>{local.Match(r);calls++;};
        h.Read(invalid,invalid.Length,admit);
        h.Read(install,install.Length,admit);
        Assert(calls==1,"bad install count does not advance sequence");
    }
}
