using System;
using System.IO;
class ObjectiveTests {
    static ObjectiveCard Read(byte[] data){
        using(var r=new BinaryReader(new MemoryStream(data)))return ObjectiveCard.Decode(r);
    }
    static void Expect(bool valid,string name){
        if(!valid)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static void Reject(byte[] data){
        try{Read(data);}catch(IOException){return;}catch(InvalidDataException){return;}
        throw new Exception("Accepted malformed objectives");
    }
    public static void Main(){
        var card=new ObjectiveCard();
        Expect(Read(card.Encode()).Title=="","empty objective clears previous HUD");
        card.Title=ObjectiveCard.Plain("新しい <b>Task</b>🌲");
        card.Add("Collect <color=#555>4/8</color> logs",false);
        card.Add("Visit the mill",true);
        var data=card.Encode();var copy=Read(data);
        Expect(copy.Title=="新しい Task🌲" && copy.Text[0]=="Collect 4/8 logs" && copy.Solved[1] && copy.Complete==1,"localized text, progress and check states");
        for(int i=0;i<400;i++)card.Add(new string('木',400),true);
        data=card.Encode();copy=Read(data);
        Expect(copy.Count==8 && copy.VisibleCount==255 && copy.Complete==254 && data.Length<5800,"objective packet and row limits");
        Reject(new byte[]{255,255});Reject(new byte[]{0,0,0,1});Reject(new byte[]{0,0,0,0,0});
        Console.WriteLine("PASS truncated, corrupt totals and trailing data rejected");
    }
}
