// Optional release check with the installed game library and final mod.
using System;
using System.Linq;
using Mono.Cecil;
class SteamManagerTests{
    static void Require(bool pass,string name){if(!pass)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Main(string[] args){
        using(var game=ModuleDefinition.ReadModule(args[0]))
        using(var mod=ModuleDefinition.ReadModule(args[1]))Check(game,mod);
    }
    internal static void Check(ModuleDefinition game,ModuleDefinition mod){
            const string wrapper="com.rlabrecque.steamworks.net";
            Require(game.AssemblyReferences.Any(x=>x.Name==wrapper),"game references expected Steamworks.NET assembly");
            var t=game.GetType("Service.Backend.Steam.SteamManager");
            foreach(var pair in new[]{"Awake Init","Update RunCallbacks"}){
                var p=pair.Split(' ');
                var method=t.Methods.Single(m=>m.Name==p[0]);
                Require(method.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().Any(m=>m.DeclaringType.FullName=="Steamworks.SteamAPI" && m.Name==p[1]),
                    "supplied game manager calls SteamAPI."+p[1]+" from "+p[0]);
            }
            Require(!mod.AssemblyReferences.Any(m=>m.Name==wrapper) && !mod.GetTypes().Any(t2=>t2.Namespace=="Steamworks"),
                "release DLL supplies no competing Steamworks types or linked wrapper");
            Require(!mod.GetTypes().Any(a=>a.Name=="FlowTests" || a.Name=="SessionTests" || a.Name=="WrapperTests"),"release DLL contains no offline fixture entry points");
            var update=mod.GetType("Plugin").Methods.Single(m=>m.Name=="Update");
            var calls=update.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().Select(m=>m.Name).ToList();
            int input=calls.IndexOf("SessionKeys"),lobby=calls.IndexOf("LobbyTick"),world=calls.IndexOf("WorldTick");
            Require(input>=0 && input<lobby && lobby<world,"release sequence processes native menu and key commands before world traffic");
    }
}
