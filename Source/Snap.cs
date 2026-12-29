using System;
namespace TimberMotion {
// Each snapshot repeats the latest gesture for 320 ms. Sequence numbers suppress duplicates.
internal class Snap {
    public int last,eventId;
    public bool run,air;
    public static byte[] Encode(long session,int seq,int gesture,byte kind,bool run,bool air){
        var b=new byte[22];b[0]=84;b[1]=77;b[2]=1;
        BitConverter.GetBytes(session).CopyTo(b,3);
        BitConverter.GetBytes(seq).CopyTo(b,11);
        BitConverter.GetBytes(gesture).CopyTo(b,15);
        b[19]=kind;b[20]=(byte)(run?1:0);b[21]=(byte)(air?1:0);return b;
    }
    public bool Read(byte[] b,uint length,long peer,out byte trigger){
        trigger=0;
        if(b==null||peer==0||length!=22||b.Length<22||b[0]!=84||b[1]!=77||b[2]!=1||
            BitConverter.ToInt64(b,3)!=peer||b[19]>2||b[20]>1||b[21]>1)return false;
        int seq=BitConverter.ToInt32(b,11),id=BitConverter.ToInt32(b,15);
        if(seq<=last||id<0)return false;
        last=seq;run=b[20]!=0;air=b[21]!=0;
        if(id>eventId){trigger=b[19];eventId=id;}
        return true;
    }
}
}
