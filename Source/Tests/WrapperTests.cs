// Optional independent binding check, run with upstream Steamworks.NET 2025.162.1
// instead of Mock.cs. No SteamAPI init, payment, invite or network calls.
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using Steamworks;
class WrapperTests{
    const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Test(bool ok,string message){
        if(!ok)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    static void Verify(Type type,params string[] methods){
        foreach(var spec in methods){
            var pair=spec.Split('/');
            var method=type.GetMethod(pair[0]);
            if(method==null || !method.IsStatic || method.GetParameters().Length!=int.Parse(pair[1]))
                throw new MissingMethodException(type.Name,spec);
        }
        Test(true,type.Name+" resolves "+methods.Length+" required method signatures");
    }
    static void InvokeRich(IDisposable callback,ulong from,string line){
        var t=typeof(GameRichPresenceJoinRequested_t);
        var bytes=new byte[Marshal.SizeOf(t)];
        BitConverter.GetBytes(from).CopyTo(bytes,(int)Marshal.OffsetOf(t,"m_steamIDFriend"));
        Encoding.UTF8.GetBytes(line).CopyTo(bytes,(int)Marshal.OffsetOf(t,"m_rgchConnect_"));
        var p=Marshal.AllocHGlobal(bytes.Length);
        try{
            Marshal.Copy(bytes,0,p,bytes.Length);
            callback.GetType().GetMethod("OnRunCallback",flags).Invoke(callback,new object[]{p});
        }finally{Marshal.FreeHGlobal(p);}
    }
    static void Main(){
        Console.WriteLine("Upstream Steamworks.NET 2025.162.1, managed wrapper only. No native Steam calls.");
        Verify(typeof(SteamFriends),"GetFriendPersonaName/1","GetFriendRichPresence/2","SetRichPresence/2","InviteUserToGame/2",
            "GetFriendGamePlayed/2","RequestFriendRichPresence/1","GetFriendRelationship/1","GetFriendCount/1","GetFriendByIndex/2","ActivateGameOverlayInviteDialog/1","ActivateGameOverlayInviteDialogConnectString/1");
        Verify(typeof(SteamApps),"GetLaunchCommandLine/2","GetAppBuildId/0","GetDLCCount/0","BGetDLCDataByIndex/5","BIsDlcInstalled/1");
        var dlc=typeof(SteamApps).GetMethod("BGetDLCDataByIndex").GetParameters();
        Test(typeof(AppId_t).GetField("m_AppId").FieldType==typeof(uint) &&
            dlc[1].ParameterType==typeof(AppId_t).MakeByRefType() && dlc[2].ParameterType==typeof(bool).MakeByRefType() &&
            dlc[3].ParameterType==typeof(string).MakeByRefType() && dlc[4].ParameterType==typeof(int),
            "installed DLC reflection uses the upstream output parameter types");
        Verify(typeof(SteamUtils),"IsOverlayEnabled/0");
        Verify(typeof(SteamUser),"GetSteamID/0");
        Verify(typeof(SteamNetworking),"IsP2PPacketAvailable/2","ReadP2PPacket/5","SendP2PPacket/5","CloseP2PChannelWithUser/2");
        Verify(typeof(SteamMatchmaking),"CreateLobby/2","JoinLobby/1","LeaveLobby/1","SetLobbyData/3","GetLobbyData/2","RequestLobbyData/1",
            "SetLobbyJoinable/2","InviteUserToLobby/2","GetLobbyOwner/1","GetNumLobbyMembers/1","GetLobbyMemberByIndex/2");
        Test(new CSteamID(1).ToString()=="1" && (int)EPersonaState.k_EPersonaStateOnline==1 &&
            (int)EFriendRelationship.k_EFriendRelationshipFriend==3 && (int)EP2PSend.k_EP2PSendReliable==2 &&
            (int)ELobbyType.k_ELobbyTypeFriendsOnly==1,"Steam ID formatting and enum values");
        Test(typeof(LobbyCreated_t).GetField("m_eResult")!=null && typeof(LobbyEnter_t).GetField("m_EChatRoomEnterResponse")!=null &&
            typeof(GameLobbyJoinRequested_t).GetField("m_steamIDFriend")!=null && typeof(GameLobbyJoinRequested_t).GetField("m_steamIDLobby")!=null &&
            typeof(LobbyDataUpdate_t).GetField("m_ulSteamIDMember")!=null && typeof(FriendGameInfo_t).GetField("m_steamIDLobby")!=null,"lobby callback fields");
        Test((int)EFriendFlags.k_EFriendFlagImmediate==4 && typeof(P2PSessionRequest_t).GetField("m_steamIDRemote").FieldType==typeof(CSteamID),
            "friend list flag and session request field");
        var door=typeof(SteamDoor);
        var heard=(SteamDoor)FormatterServices.GetUninitializedObject(door);
        door.GetField("knocks",flags).SetValue(heard,new System.Collections.Generic.Dictionary<ulong,float>());
        using(var cb=Invites.Attach(typeof(CSteamID).Assembly,heard,"P2PSessionRequest_t","OnRequest",false)){
            var data=new P2PSessionRequest_t{m_steamIDRemote=new CSteamID(7)};
            var p=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(P2PSessionRequest_t)));
            try{
                Marshal.StructureToPtr(data,p,false);
                cb.GetType().GetMethod("OnRunCallback",flags).Invoke(cb,new object[]{p});
            }finally{Marshal.FreeHGlobal(p);}
            var ids=heard.Take();
            Test(ids.Count==1 && ids[0]==7 && heard.Take().Count==0,"a session request from Steam reports who asks, once");
        }
        // Skip the constructor's native persona lookup. Use the same internal
        // binding methods that the game invokes after Steam has initialized.
        var t=typeof(Invites);
        using(var obj=(Invites)FormatterServices.GetUninitializedObject(t)){
            obj.CanJoin=true;
            var list=t.GetField("retired",flags);list.SetValue(obj,Activator.CreateInstance(list.FieldType));
            t.GetField("api",flags).SetValue(obj,typeof(CSteamID).Assembly);
            t.GetField("partner",flags).SetValue(obj,new CSteamID(1));
            t.GetField("expected",flags).SetValue(obj,"+ct_join 1");
            foreach(string pair in new[]{"GameLobbyJoinRequested_t OnInvitation","LobbyDataUpdate_t OnMetadata",
                "NewUrlLaunchParameters_t OnRelaunch","GameRichPresenceJoinRequested_t OnJoin"}){
                string[] names=pair.Split(' ');
                using(var cb=(IDisposable)t.GetMethod("Bind",flags).Invoke(obj,new object[]{names[0],names[1],null})){
                    Test(cb!=null,"Steamworks.NET registered "+names[0]);
                    if(names[1]=="OnJoin"){
                        InvokeRich(cb,3,"+ct_join 1");InvokeRich(cb,1,"+ct_join 3");
                        Test(!obj.Accepted,"native-layout connect callback rejects incorrect sender and text");
                        InvokeRich(cb,1,"+ct_join 1");
                        Test(obj.Accepted,"native-layout connect callback accepts paired friend via managed marshalling");
                    }
                }
            }
            foreach(bool host in new[]{true,false}){
                var call=t.GetMethod("NewCall",flags).Invoke(obj,new object[]{host});
                using(var result=(IDisposable)call.GetType().GetField("result",flags).GetValue(call)){
                    t.GetMethod("Watch",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{result,(SteamAPICall_t)5UL});
                    Test((bool)result.GetType().GetMethod("IsActive").Invoke(result,null),"Steamworks.NET active "+result.GetType().GetGenericArguments()[0].Name+" result");
                }
            }
        }
    }
}
