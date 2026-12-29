using System;

namespace TimberMotion {
internal struct Angles {
    public float x,y,z;
    public Angles(float pitch,float yaw=0,float roll=0){ x=pitch;y=yaw;z=roll; }
}
internal sealed class Motion {
    public readonly Angles[] pose=new Angles[13];
    public float lift,side,axe;
    float phase,speed,run,air,landing,forward=1,lateral,vertical,actionTime=10;
    byte action;
    bool flying;
    const float Tau=6.2831853f;
    static float Sin(float a){return (float)Math.Sin(a);}
    static float Clamp(float a){return Math.Max(0,Math.Min(1,a));}
    static float Mix(float a,float b,float t){return a+(b-a)*t;}
    static float Smooth(float a){a=Clamp(a);return a*a*(3-2*a);}
    public void Trigger(byte kind){
        if(kind!=1 && kind!=2)return;
        if(action==kind && actionTime<.21f)return;
        action=kind;actionTime=0;
    }
    // Positions are measured in avatar-local metres per second.
    public void Step(float dt,float vx,float vy,float vz,bool sprint,bool airborne){
        dt=Math.Min(.1f,Math.Max(0,dt));
        float v=(float)Math.Sqrt(vx*vx+vz*vz);
        float blend=1-(float)Math.Exp(-14*dt);
        speed=Mix(speed,Math.Min(14,v),blend);
        run=Mix(run,sprint?1:0,blend);
        vertical=Mix(vertical,vy,blend);
        if(v>.12f){
            forward=Mix(forward,vz/v,blend); lateral=Mix(lateral,vx/v,blend);
        }
        if(flying && !airborne) landing=air;
        flying=airborne;
        air=Mix(air,flying?1:0,Math.Min(1,dt*16));
        landing=Math.Max(0,landing-4.6f*dt);
        float dip=Sin(landing*3.14159f);
        float walk=Smooth(speed/1.5f)*(1-air);
        float cadence=Math.Min(1.28f+.59f*run,.62f+speed*.24f);
        phase=(phase+dt*Tau*cadence*Clamp(speed/.6f))%Tau;
        float stride=Sin(phase)*walk;
        float bounce=Math.Abs(Sin(phase+1.5707963f));
        float rise=Clamp(vertical*.14f+.5f);
        lift=0; float support=0;
        side=.023f*stride;
        float pitch=walk*(3+10*run)+dip*11+air*(3+6*rise);
        float yaw=-stride*(5+4*run)*forward;
        float roll=-stride*2-lateral*walk*5;
        for(int i=0;i<2;i++){
            int s=i==0?1:-1;
            float cycle=stride*s;
            float knee=walk*(7+(39+36*run)*Math.Max(0,Sin(phase+1.57f)*s))+dip*49;
            float thigh=-cycle*forward*(26+14*run)-knee*.47f;
            thigh+=air*(i==0?-19-35*rise:8-14*rise);
            knee+=air*(i==0?32+15*rise:31+26*rise);
            pose[4+i]=new Angles(thigh,0,cycle*lateral*26+air*s*6);
            pose[8+i]=new Angles(knee);
            const float rad=.017453293f;
            float leg=.314f*(float)Math.Cos(thigh*rad)+.261f*(float)Math.Cos((thigh+knee)*rad);
            support=Math.Max(support,leg*(float)Math.Cos(pose[4+i].z*rad));
            pose[10+i]=new Angles(-(thigh+knee)*(1-air)+air*12);
            float elbow=-6-walk*(10+42*run)-air*24;
            float shoulder=cycle*forward*(21+18*run)-elbow*.42f;
            pose[2+i]=new Angles(shoulder+air*(i==0?18:-39),0,s*(4+walk*4+air*(47-rise*22)));
            pose[6+i]=new Angles(elbow);
        }
        lift=(support-.575f+run*walk*.064f*bounce)*(1-air);
        float t=actionTime;
        axe=0;
        float look=0;
        if(action==1 && t<.65f){
            float wind=Smooth(t/.24f), strike=Smooth((t-.24f)/.145f), recover=Smooth((t-.43f)/.22f);
            float w=Smooth(t/.105f)*(1-recover);
            float power=wind-strike;
            pitch+=w*(-10*power+21*strike);
            yaw+=w*(24*power-22*strike);
            roll+=w*(-7*power+6*strike);
            look=10*w;
            Arm(0,w,-40-92*wind+86*strike,-24-16*power+9*strike,12+12*power-17*strike);
            Arm(1,w,-22+41*strike,-28+17*strike,-16);
            axe=Smooth(t/.075f)*(1-Smooth((t-.53f)/.12f));
            pose[12]=new Angles(9+19*power+12*strike);
        } else if(action==2 && t<.59f){
            float w=Smooth(t/.21f)*(1-Smooth((t-.32f)/.27f));
            pitch+=14*w;yaw-=17*w;look=19*w;
            Arm(0,w,-87,-13-19*Smooth((t-.23f)/.14f),-9);
            Arm(1,w,17,-14,-9);
        }
        pose[0]=new Angles(pitch,yaw,roll);
        pose[1]=new Angles(-pitch*.69f+look,-yaw*.74f,-roll*.7f);
        actionTime+=dt;
    }
    void Arm(int i,float w,float x,float elbow,float z){
        var a=pose[2+i];
        pose[2+i]=new Angles(Mix(a.x,x,w),0,Mix(a.z,z,w));
        pose[6+i]=new Angles(Mix(pose[6+i].x,elbow,w));
    }
}
}
