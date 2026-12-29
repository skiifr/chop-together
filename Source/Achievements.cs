using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

// Only a new achievement the host earns while the guest plays along is shared.
// The guest's own game then unlocks it through its normal method.
public partial class Plugin {
    object achievements;
    bool sharingAchievement;
    readonly List<int> earned=new List<int>();

    static void InstallAchievements(Assembly game,Harmony harmony){
        var service=game.GetType("Service.Achievement.AchievementServiceImpl",true);
        foreach(string name in new[]{"OnNewSession","OnSaveGameLoaded"})
            harmony.Patch(AccessTools.Method(service,name),prefix:new HarmonyMethod(typeof(Plugin),"AchievementsReady"));
        harmony.Patch(AccessTools.Method(service,"Unlock"),prefix:new HarmonyMethod(typeof(Plugin),"AchievementEarned"));
        // The backend calls this from a delegate, both for a live unlock and
        // for every stored one when a save loads. It is the last step before Steam.
        harmony.Patch(AccessTools.Method(game.GetType("Service.Backend.SteamBackendServiceImpl",true),"OnAchievementUnlocked"),
            prefix:new HarmonyMethod(typeof(Plugin),"AllowAchievement"));
    }
    static void AchievementsReady(object __instance){if(self)self.achievements=__instance;}
    // A guest loads the host's save, so the game would repeat the host's whole
    // past list to the guest's Steam account. The lock lasts until a restart,
    // like the save lock. A destroyed plugin must not lift it either.
    static bool AllowAchievement(){
        if(ReferenceEquals(self,null))return !guestOrphan;
        return !self.guestLock || self.sharingAchievement;
    }
    static object AchievementValue(object service,int id){
        var type=AccessTools.Method(service.GetType(),"Unlock").GetParameters()[0].ParameterType;
        if(id==0 || !Enum.IsDefined(type,id))throw new InvalidDataException("Unknown achievement "+id);
        return Enum.ToObject(type,id);
    }
    // Missions are the only callers. Loading a save never comes through here,
    // and an achievement this world already had is not new.
    static void AchievementEarned(object __instance,int __0){
        var p=self;
        if(!p || !p.Playing || !p.wire.Host || !p.peerStory || __0==0)return;
        try{
            if((bool)Call(__instance,"IsAchievementUnlocked",AchievementValue(__instance,__0)))return;
            if(!p.earned.Contains(__0))p.earned.Add(__0);
        }catch(Exception e){p.StoryError(e);}
    }
    // Sent from the regular tick, so a failed send ends the session as usual
    // and never interrupts the mission that earned it.
    void SendAchievements(){
        while(earned.Count>0){
            int id=earned[0];
            Send(Op.Achievement,w=>w.Write(id));
            earned.RemoveAt(0);
        }
    }
    partial void TakeAchievements(ref bool on);
    partial void AchievementPacket(BinaryReader r){
        bool on=true;
        TakeAchievements(ref on);
        if(!on || !Playing || !peerStory || wire.Host || !Guest || !receivedState)return;
        try{
            if(achievements==null)throw new InvalidOperationException("Achievement service unavailable");
            var value=AchievementValue(achievements,r.ReadInt32());
            sharingAchievement=true;
            // The game ignores one this world already has.
            Call(achievements,"Unlock",value);
            Logger.LogInfo("Achievement shared by host "+value);
        }catch(Exception e){StoryError(e);}
        finally{sharingAchievement=false;}
    }
}
