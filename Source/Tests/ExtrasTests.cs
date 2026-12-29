using System;
using System.IO;
class ExtrasTests {
    static void Verify(bool good,string title){
        if(!good)throw new Exception(title);
        Console.WriteLine("PASS "+title);
    }
    static bool Ping(float x,float y,float z,int count=12){
        using(var f=new MemoryStream()){
            var w=new BinaryWriter(f);w.Write(x);w.Write(y);w.Write(z);
            f.SetLength(count);f.Position=0;
            float a,b,c;
            return ExtraRules.Read(new BinaryReader(f),1000,20,-100,out a,out b,out c) && a==x && b==y && c==z;
        }
    }
    static void Main(){
        Verify(Ping(1000,20,20),"120-unit crosshair ping");
        Verify(!Ping(1000,20,1000),"distant ping rejected");
        Verify(!Ping(float.NaN,20,20) && !Ping(1000,float.PositiveInfinity,20),"invalid ping coordinates rejected");
        Verify(!Ping(1000,20,20,11) && !Ping(1000,20,20,13),"incorrect ping length rejected");
        Verify(ExtraRules.Scale(0,1.2f)==1.2f && ExtraRules.Shadows(0,100)==100 && ExtraRules.Samples(0,8)==8,"Original leaves game settings unchanged");
        Verify(ExtraRules.Scale(1,1f)==.85f && ExtraRules.Shadows(1,100)==55 && ExtraRules.Samples(1,8)==2,"Balanced caps");
        Verify(ExtraRules.Scale(2,1f)==.75f && ExtraRules.Shadows(2,100)==40 && ExtraRules.Samples(2,8)==1,"Fast caps");
        Verify(ExtraRules.Scale(1,.6f)==.6f && ExtraRules.Shadows(2,20)==20 && ExtraRules.Samples(1,1)==1,"preserve lower settings");
        Verify(ExtraRules.Shared(null)==0 && ExtraRules.Shared("3")==0 && ExtraRules.Shared(3)==3 && ExtraRules.Shared(2)==2
            && ExtraRules.Shared(-1)==3 && ExtraRules.Shared(4)==0,"presets ignore anything but the two graphics flags");
    }
}
