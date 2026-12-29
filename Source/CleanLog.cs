using System;
using System.IO;
using System.Text.RegularExpressions;
using BepInEx.Logging;

// Players post their log. Paths in an error would show the Windows user name.
internal sealed class CleanLog {
    readonly ManualLogSource to;
    public CleanLog(ManualLogSource source){to=source;}
    public void LogInfo(object text){to.LogInfo(Scrub(text));}
    public void LogWarning(object text){to.LogWarning(Scrub(text));}
    public void LogError(object text){to.LogError(Scrub(text));}
    // Writing a log line must never stop the mod.
    internal static string Scrub(object text){
        string line=Convert.ToString(text);
        foreach(string folder in new[]{Folder(Path.GetTempPath),Folder(()=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))})
            if(folder.Length>3)line=Regex.Replace(line,Regex.Escape(folder),"~",RegexOptions.IgnoreCase);
        return line;
    }
    static string Folder(Func<string> find){
        try{return (find()??"").TrimEnd('\\','/');}catch(Exception){return "";}
    }
}
