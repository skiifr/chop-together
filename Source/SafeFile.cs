using System.IO;
using System.Collections.Generic;

// Replaces a small list in one step. A crash leaves the old or the new one,
// and the one before stays next to it.
internal static class SafeFile {
    public static void Write(string path,List<string> lines){
        string next=path+".new";
        File.WriteAllLines(next,lines.ToArray());
        if(File.Exists(path))File.Replace(next,path,path+".bak");
        else File.Move(next,path);
    }
}
