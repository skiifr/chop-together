using System;
using System.IO;

// Pure rules, shared by runtime and offline checks.
internal static class ExtraRules {
    public const float Range=120, Lifetime=8;
    public const float Cooldown=.65f;
    public static float Scale(int mode,float original){
        return mode==1?Math.Min(original,.85f):mode==2?Math.Min(original,.75f):original;
    }
    public static float Shadows(int mode,float original){
        return mode==1?Math.Min(original,55f):mode==2?Math.Min(original,40f):original;
    }
    public static int Samples(int mode,int original){
        return mode==1?Math.Min(original,2):mode==2?Math.Min(original,1):original;
    }
    // Set by the graphics add-on, a separate DLL. 1: DLSS owns the render
    // size. 2: the scene must not be multisampled. Anything else counts as 0.
    public const string GraphicsSlot="ChopTogether.Graphics";
    public static int Shared(object value){return value is int?(int)value&3:0;}
    public static bool Read(BinaryReader reader,float x,float y,float z,out float a,out float b,out float c){
        a=b=c=0;
        if(reader.BaseStream.Length-reader.BaseStream.Position!=12)return false;
        a=reader.ReadSingle();b=reader.ReadSingle();c=reader.ReadSingle();
        if(!(Math.Abs(a)<100000 && Math.Abs(b)<100000 && Math.Abs(c)<100000))return false;
        float dx=a-x,dy=b-y,dz=c-z;
        // Allow for camera height and two different transport channels.
        return dx*dx+dy*dy+dz*dz<=(Range+20)*(Range+20);
    }
}
