using System.IO;
using System.Collections.Generic;

// Replaces a small list in one step. A crash leaves the old or the new one,
// and the one before stays next to it.
internal static class SafeFile {
    public static void Write(string path,List<string> lines){
        string next=path+".new";
        // Force it to the disk first, or a power cut could leave an empty list.
        using(var file=new FileStream(next,FileMode.Create,FileAccess.Write,FileShare.None))
        using(var text=new StreamWriter(file)){
            foreach(string line in lines)text.WriteLine(line);
            text.Flush();file.Flush(true);
        }
        if(File.Exists(path))File.Replace(next,path,path+".bak");
        else File.Move(next,path);
    }
}
