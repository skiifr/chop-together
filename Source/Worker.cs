using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

// Original low-poly lumber worker. Visuals only, no scripts from game prefabs,
// colliders, audio listeners, inventory or physics on the partner.
internal sealed class Worker {
    readonly List<Object> owned=new List<Object>();
    readonly Material[] paint=new Material[9];
    Mesh cushion,oval,tube,dome;
    // Same order as Motion.pose: spine, head, shoulders, hips, elbows, knees,
    // ankles and the axe in the right hand.
    static readonly int[] parents={-1,0,0,0,-1,-1,2,3,4,5,8,9,6};
    static readonly Vector3[] pivots={new Vector3(0,.79f,0),new Vector3(0,1.37f,0),
        new Vector3(.295f,1.26f,0),new Vector3(-.295f,1.26f,0),new Vector3(.126f,.754f,0),new Vector3(-.126f,.754f,0),
        new Vector3(.327f,1.061f,0),new Vector3(-.327f,1.061f,0),new Vector3(.126f,.426f,0),new Vector3(-.126f,.426f,0),
        new Vector3(.126f,.165f,0),new Vector3(-.126f,.165f,0),new Vector3(.355f,.79f,.028f)};
    readonly Transform[] bone=new Transform[13];
    readonly TimberMotion.Motion motion=new TimberMotion.Motion();
    readonly Transform root;
    Transform body;
    Vector3 previous;
    const int Boots=0,Shirt=1,Bib=2,Hat=3,Skin=4,Hair=5,Gold=6,Trim=7,Dark=8;
    public static Shader FindShader(){
        foreach(string n in new[]{"Universal Render Pipeline/Lit","Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Unlit","Universal Render Pipeline/Baked Lit","Sprites/Default"}){
            Shader shader=Shader.Find(n);
            if(shader && shader.isSupported)return shader;
        }
        return null;
    }
    Mesh Shape(float power,params float[] rings){
        const int count=14;
        var v=new List<Vector3>();var t=new List<int>();var uv=new List<Vector2>();
        for(int row=0;row<rings.Length/2;row++){
            float y=rings[2*row],r=rings[2*row+1]*.5f;
            for(int i=0;i<count;i++){
                float angle=(i+.5f)*Mathf.PI*2/count;
                float x=Mathf.Cos(angle),z=Mathf.Sin(angle);
                v.Add(new Vector3(r*Mathf.Sign(x)*Mathf.Pow(Mathf.Abs(x),power),y,
                    r*Mathf.Sign(z)*Mathf.Pow(Mathf.Abs(z),power)));
                uv.Add(new Vector2(i/(float)count,y+.5f));
                if(row==0)continue;
                int a=(row-1)*count+i,b=(row-1)*count+(i+1)%count;
                t.AddRange(new[]{a,a+count,b,b,a+count,b+count});
            }
        }
        var m=new Mesh{name="CT worker part"};owned.Add(m);
        m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(t,0);
        m.RecalculateNormals();m.RecalculateBounds();return m;
    }
    static Transform Joint(Transform parent,string name,float x,float y,float z){
        var j=new GameObject(name).transform;j.SetParent(parent,false);
        j.localPosition=new Vector3(x,y,z);return j;
    }
    Transform Piece(Transform bone,Mesh mesh,int color,float x,float y,float z,float w,float h,float d,float angle=0){
        var part=Joint(bone,"Detail",x,y,z);
        part.localScale=new Vector3(w,h,d);part.localRotation=Quaternion.Euler(0,0,angle);
        part.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        part.gameObject.AddComponent<MeshRenderer>().sharedMaterial=paint[color];
        return part;
    }
    public Worker(Transform anchor,Shader shader,bool alternate){
        root=anchor;previous=root.position;
        try{Build(shader,alternate);}
        catch{Release();if(body)Object.Destroy(body.gameObject);throw;}
    }
    void Build(Shader shader,bool alternate){
        Color32[] palette={
            new Color32(66,43,36,255),alternate?new Color32(21,143,136,255):new Color32(205,65,38,255),
            new Color32(37,63,85,255),new Color32(255,156,32,255),new Color32(233,159,108,255),
            new Color32(88,48,29,255),new Color32(255,204,82,255),new Color32(85,131,154,255),new Color32(25,27,36,255)
        };
        for(int i=0;i<paint.Length;i++){
            var mat=new Material(shader);owned.Add(mat);paint[i]=mat;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",palette[i]);
            if(mat.HasProperty("_Color"))mat.SetColor("_Color",palette[i]);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.18f);
            if(mat.HasProperty("_Metallic"))mat.SetFloat("_Metallic",0);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",Texture2D.whiteTexture);
            if(mat.HasProperty("_MainTex"))mat.SetTexture("_MainTex",Texture2D.whiteTexture);
        }
        cushion=Shape(.56f,-.5f,0,-.48f,.76f,-.32f,1,.32f,1,.48f,.76f,.5f,0);
        oval=Shape(1,-.5f,0,-.43f,.5f,-.25f,.87f,0,1,.25f,.87f,.43f,.5f,.5f,0);
        tube=Shape(.8f,-.5f,0,-.48f,.86f,-.38f,.96f,.35f,1,.48f,.9f,.5f,0);
        dome=Shape(1,-.5f,0,-.49f,1,-.12f,.98f,.21f,.83f,.42f,.55f,.5f,0);
        body=Joint(root,"Body",0,0,0);
        for(int i=0;i<bone.Length;i++){
            var at=parents[i]<0?pivots[i]:pivots[i]-pivots[parents[i]];
            bone[i]=Joint(parents[i]<0?body:bone[parents[i]],"Joint "+i,at.x,at.y,at.z);
        }
        Transform spine=bone[0],head=bone[1],axe=bone[12];
        Piece(spine,cushion,Shirt,0,.30f,0,.49f,.56f,.335f);
        Piece(spine,cushion,Bib,0,.055f,0,.465f,.30f,.35f);
        Piece(spine,cushion,Bib,0,.29f,.148f,.34f,.28f,.075f);
        Piece(spine,cushion,Trim,0,.285f,.19f,.21f,.12f,.023f);
        Piece(spine,cushion,Boots,0,.115f,0,.48f,.075f,.367f);
        Piece(spine,cushion,Gold,0,.116f,.188f,.11f,.077f,.026f);
        Piece(head,oval,Hair,0,.18f,-.04f,.445f,.46f,.41f);
        Piece(head,cushion,Skin,0,.165f,.035f,.415f,.403f,.385f);
        Piece(head,oval,Hair,0,.044f,.106f,.408f,.265f,.34f);
        Piece(head,oval,Skin,0,.147f,.232f,.112f,.102f,.118f);
        Piece(head,dome,Hat,0,.398f,0,.515f,.285f,.49f);
        Piece(head,cushion,Hat,0,.296f,.054f,.546f,.066f,.568f);
        Piece(head,cushion,Gold,0,.422f,.008f,.095f,.25f,.495f);
        for(int i=0;i<2;i++){
            int side=i==0?1:-1;
            Piece(head,oval,Skin,side*.207f,.16f,.01f,.095f,.127f,.1f);
            Piece(head,oval,Dark,side*.082f,.202f,.22f,.038f,.059f,.034f);
            Piece(head,cushion,Hair,side*.092f,.262f,.216f,.091f,.024f,.027f,-side*8);
            Piece(head,oval,Boots,side*.056f,.091f,.258f,.14f,.07f,.06f,-side*16);
            Piece(spine,cushion,Bib,side*.145f,.485f,.125f,.078f,.251f,.107f,-side*10);
            Piece(spine,oval,Gold,side*.133f,.40f,.186f,.04f,.04f,.018f);
            Piece(bone[2+i],tube,Shirt,side*.012f,-.075f,0,.182f,.32f,.196f,side*8);
            Piece(bone[6+i],tube,Dark,0,-.012f,0,.186f,.06f,.194f);
            Piece(bone[6+i],tube,Skin,side*.012f,-.12f,0,.14f,.22f,.15f);
            Piece(bone[6+i],cushion,Boots,side*.024f,-.25f,.01f,.16f,.188f,.17f);
            Piece(bone[6+i],oval,Boots,-side*.05f,-.225f,.065f,.078f,.12f,.09f);
            Piece(bone[4+i],tube,Bib,0,-.155f,0,.213f,.40f,.25f);
            Piece(bone[8+i],tube,Bib,0,-.115f,0,.194f,.31f,.213f);
            Piece(bone[10+i],cushion,Boots,0,-.045f,.041f,.222f,.201f,.339f);
            Piece(bone[10+i],cushion,Dark,0,-.131f,.043f,.234f,.055f,.35f);
            Piece(bone[10+i],cushion,Gold,0,-.006f,.15f,.117f,.037f,.04f);
        }
        Piece(axe,cushion,Hair,0,0,.245f,.057f,.057f,.82f);
        Piece(axe,cushion,Dark,0,0,-.118f,.068f,.067f,.086f);
        Piece(axe,cushion,Gold,0,0,.45f,.063f,.063f,.052f);
        Piece(axe,cushion,Dark,0,.019f,.59f,.104f,.165f,.159f);
        Piece(axe,cushion,Trim,0,-.103f,.59f,.087f,.14f,.21f);
        Piece(axe,cushion,Trim,0,-.195f,.59f,.042f,.059f,.249f);
        Pose();
    }
    public void Act(byte kind){motion.Trigger(kind);}
    // Without news from the partner, running and jumping follow from the speed.
    public void Animate(float dt,bool synced,bool run,bool air){
        Vector3 moved=root.position-previous;previous=root.position;
        var v=dt<.001f || moved.sqrMagnitude>25?Vector3.zero:root.InverseTransformDirection(moved)/dt;
        motion.Step(dt,v.x,v.y,v.z,synced?run:v.x*v.x+v.z*v.z>121,synced?air:Mathf.Abs(v.y)>2);
        Pose();
    }
    void Pose(){
        body.localPosition=new Vector3(motion.side,motion.lift,0);
        for(int i=0;i<bone.Length;i++){
            var a=motion.pose[i];bone[i].localRotation=Quaternion.Euler(a.x,a.y,a.z);
        }
        var axe=bone[12];bool shown=motion.axe>.001f;
        if(axe.gameObject.activeSelf!=shown)axe.gameObject.SetActive(shown);
        axe.localScale=Vector3.one*motion.axe;
    }
    public void Release(){foreach(var o in owned)if(o)Object.Destroy(o);owned.Clear();}
}
