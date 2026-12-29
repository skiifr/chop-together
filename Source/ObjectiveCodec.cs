using System;
using System.IO;
using System.Text;

// Text and completion flags only. No game objects or remote action identifiers.
internal sealed class ObjectiveCard {
    internal const int MaxRows=8, MaxChars=210;
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    public string Title="";
    public int Count, VisibleCount, Complete;
    public readonly string[] Text=new string[MaxRows];
    public readonly bool[] Solved=new bool[MaxRows];

    // TMP formatting belongs to the original HUD. Clamp input before encoding
    // and remove control characters so peer data cannot affect the layout.
    public static string Plain(string value){
        if(string.IsNullOrEmpty(value))return "";
        var sb=new StringBuilder(Math.Min(MaxChars,value.Length));
        for(int i=0;i<value.Length && i<2048 && sb.Length<MaxChars;i++){
            if(value[i]=='<'){
                int end=value.IndexOf('>',i,Math.Min(96,value.Length-i));
                if(end>=0){i=end;continue;}
            }
            if(char.IsSurrogate(value[i])){
                if(i+1<value.Length && char.IsSurrogatePair(value,i) && sb.Length+2<=MaxChars)
                    sb.Append(value[i]).Append(value[++i]);
                continue;
            }
            sb.Append(char.IsControl(value[i])?' ':value[i]);
        }
        return sb.ToString().Trim();
    }
    public void Add(string text,bool solved){
        if(VisibleCount>=255)return;
        VisibleCount++;
        if(solved)Complete++;
        if(Count==MaxRows)return;
        Text[Count]=Plain(text);
        Solved[Count++]=solved;
    }
    static void WriteText(BinaryWriter w,string value){
        byte[] data=Utf8.GetBytes(value);
        if(data.Length>MaxChars*3)throw new InvalidDataException("Objective too long");
        w.Write((ushort)data.Length);w.Write(data);
    }
    static string ReadText(BinaryReader r){
        int n=r.ReadUInt16();
        if(n>MaxChars*3 || n>r.BaseStream.Length-r.BaseStream.Position)
            throw new InvalidDataException("Invalid objective text");
        return Plain(Utf8.GetString(r.ReadBytes(n)));
    }
    public byte[] Encode(){
        using(var m=new MemoryStream())
        using(var w=new BinaryWriter(m)){
            WriteText(w,Title);
            w.Write((byte)VisibleCount);w.Write((byte)Complete);
            for(int i=0;i<Count;i++){w.Write(Solved[i]);WriteText(w,Text[i]);}
            return m.ToArray();
        }
    }
    public static ObjectiveCard Decode(BinaryReader r){
        var c=new ObjectiveCard();
        c.Title=ReadText(r);
        int n=r.ReadByte(),solved=r.ReadByte();
        for(int i=0;i<Math.Min(MaxRows,n);i++){
            byte mark=r.ReadByte();
            if(mark>1)throw new InvalidDataException("Invalid objective status");
            c.Add(ReadText(r),mark==1);
        }
        if(solved<c.Complete || solved>c.Complete+n-c.Count || r.BaseStream.Position!=r.BaseStream.Length)
            throw new InvalidDataException("Invalid objective totals");
        c.VisibleCount=n;c.Complete=solved;
        return c;
    }
}
