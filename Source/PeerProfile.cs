using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;

internal sealed class CompatibilityException:IOException {
    internal CompatibilityException(string reason):base(reason){}
}

// Both peers send this on the ordered world channel after the addressed
// greeting. No game objects, save bytes, paths, account IDs or DLC names.
internal sealed class PeerProfile {
    public const string ModVersion="0.5.1";
    public const string GameId="dd61db5a-3b27-483f-92e1-36f6bc837721";
    const int Story=1, Deltas=2, Buildings=4, Receipts=8, Pages=16, Deposits=32, Throws=64, Achievements=128, Swaps=256, Help=512, Dialogue=1024;
    const int Required=Story|Deltas|Buildings|Receipts|Pages|Deposits|Throws|Achievements|Swaps|Help|Dialogue;
    readonly int build;
    readonly SortedSet<uint> installed=new SortedSet<uint>();
    PeerProfile(int buildId){build=buildId;}
    public static PeerProfile FromSteam(){
        try{
            var api=Assembly.Load("com.rlabrecque.steamworks.net").GetType("Steamworks.SteamApps",true);
            int build=(int)api.GetMethod("GetAppBuildId").Invoke(null,null);
            int count=(int)api.GetMethod("GetDLCCount").Invoke(null,null);
            if(build<=0 || count<0 || count>512)throw new CompatibilityException("Steam build or DLC list unavailable");
            var profile=new PeerProfile(build);
            var info=api.GetMethod("BGetDLCDataByIndex");
            var check=api.GetMethod("BIsDlcInstalled");
            for(int i=0;i<count;i++){
                object[] args={i,null,null,null,512};
                if(!(bool)info.Invoke(null,args))throw new CompatibilityException("Could not read Steam DLC list");
                if(!(bool)check.Invoke(null,new[]{args[1]}))continue;
                var id=(uint)args[1].GetType().GetField("m_AppId").GetValue(args[1]);
                if(id==0 || !profile.installed.Add(id))throw new CompatibilityException("Invalid Steam DLC list");
            }
            return profile;
        }catch(CompatibilityException){throw;}
        catch(Exception){throw new CompatibilityException("Steam build check failed. Restart Steam and the game.");}
    }
    static int VersionNumber(){
        var v=Full(new Version(ModVersion));
        return v.Major<<24 | v.Minor<<16 | v.Build<<8 | v.Revision;
    }
    // 0.5 and 0.5.0.0 are the same version.
    static Version Full(Version v){return new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));}
    // Null when both sides run the same version. Test builds before the
    // first release did not publish theirs, so an unknown version is an older one.
    public static string Gap(string name,string theirs){
        Version v;
        bool known=Version.TryParse(theirs??"",out v);
        if(known && Full(v)==Full(new Version(ModVersion)))return null;
        return known && Full(v)>Full(new Version(ModVersion))?
            "Update your Chop Together to "+v+" to join "+name:
            name+" needs to update Chop Together to "+ModVersion;
    }
    public void Write(BinaryWriter w){
        w.Write(new Guid(GameId).ToByteArray());
        w.Write(VersionNumber());w.Write(build);w.Write(Required);w.Write(installed.Count);
        foreach(uint id in installed)w.Write(id);
    }
    public void Match(BinaryReader r){
        if(new Guid(r.ReadBytes(16))!=new Guid(GameId))throw new CompatibilityException("Game code mismatch");
        int v=r.ReadInt32();
        if(v!=VersionNumber())throw new CompatibilityException(
            Gap("Your friend",(v>>24&255)+"."+(v>>16&255)+"."+(v>>8&255)+((v&255)==0?"":"."+(v&255))));
        if(r.ReadInt32()!=build)throw new CompatibilityException("Steam builds differ. Update both PCs.");
        if(r.ReadInt32()!=Required)throw new CompatibilityException("Co-op features differ. Reinstall the same mod.");
        if(r.ReadInt32()!=installed.Count)throw new CompatibilityException("Installed DLC differs");
        foreach(uint id in installed)if(r.ReadUInt32()!=id)throw new CompatibilityException("Installed DLC differs");
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new CompatibilityException("Invalid installation data");
    }
}
