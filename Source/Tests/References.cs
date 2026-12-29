// The public Unity reference DLLs mark native methods that also have a body.
// Mono accepts that and .NET Framework does not, so clear the mark in the copies.
using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
class References{
    static void Main(){
        foreach(string file in Directory.GetFiles(".","UnityEngine*.dll")){
            var stream=new MemoryStream();
            using(var module=ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(file)))){
                foreach(var method in module.GetTypes().SelectMany(x=>x.Methods).Where(x=>x.IsInternalCall && x.HasBody))
                    method.IsInternalCall=false;
                module.Write(stream);
            }
            File.WriteAllBytes(file,stream.ToArray());
        }
    }
}
