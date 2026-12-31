using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace DesertCommandUnity
{
    // Runtime bootstrap works with a deliberately empty build scene.
    public sealed class DesertCommand : MonoBehaviour
    {
        enum Kind { Infantry, APC, Tank, Artillery, Rocket, MobileAA, Aircraft, Command, Barracks, Factory, Airfield, Power, Supply, Defense, FixedAA }
        sealed class Spec {
            public string Name, Model; public int Cost; public float HP, Speed, Range, Damage, Reload, Radius, Size, Build, Arc, Splash;
            public bool Building, Air, AirOnly, CanAir; public Kind Producer;
            public Spec(string name,string model,int cost,float hp,float speed,float range,float damage,float reload,float radius,float size,float build,Kind producer,bool building=false,bool air=false,bool airOnly=false,bool canAir=false,float arc=0,float splash=0) {
                Name=name;Model=model;Cost=cost;HP=hp;Speed=speed;Range=range;Damage=damage;Reload=reload;Radius=radius;Size=size;Build=build;Producer=producer;Building=building;Air=air;AirOnly=airOnly;CanAir=canAir;Arc=arc;Splash=splash;
            }
        }
        static readonly Dictionary<Kind,Spec> Defs = new Dictionary<Kind,Spec>{
            {Kind.Infantry,new Spec("INFANTRY","infantry",260,75,5.4f,10,8,.7f,1.0f,1.8f,3,Kind.Barracks)},
            {Kind.APC,new Spec("APC","apc",480,105,8.5f,11.5f,13,.95f,1.7f,5.2f,4,Kind.Factory)},
            {Kind.Tank,new Spec("TANK","tank",700,150,5.8f,14,31,1.8f,2,6.4f,5,Kind.Factory)},
            {Kind.Artillery,new Spec("ARTILLERY","artillery",870,90,4.6f,23,45,3,2,6.4f,6,Kind.Factory,arc:8,splash:3.2f)},
            {Kind.Rocket,new Spec("ROCKETS","rocket",810,95,6.8f,19,35,2.65f,1.8f,5.7f,5.5f,Kind.Factory,arc:4,splash:2.8f)},
            {Kind.MobileAA,new Spec("MOBILE AA","mobileaa",760,110,7.1f,24,43,1.8f,1.8f,5.5f,5,Kind.Factory,airOnly:true,canAir:true,arc:2)},
            {Kind.Aircraft,new Spec("AIRCRAFT","aircraft",1100,125,14.5f,16,32,2.2f,1.8f,8,7,Kind.Airfield,air:true,canAir:true,splash:1.5f)},
            {Kind.Command,new Spec("COMMAND CENTER","command",0,750,0,0,0,0,5.4f,10,0,Kind.Command,true)},
            {Kind.Barracks,new Spec("BARRACKS","barracks",480,305,0,0,0,0,4,10,3,Kind.Command,true)},
            {Kind.Factory,new Spec("TANK FACTORY","factory",900,520,0,0,0,0,5.5f,12,5,Kind.Command,true)},
            {Kind.Airfield,new Spec("AIRFIELD","airfield",1200,530,0,0,0,0,7.1f,14,6,Kind.Command,true)},
            {Kind.Power,new Spec("POWER","power",500,360,0,0,0,0,4,9,4,Kind.Command,true)},
            {Kind.Supply,new Spec("SUPPLY","supply",620,365,0,0,0,0,4.1f,9,4.5f,Kind.Command,true)},
            {Kind.Defense,new Spec("GROUND DEFENSE","defense",580,300,0,17,19,1.25f,2.7f,5,3.5f,Kind.Command,true)},
            {Kind.FixedAA,new Spec("AIR DEFENSE","aa",720,330,0,26,43,1.5f,3,6,4,Kind.Command,true,airOnly:true,canAir:true,arc:2)}
        };
        static readonly Kind[] UnitKinds={Kind.Infantry,Kind.APC,Kind.Tank,Kind.Artillery,Kind.Rocket,Kind.MobileAA,Kind.Aircraft};
        static readonly Kind[] BuildKinds={Kind.Barracks,Kind.Factory,Kind.Airfield,Kind.Power,Kind.Supply,Kind.Defense,Kind.FixedAA};
        static readonly string[] Factions={"EGYPT","ISRAEL","USA"};
        static readonly Color[] TeamColors={new Color(.55f,.91f,.62f),new Color(1,.42f,.31f)};
        static readonly Color[] CamoTints={new Color(1,.86f,.66f),new Color(.67f,.73f,.64f),new Color(.65f,.78f,.61f)};
        sealed class Actor {
            public Kind Kind; public Spec D; public GameObject Root, Visual; public int Team; public float HP, Cooldown, BuildLeft, Repath, Dust;
            public Vector3 Goal; public bool Ordered, Dead, Moving; public Actor Target; public List<Vector3> Route=new List<Vector3>(); public int Waypoint;
            public Transform Turret, Radar; public Transform[] Wheels=Array.Empty<Transform>(); public LineRenderer Ring;
            public Quaternion TurretBase; public Animator Animator; public AnimationClip Idle, Walk; public PlayableGraph Graph; public bool WalkPlaying;
        }
        sealed class Order { public Actor Producer; public Kind Kind; public float Left; }
        sealed class Shot { public GameObject Root; public Vector3 Start, End; public Actor Target; public int Team; public float Damage,Splash,Arc,Travel,T; }
        readonly List<Actor> actors=new List<Actor>(); readonly List<Actor> selected=new List<Actor>(); readonly List<Order> queues=new List<Order>(); readonly List<Shot> shots=new List<Shot>();
        readonly Dictionary<string,GameObject> models=new Dictionary<string,GameObject>();
        readonly Dictionary<string,Material> painted=new Dictionary<string,Material>();
        readonly System.Random random=new System.Random(483);
        readonly int[] credits={3200,3200}; readonly Texture2D[] flags=new Texture2D[3]; readonly Texture2D[] camo=new Texture2D[3];
        readonly AudioClip[] audio=new AudioClip[3];
        const float Limit=77, Cell=2.5f; const int Grid=64;
        bool[,] blocked=new bool[Grid,Grid];
        int player=0,enemy=2,difficulty=1,quality=1; bool unlimited,started,ended,won,paused,buildTab,creditsPage;
        Camera cam; Light sun; GameObject map, battle; Vector3 focus=new Vector3(-43,0,42); float zoom=28;
        Material solid, groundMat, fxMat, ringMat; Texture2D white; string status="Select an army to begin"; float time,income,ai,aiBuild;
        Kind? placement; Vector3 placeAt; GameObject ghost; bool placeValid; Material ghostMat;
        Vector2 press,prev; bool holding,dragging,pointerWorld; float lastPinch; bool pinch; Rect miniMap;
        float SW=1600,SH=800,scale=1; Vector2 creditsScroll; GUIStyle lab,small,header,button,price,body;
        readonly Color panel=new Color(.045f,.075f,.07f,.94f), panel2=new Color(.10f,.15f,.13f,.95f), accent=new Color(.78f,.80f,.56f);
        int fxCount; AudioSource uiAudio;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { if (FindFirstObjectByType<DesertCommand>()==null) new GameObject("Desert Command").AddComponent<DesertCommand>(); }

        void Awake() {
            Application.targetFrameRate=45; Screen.sleepTimeout=SleepTimeout.NeverSleep;
            Screen.orientation=ScreenOrientation.LandscapeLeft; Application.runInBackground=false;
            white=Texture2D.whiteTexture;
            for(int i=0;i<3;i++){flags[i]=Resources.Load<Texture2D>("Flags/flag"+i);camo[i]=Resources.Load<Texture2D>("Flags/camo"+i);}
            audio[0]=Resources.Load<AudioClip>("Audio/sfx_cannon");audio[1]=Resources.Load<AudioClip>("Audio/sfx_impact");audio[2]=Resources.Load<AudioClip>("Audio/sfx_burst");
            solid=Resources.Load<Material>("Materials/Solid"); groundMat=Resources.Load<Material>("Materials/Ground"); fxMat=Resources.Load<Material>("Materials/Particles");ringMat=Resources.Load<Material>("Materials/Ring");
            if(!solid)solid=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            if(!ringMat)ringMat=new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            cam=new GameObject("RTS Camera").AddComponent<Camera>();cam.tag="MainCamera";cam.orthographic=true;cam.nearClipPlane=.2f;cam.farClipPlane=260;cam.backgroundColor=new Color(.60f,.66f,.67f);cam.clearFlags=CameraClearFlags.SolidColor;cam.allowHDR=true;cam.gameObject.AddComponent<AudioListener>();
            sun=new GameObject("Desert sun").AddComponent<Light>();sun.type=LightType.Directional;sun.transform.rotation=Quaternion.Euler(47,-37,0);sun.color=new Color(1,.92f,.78f);sun.intensity=1.2f;sun.shadows=LightShadows.Soft;sun.shadowStrength=.82f;sun.shadowNormalBias=.32f;
            RenderSettings.ambientMode=AmbientMode.Trilight;RenderSettings.ambientSkyColor=new Color(.56f,.63f,.7f);RenderSettings.ambientEquatorColor=new Color(.48f,.45f,.39f);RenderSettings.ambientGroundColor=new Color(.28f,.25f,.20f);RenderSettings.ambientIntensity=1.0f;
            uiAudio=gameObject.AddComponent<AudioSource>();uiAudio.spatialBlend=0;
            MakeMap(); UpdateCamera();
        }
        Material ColorMat(Color color){ var m=new Material(solid);m.color=color;return m; }
        GameObject Primitive(PrimitiveType type,Transform parent,Vector3 pos,Vector3 size,Material mat) {
            var go=GameObject.CreatePrimitive(type);go.transform.SetParent(parent,false);go.transform.localPosition=pos;go.transform.localScale=size;
            if(go.TryGetComponent<Collider>(out var co)) Destroy(co);
            go.GetComponent<Renderer>().sharedMaterial=mat;return go;
        }
        void MakeMap() {
            map=new GameObject("160m desert battlefield"); 
            var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);ground.name="Surveyed desert ground";ground.transform.SetParent(map.transform);ground.transform.localScale=new Vector3(16,1,16);
            ground.GetComponent<Renderer>().sharedMaterial=groundMat?groundMat:ColorMat(new Color(.64f,.50f,.32f));
            var road=ColorMat(new Color(.39f,.33f,.25f)); if(groundMat){road.CopyPropertiesFromMaterial(groundMat);road.SetColor("_BaseColor",new Color(.73f,.68f,.60f));}
            // Two wide base hardstands and a diagonal route; low elevation avoids z-fighting.
            var pad=ColorMat(new Color(.44f,.43f,.39f));
            foreach(int s in new[]{-1,1}) Primitive(PrimitiveType.Cube,map.transform,new Vector3(s*43,.02f,-s*43),new Vector3(32,.03f,29),pad);
            for(int i=0;i<18;i++){float t=(i+.5f)/18f;Vector3 p=Vector3.Lerp(new Vector3(-44,.045f,40),new Vector3(44,.045f,-40),t);p.x+=Mathf.Sin(t*Mathf.PI*2)*3; var r=Primitive(PrimitiveType.Cube,map.transform,p,new Vector3(5.4f,.014f,7.6f),road);r.transform.rotation=Quaternion.Euler(0,-47,0);}
            var stones=new[]{ColorMat(new Color(.39f,.35f,.27f)),ColorMat(new Color(.55f,.49f,.37f)),ColorMat(new Color(.70f,.59f,.43f))};
            // Scatter non-colliding weathered rock meshes, keeping base sites and travel lane clear.
            var rockMesh=RockMesh();
            for(int i=0;i<170;i++){
                float x=Rand(-77,77),z=Rand(-77,77);
                if(Mathf.Abs(x+z)<6||Vector2.Distance(new Vector2(x,z),new Vector2(-43,43))<23||Vector2.Distance(new Vector2(x,z),new Vector2(43,-43))<23)continue;
                var r=new GameObject("Eroded rock");r.transform.SetParent(map.transform);r.transform.position=new Vector3(x,0,z);float q=Rand(.22f,1.05f);r.transform.localScale=new Vector3(q*Rand(.75f,1.55f),q*Rand(.45f,1.0f),q);r.transform.rotation=Quaternion.Euler(0,Rand(0,360),0);
                r.AddComponent<MeshFilter>().sharedMesh=rockMesh;r.AddComponent<MeshRenderer>().sharedMaterial=stones[i%3];
            }
        }
        Mesh RockMesh(){
            var points=new List<Vector3>();int seg=8;
            for(int j=0;j<3;j++)for(int i=0;i<seg;i++){float a=i*Mathf.PI*2/seg+j*.17f,rad=j==0?.8f:j==1?1:.48f;points.Add(new Vector3(Mathf.Cos(a)*rad*Rand(.76f,1.21f),j*.42f+Rand(0,.12f),Mathf.Sin(a)*rad*Rand(.76f,1.22f)));}
            points.Add(new Vector3(.11f,1.05f,-.1f));var ix=new List<int>();
            for(int j=0;j<2;j++)for(int i=0;i<seg;i++){int a=j*seg+i,b=j*seg+(i+1)%seg,c=a+seg,d=b+seg;ix.AddRange(new[]{a,c,b,b,c,d});}
            for(int i=0;i<seg;i++)ix.AddRange(new[]{2*seg+i,3*seg,2*seg+(i+1)%seg});var m=new Mesh{name="Eroded stone"};m.SetVertices(points);m.SetTriangles(ix,0);m.RecalculateNormals();m.RecalculateBounds();return m;
        }
        float Rand(float a,float b)=>a+(b-a)*(float)random.NextDouble();
        int Faction(int team)=>team==0?player:enemy;
        string ModelName(Kind k,int team){
            if(k==Kind.Aircraft)return "aircraft_"+Faction(team);
            string key=Defs[k].Model;
            if(quality==2&&(k==Kind.Tank||k==Kind.Artillery||k==Kind.Rocket||k==Kind.MobileAA))return key+"_close";
            return key;
        }
        GameObject GetModel(string key){
            if(!models.TryGetValue(key,out var p)){p=Resources.Load<GameObject>("Models/"+key);models[key]=p;}
            return p;
        }
        static Bounds ModelBounds(GameObject go){
            var r=go.GetComponentsInChildren<Renderer>(false);Bounds b=new Bounds(go.transform.position,Vector3.zero);bool any=false;
            foreach(var m in r){if(m is ParticleSystemRenderer||m is LineRenderer)continue;if(!any){b=m.bounds;any=true;}else b.Encapsulate(m.bounds);}
            return b;
        }
        static Transform FindNamed(GameObject go,string name){
            foreach(var t in go.GetComponentsInChildren<Transform>(true))if(t.name.Equals(name,StringComparison.OrdinalIgnoreCase))return t;
            return null;
        }
        GameObject Visual(Kind k,int team,Transform parent,bool preview=false){
            Spec d=Defs[k];var prefab=GetModel(ModelName(k,team));if(!prefab)throw new InvalidOperationException("Missing model "+ModelName(k,team));
            var wrapper=new GameObject(d.Name+" model");wrapper.transform.SetParent(parent,false);
            var g=Instantiate(prefab,wrapper.transform,false);g.transform.localPosition=Vector3.zero;g.transform.localRotation=Quaternion.identity;
            foreach(var t in g.GetComponentsInChildren<Transform>(true)){
                string n=t.name.ToLowerInvariant();
                if(n.Contains("flash")||n.Contains("smoke")||n.Contains("flame")||n.StartsWith("blast")||(d.Air&&(n.StartsWith("gear_")||n.StartsWith("wheel_")))) t.gameObject.SetActive(false);
            }
            foreach(var col in g.GetComponentsInChildren<Collider>(true))col.enabled=false;
            Bounds b=ModelBounds(g);float current=k==Kind.Infantry?1.7922f:Mathf.Max(b.size.x,b.size.z);float factor=d.Size/Mathf.Max(.01f,current);
            wrapper.transform.localScale=Vector3.one*factor;
            if(k!=Kind.Infantry){b=ModelBounds(g);g.transform.position+=new Vector3(wrapper.transform.position.x-b.center.x,wrapper.transform.position.y-b.min.y,wrapper.transform.position.z-b.center.z);}
            if(preview)return wrapper;
            foreach(var rr in g.GetComponentsInChildren<Renderer>(false)){
                var ms=rr.sharedMaterials;string node=rr.name.ToLowerInvariant();
                for(int i=0;i<ms.Length;i++){
                    var old=ms[i];if(!old)continue;
                    string n=old.name.ToLowerInvariant();
                    if(d.Building||n.Contains("rubber")||n.Contains("glass")||n.Contains("tire")||n.Contains("tyre")||n.Contains("track")||n.Contains("wheel")||node.Contains("wheel")||node.Contains("track"))continue;
                    bool isArmor=n.Contains("hull")||n.Contains("armor")||n.Contains("armour")||n.Contains("paint_olive")||n.Contains("paint_tan")||n.Contains("paint_grey")||n.Contains("paint_darkgrey")||n.Contains("paint_lightgrey")||n.Contains("camo");
                    if(!isArmor)continue;
                    string id=old.GetInstanceID()+":"+Faction(team);
                    if(!painted.TryGetValue(id,out Material m)){
                        var template=Resources.Load<Material>("Materials/Camo"+Faction(team));
                        m=template?new Material(template):new Material(old);
                        var tint=CamoTints[Faction(team)];
                        Color source=old.HasProperty("baseColorFactor")?(Color)old.GetVector("baseColorFactor"):old.HasProperty("_BaseColor")?old.GetColor("_BaseColor"):Color.white;
                        if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",source*tint);
                        if(m.HasProperty("baseColorFactor"))m.SetVector("baseColorFactor",source*tint);
                        if(template){
                            Texture tx=old.HasProperty("baseColorTexture")?old.GetTexture("baseColorTexture"):old.HasProperty("_BaseMap")?old.GetTexture("_BaseMap"):null;
                            if(tx)m.SetTexture("_BaseMap",tx);
                            if(old.HasProperty("metallicFactor"))m.SetFloat("_Metallic",Mathf.Clamp01(old.GetFloat("metallicFactor")*.6f));
                            if(old.HasProperty("roughnessFactor"))m.SetFloat("_Smoothness",Mathf.Clamp(1-old.GetFloat("roughnessFactor"),.08f,.45f));
                        }
                        painted[id]=m;
                    }
                    ms[i]=m;
                }
                rr.sharedMaterials=ms;
            }
            return wrapper;
        }
        Actor Spawn(Kind kind,int team,Vector3 point,bool constructing=false){
            var d=Defs[kind];var root=new GameObject((team==0?"Allied ":"Hostile ")+d.Name);root.transform.SetParent(battle.transform);root.transform.position=point+Vector3.up*(d.Air?7.5f:0);
            var a=new Actor{Kind=kind,D=d,Team=team,Root=root,HP=d.HP,Goal=root.transform.position,Cooldown=Rand(.1f,.6f),BuildLeft=constructing?d.Build:0};
            a.Visual=Visual(kind,team,root.transform); a.Turret=FindNamed(a.Visual,"Turret")??FindNamed(a.Visual,"Launcher_Base")??FindNamed(a.Visual,"AATurret")??FindNamed(a.Visual,"DefenseTurret");
            if(a.Turret)a.TurretBase=a.Turret.localRotation;
            a.Radar=FindNamed(a.Visual,"Search_Radar");a.Wheels=a.Visual.GetComponentsInChildren<Transform>(false).Where(t=>t.name.StartsWith("Wheel_",StringComparison.OrdinalIgnoreCase)||t.name.StartsWith("Roadwheel",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(kind==Kind.Infantry){a.Animator=a.Visual.GetComponentInChildren<Animator>();var clips=Resources.LoadAll<AnimationClip>("Models/infantry");a.Idle=clips.FirstOrDefault(c=>c.name.IndexOf("Idle",StringComparison.OrdinalIgnoreCase)>=0);a.Walk=clips.FirstOrDefault(c=>c.name.IndexOf("Walk",StringComparison.OrdinalIgnoreCase)>=0);PlayInfantry(a,false,true);}
            a.Ring=MakeRing(root.transform,d.Radius,TeamColors[team]);a.Ring.enabled=false;
            if(d.Building){AddFlag(root.transform,team,d.Size);if(kind==Kind.Airfield){var m=GetModel("helipad");if(m){var runway=Instantiate(m,root.transform,false);runway.transform.localPosition=new Vector3(0,0,-7);runway.transform.localScale=Vector3.one*.38f;}}}
            if(kind==Kind.Factory){var nameplate=Primitive(PrimitiveType.Cube,root.transform,new Vector3(0,.12f,-5),new Vector3(7,.10f,3),ColorMat(new Color(.36f,.35f,.30f)));nameplate.name="Factory service ramp";}
            if(a.BuildLeft>0){a.Visual.transform.localScale*=.12f;a.HP=d.HP*.4f;}
            actors.Add(a);if(d.Building)RebuildGrid();return a;
        }
        void PlayInfantry(Actor a,bool walking,bool force=false){
            if(!a.Animator||(!force&&a.WalkPlaying==walking))return;var clip=walking?a.Walk:a.Idle;if(!clip)return;
            if(a.Graph.IsValid())a.Graph.Destroy();a.Graph=PlayableGraph.Create("Infantry motion");a.Graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var playable=AnimationClipPlayable.Create(a.Graph,clip);playable.SetApplyFootIK(false);var output=AnimationPlayableOutput.Create(a.Graph,"Infantry",a.Animator);output.SetSourcePlayable(playable);a.Graph.Play();a.WalkPlaying=walking;
        }
        LineRenderer MakeRing(Transform t,float radius,Color c){
            var g=new GameObject("Selection");g.transform.SetParent(t,false);g.transform.localPosition=new Vector3(0,.10f,0);var r=g.AddComponent<LineRenderer>();r.useWorldSpace=false;r.loop=true;r.positionCount=48;r.widthMultiplier=.075f;r.sharedMaterial=ringMat;r.startColor=r.endColor=c;r.alignment=LineAlignment.View;r.shadowCastingMode=ShadowCastingMode.Off;
            for(int i=0;i<48;i++){float a=i*2*Mathf.PI/48;r.SetPosition(i,new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius));}return r;
        }
        void AddFlag(Transform parent,int team,float size){
            var pole=Primitive(PrimitiveType.Cylinder,parent,new Vector3(-size*.31f,2.1f,size*.28f),new Vector3(.07f,2.1f,.07f),ColorMat(new Color(.38f,.42f,.39f)));
            var flag=new GameObject("National flag");flag.transform.SetParent(parent,false);flag.transform.localPosition=new Vector3(-size*.31f+.65f,4.0f,size*.28f);var sr=flag.AddComponent<SpriteRenderer>();
            var tx=flags[Faction(team)];if(tx){sr.sprite=Sprite.Create(tx,new Rect(0,0,tx.width,tx.height),new Vector2(.5f,.5f),tx.width/1.4f);sr.sortingOrder=1;}
            flag.transform.rotation=Quaternion.Euler(0,35,0);
        }
        void NewMatch(){
            ClearBattle();battle=new GameObject("Battle");started=true;ended=paused=false;creditsPage=false;placement=null;credits[0]=3200;credits[1]=difficulty==2?4100:difficulty==0?2200:3200;selected.Clear();time=0;income=0;ai=3;aiBuild=16;zoom=28;focus=new Vector3(-43,0,43);
            Application.targetFrameRate=quality==0?30:45;sun.shadows=quality==0?LightShadows.Hard:LightShadows.Soft; if(GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipeline){pipeline.renderScale=quality==0?.72f:quality==1?.90f:1f; pipeline.shadowDistance=quality==0?48:quality==1?72:95; pipeline.msaaSampleCount=quality==0?1:2;}
            for(int team=0;team<2;team++){
                float s=team==0?1:-1;Vector3 at=new Vector3(-43*s,0,43*s);
                Spawn(Kind.Command,team,at);Spawn(Kind.Factory,team,at+new Vector3(12*s,0,0));Spawn(Kind.Barracks,team,at+new Vector3(-12*s,0,0));Spawn(Kind.Power,team,at+new Vector3(-7*s,0,12*s));Spawn(Kind.Supply,team,at+new Vector3(7*s,0,12*s));Spawn(Kind.Airfield,team,at+new Vector3(-7*s,0,-14*s));
                for(int i=0;i<UnitKinds.Length;i++){var k=UnitKinds[i];if(difficulty==0&&team==1&&i>3)break;Vector3 pos=at+new Vector3((12+i%3*5)*s,0,(-12-i/3*5)*s);Spawn(k,team,pos);if(k==Kind.Infantry){Spawn(k,team,pos+new Vector3(-1.8f*s,0,-2*s));Spawn(k,team,pos+new Vector3(1.8f*s,0,-2*s));}}
            }
            status="Build your army. Destroy the enemy command center.";UpdateCamera();
        }
        void ClearBattle(){CancelBuild();foreach(var a in actors)if(a.Graph.IsValid())a.Graph.Destroy();actors.Clear();selected.Clear();queues.Clear();shots.Clear();if(battle)Destroy(battle);battle=null;}
        void OnDestroy(){foreach(var a in actors)if(a.Graph.IsValid())a.Graph.Destroy();}
        int Count(Kind k,int t)=>actors.Count(a=>!a.Dead&&a.Team==t&&a.Kind==k&&a.BuildLeft<=0);
        Actor HQ(int t)=>actors.FirstOrDefault(a=>!a.Dead&&a.Team==t&&a.Kind==Kind.Command);
        bool Spend(int team,int cost){if(team==0&&unlimited)return true;if(credits[team]<cost)return false;credits[team]-=cost;return true;}
        int Cost(Kind k,int team){int c=Defs[k].Cost;if(Faction(team)==0&&(k==Kind.Infantry||k==Kind.Supply))c=(int)(c*.88f);if(Faction(team)==2&&k==Kind.Aircraft)c=(int)(c*.90f);return c;}
        int UnitCount(int team)=>actors.Count(a=>!a.Dead&&!a.D.Building&&a.Team==team)+queues.Count(q=>q.Producer.Team==team);
        void Train(Kind k,int team){
            var facilities=actors.Where(a=>!a.Dead&&a.Team==team&&a.Kind==Defs[k].Producer&&a.BuildLeft<=0).OrderBy(a=>queues.Count(q=>q.Producer==a)).ToArray();
            if(facilities.Length==0){if(team==0)status="Construct "+Defs[Defs[k].Producer].Name+" first.";return;}
            int cap=team==0?(quality==0?16:quality==1?20:24):(difficulty==0?10:difficulty==1?17:quality==0?16:22);
            if(UnitCount(team)>=cap){if(team==0)status="Army capacity reached ("+cap+").";return;}
            var p=facilities[0];if(queues.Count(q=>q.Producer==p)>=5)return;
            if(!Spend(team,Cost(k,team))){if(team==0)status="Not enough funds.";return;}
            queues.Add(new Order{Producer=p,Kind=k,Left=Defs[k].Build*(team==1?(difficulty==2?.82f:difficulty==0?1.4f:1):1)});
            if(team==0)status=Defs[k].Name+" queued.";
        }
        bool Valid(Kind k,Vector3 p,int team){
            var d=Defs[k];if(Mathf.Abs(p.x)>Limit-d.Radius||Mathf.Abs(p.z)>Limit-d.Radius)return false;
            var h=HQ(team);if(h==null||FlatDistance(p,h.Root.transform.position)>38)return false;
            return !actors.Any(a=>!a.Dead&&!a.D.Air&&FlatDistance(p,a.Root.transform.position)<a.D.Radius+d.Radius+1.0f);
        }
        void BeginBuild(Kind k){CancelBuild();if(HQ(0)==null)return;if(!unlimited&&credits[0]<Cost(k,0)){status="Not enough funds.";return;}placement=k;placeAt=focus;ghost=new GameObject("Placement preview");ghost.transform.SetParent(battle.transform);var v=Visual(k,0,ghost.transform,true);ghostMat=new Material(Resources.Load<Material>("Materials/Ghost")??solid);ghostMat.SetFloat("_Surface",1);ghostMat.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);ghostMat.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);ghostMat.SetFloat("_ZWrite",0);ghostMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");ghostMat.renderQueue=3000;foreach(var r in v.GetComponentsInChildren<Renderer>())r.sharedMaterials=Enumerable.Repeat(ghostMat,r.sharedMaterials.Length).ToArray();SetPlacement(focus);status="Tap ground to position, then confirm.";}
        void SetPlacement(Vector3 point){if(!placement.HasValue)return;placeAt=new Vector3(Mathf.Round(point.x),0,Mathf.Round(point.z));placeValid=Valid(placement.Value,placeAt,0);if(ghost)ghost.transform.position=placeAt;if(ghostMat)ghostMat.SetColor("_BaseColor",placeValid?new Color(.24f,1,.4f,.5f):new Color(1,.15f,.12f,.5f));}
        void ConfirmBuild(){if(!placement.HasValue||!placeValid)return;Kind k=placement.Value;if(!Spend(0,Cost(k,0))){status="Not enough funds.";return;}Spawn(k,0,placeAt,true);CancelBuild();status=Defs[k].Name+" under construction.";}
        void CancelBuild(){placement=null;if(ghost)Destroy(ghost);if(ghostMat)Destroy(ghostMat);ghost=null;ghostMat=null;}
        static float FlatDistance(Vector3 a,Vector3 b){a.y=b.y=0;return Vector3.Distance(a,b);}
        static int ClampCell(float x)=>Mathf.Clamp(Mathf.FloorToInt((x+80)/Cell),0,Grid-1);
        static int ID(int x,int z)=>z*Grid+x;
        static Vector3 Point(int p)=>new Vector3((p%Grid+.5f)*Cell-80,0,(p/Grid+.5f)*Cell-80);
        void RebuildGrid(){Array.Clear(blocked,0,blocked.Length);foreach(var a in actors)if(a.D.Building&&!a.Dead){var p=a.Root.transform.position;float r=a.D.Radius+1;for(int x=ClampCell(p.x-r);x<=ClampCell(p.x+r);x++)for(int z=ClampCell(p.z-r);z<=ClampCell(p.z+r);z++)if(FlatDistance(Point(ID(x,z)),p)<r)blocked[x,z]=true;}}
        int NearestFree(Vector3 p){int x=ClampCell(p.x),z=ClampCell(p.z);if(!blocked[x,z])return ID(x,z);for(int r=1;r<12;r++)for(int i=-r;i<=r;i++)for(int j=-r;j<=r;j++){if(Mathf.Abs(i)!=r&&Mathf.Abs(j)!=r)continue;int a=x+i,b=z+j;if(a>=0&&a<Grid&&b>=0&&b<Grid&&!blocked[a,b])return ID(a,b);}return ID(x,z);}
        List<Vector3> Path(Vector3 from,Vector3 to){
            int start=NearestFree(from),goal=NearestFree(to);var open=new List<int>{start};var prev=new int[Grid*Grid];var dist=new float[Grid*Grid];var visited=new bool[Grid*Grid];Array.Fill(prev,-1);Array.Fill(dist,float.PositiveInfinity);dist[start]=0;
            for(int count=0;open.Count>0&&count<1800;count++){
                int best=0;float score=float.PositiveInfinity;for(int i=0;i<open.Count;i++){float f=dist[open[i]]+FlatDistance(Point(open[i]),Point(goal));if(f<score){score=f;best=i;}}
                int p=open[best];open.RemoveAt(best);if(p==goal)break;visited[p]=true;int px=p%Grid,pz=p/Grid;
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++){if(dx==0&&dz==0)continue;int x=px+dx,z=pz+dz;if(x<0||z<0||x>=Grid||z>=Grid||blocked[x,z]||(dx!=0&&dz!=0&&(blocked[px+dx,pz]||blocked[px,pz+dz])))continue;int id=ID(x,z);if(visited[id])continue;float g=dist[p]+(dx!=0&&dz!=0?Cell*1.414f:Cell);if(g>=dist[id])continue;dist[id]=g;prev[id]=p;if(!open.Contains(id))open.Add(id);}
            }
            var result=new List<Vector3>();if(start==goal){result.Add(Point(goal));return result;}if(prev[goal]<0){return result;}
            for(int p=goal;p!=start&&p>=0;p=prev[p])result.Add(Point(p));result.Reverse();return result;
        }
        void SetGoal(Actor a,Vector3 p,bool ordered){if(a.Dead||a.D.Building)return;p.x=Mathf.Clamp(p.x,-Limit,Limit);p.z=Mathf.Clamp(p.z,-Limit,Limit);p.y=a.D.Air?7.5f:0;a.Goal=p;a.Ordered=ordered;a.Waypoint=0;a.Route=a.D.Air?new List<Vector3>{p}:Path(a.Root.transform.position,p);}
        bool CanTarget(Actor a,Actor b)=>a!=b&&!b.Dead&&a.Team!=b.Team&&(a.D.AirOnly?b.D.Air:!b.D.Air||a.D.CanAir);
        Actor Closest(Actor a,float range){Actor result=null;float best=range;foreach(var b in actors){if(!CanTarget(a,b))continue;float d=FlatDistance(a.Root.transform.position,b.Root.transform.position)-b.D.Radius;if(d<best){best=d;result=b;}}return result;}
        void MoveActor(Actor a,float dt){
            if(a.D.Building)return;var tr=a.Root.transform;Vector3 p=tr.position;
            if(a.Waypoint>=a.Route.Count){if(a.D.Air){float ang=time*.25f+a.Root.GetInstanceID()*.01f;Vector3 offset=new Vector3(Mathf.Cos(ang)*4,0,Mathf.Sin(ang)*4);Vector3 t=a.Goal+offset;tr.position=Vector3.MoveTowards(p,t,a.D.Speed*.45f*dt);Vector3 dir=t-p;dir.y=0;if(dir.sqrMagnitude>.2f)tr.rotation=Quaternion.RotateTowards(tr.rotation,Quaternion.LookRotation(dir),100*dt);}a.Moving=a.D.Air;if(a.Kind==Kind.Infantry)PlayInfantry(a,false);return;}
            Vector3 target=a.Route[a.Waypoint];target.y=a.D.Air?7.5f:0;Vector3 delta=target-p;
            if(delta.magnitude<.36f){a.Waypoint++;return;}
            Vector3 direction=delta.normalized;
            foreach(var b in actors){if(b==a||b.Dead||b.D.Building||b.D.Air!=a.D.Air)continue;Vector3 separation=p-b.Root.transform.position;separation.y=0;float d=separation.magnitude;float want=(a.D.Radius+b.D.Radius)*.65f;if(d>0.05f&&d<want)direction+=separation/d*(want-d)*.38f;}
            Vector3 step=direction.normalized*Mathf.Min(delta.magnitude,a.D.Speed*dt);step.y=0;var np=p+step;
            if(!a.D.Air&&blocked[ClampCell(np.x),ClampCell(np.z)]&&!blocked[ClampCell(p.x),ClampCell(p.z)])np=p;
            tr.position=np;a.Moving=true;if(direction.sqrMagnitude>.01f){direction.y=0;tr.rotation=Quaternion.RotateTowards(tr.rotation,Quaternion.LookRotation(direction),a.D.Air?95*dt:170*dt);}
            foreach(var wheel in a.Wheels)wheel.Rotate(Vector3.right,a.D.Speed*dt*70,Space.Self);
            if(a.Kind==Kind.Infantry)PlayInfantry(a,true);
            a.Dust-=dt;if(a.Dust<=0&&!a.D.Air&&a.Kind!=Kind.Infantry){a.Dust=.45f;Puff(p+Vector3.up*.25f,new Color(.65f,.49f,.29f,.36f),.85f,.7f,3);}
        }
        void Fight(Actor a,float dt){
            if(a.BuildLeft>0||a.D.Range<=0)return;a.Cooldown-=dt;a.Repath-=dt;
            if(a.Radar)a.Radar.Rotate(Vector3.up,90*dt,Space.Self);
            if(a.Target!=null&&!CanTarget(a,a.Target))a.Target=null;
            Actor nearby=Closest(a,a.D.Range);
            Actor victim=a.Target??nearby;
            if(victim==null){if(!a.D.Building)MoveActor(a,dt);return;}
            float distance=FlatDistance(a.Root.transform.position,victim.Root.transform.position)-victim.D.Radius;
            if(distance>a.D.Range){
                if(!a.D.Building){if(a.Target!=null&&a.Repath<=0){a.Repath=.65f;Vector3 off=a.Root.transform.position-victim.Root.transform.position;off.y=0;off=off.sqrMagnitude<.1f?Vector3.forward:off.normalized;SetGoal(a,victim.Root.transform.position+off*(a.D.Range*.76f+victim.D.Radius),true);}MoveActor(a,dt);}return;
            }
            if(a.Ordered&&a.Target==null&&a.Waypoint<a.Route.Count){MoveActor(a,dt);return;}
            if(a.D.Air)MoveActor(a,dt);else if(a.Kind==Kind.Infantry)PlayInfantry(a,false);
            var dir=victim.Root.transform.position-a.Root.transform.position;dir.y=0;
            if(dir.sqrMagnitude>.02f){
                if(a.Turret){var aim=Quaternion.LookRotation(dir);a.Turret.rotation=Quaternion.RotateTowards(a.Turret.rotation,aim,130*dt);}
                else if(!a.D.Building&&!a.D.Air)a.Root.transform.rotation=Quaternion.RotateTowards(a.Root.transform.rotation,Quaternion.LookRotation(dir),180*dt);
            }
            if(a.Cooldown<=0){a.Cooldown=a.D.Reload;Fire(a,victim);}
        }
        void Fire(Actor a,Actor b){
            Vector3 start=a.Root.transform.position+Vector3.up*(a.D.Air?.3f:a.D.Building?2.2f:1.0f);Vector3 end=b.Root.transform.position+Vector3.up*(b.D.Air?.2f:1.0f);Vector3 dir=(end-start).normalized;start+=dir*(a.D.Building?1.3f:a.D.Radius*.85f);
            var s=new Shot{Team=a.Team,Target=b,Start=start,End=end,Damage=a.D.Damage*(Faction(a.Team)==1&&a.Kind==Kind.Tank?1.12f:Faction(a.Team)==2&&a.D.Air?1.1f:1),Splash=a.D.Splash,Arc=a.D.Arc,Travel=Mathf.Clamp(Vector3.Distance(start,end)/(a.D.Arc>2?25:62),.12f,1.55f)};
            s.Root=Primitive(PrimitiveType.Sphere,battle.transform,start,new Vector3(.12f,.12f,.44f),ringMat);shots.Add(s);Puff(start,new Color(1,.65f,.17f,.9f),.55f,.17f,2);PlayCue(a.Kind==Kind.Infantry||a.Kind==Kind.APC||a.Kind==Kind.MobileAA?2:0,start,.33f);
        }
        void TickShots(float dt){
            for(int i=shots.Count-1;i>=0;i--){var s=shots[i];s.T+=dt;float p=Mathf.Clamp01(s.T/s.Travel);if(s.Target!=null&&!s.Target.Dead)s.End=s.Target.Root.transform.position+Vector3.up*.9f;Vector3 next=Vector3.Lerp(s.Start,s.End,p)+Vector3.up*(4*p*(1-p)*s.Arc);if(s.Root){var dir=next-s.Root.transform.position;s.Root.transform.position=next;if(dir.sqrMagnitude>.0001f)s.Root.transform.rotation=Quaternion.LookRotation(dir);}
                if(p<1)continue;if(s.Root)Destroy(s.Root);
                if(s.Target!=null&&!s.Target.Dead)Damage(s.Target,s.Damage);
                if(s.Splash>0)foreach(var a in actors.ToArray())if(!a.Dead&&a.Team!=s.Team&&a!=s.Target&&!a.D.Air&&FlatDistance(a.Root.transform.position,s.End)<s.Splash)Damage(a,s.Damage*.45f);
                Puff(s.End,new Color(1,.55f,.12f,.8f),.75f,.28f,5);Puff(s.End,new Color(.26f,.24f,.20f,.7f),1.1f,1.25f,6);PlayCue(1,s.End,.27f);shots.RemoveAt(i);}
        }
        void Damage(Actor a,float v){if(a.Dead)return;a.HP-=v;if(a.HP>0)return;a.Dead=true;selected.Remove(a);if(a.Graph.IsValid())a.Graph.Destroy();queues.RemoveAll(q=>q.Producer==a);Puff(a.Root.transform.position+Vector3.up*.6f,new Color(1,.46f,.09f,1),a.D.Radius*1.4f,.5f,13);Puff(a.Root.transform.position,new Color(.16f,.14f,.11f,.74f),a.D.Radius*1.4f,2.5f,20);PlayCue(1,a.Root.transform.position,.74f);Destroy(a.Root);if(a.D.Building)RebuildGrid();if(a.Kind==Kind.Command){ended=true;won=a.Team==1;paused=false;CancelBuild();status=won?"VICTORY — enemy command center destroyed":"DEFEAT — your command center was lost";}}
        void Puff(Vector3 p,Color color,float size,float duration,int count){
            if(!fxMat||quality==0&&fxCount>18||fxCount>60||battle==null)return;
            var g=new GameObject("Combat particles");g.transform.SetParent(battle.transform);g.transform.position=p;var ps=g.AddComponent<ParticleSystem>();ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);var main=ps.main;main.duration=.1f;main.loop=false;main.startLifetime=duration;main.startSpeed=new ParticleSystem.MinMaxCurve(.35f,2);main.startSize=new ParticleSystem.MinMaxCurve(size*.55f,size*1.25f);main.startColor=color;main.gravityModifier=-.16f;main.maxParticles=count;
            var emission=ps.emission;emission.rateOverTime=0;emission.SetBursts(new[]{new ParticleSystem.Burst(0,(short)count)});var shape=ps.shape;shape.shapeType=ParticleSystemShapeType.Sphere;shape.radius=.25f;var render=ps.GetComponent<ParticleSystemRenderer>();render.sharedMaterial=fxMat;render.renderMode=ParticleSystemRenderMode.Billboard;
            var fade=ps.colorOverLifetime;fade.enabled=true;var gradient=new Gradient();gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},new[]{new GradientAlphaKey(.85f,0),new GradientAlphaKey(.55f,.45f),new GradientAlphaKey(0,1)});fade.color=gradient;fxCount++;ps.Play();Destroy(g,duration+.2f);StartCoroutine(FxDone(duration+.25f));
        }
        System.Collections.IEnumerator FxDone(float t){yield return new WaitForSeconds(t);fxCount=Mathf.Max(0,fxCount-1);}
        float soundAt;
        void PlayCue(int cue,Vector3 p,float volume){if(!audio[cue]||UnityEngine.Time.unscaledTime<soundAt)return;float dist=FlatDistance(focus,p);if(dist>70)return;soundAt=UnityEngine.Time.unscaledTime+.065f;uiAudio.PlayOneShot(audio[cue],volume*Mathf.Clamp01(1-dist/85));}
        Vector3 OpenPoint(Vector3 origin,float radius){for(int i=0;i<32;i++){float f=i*2.39996f;Vector3 p=origin+new Vector3(Mathf.Cos(f),0,Mathf.Sin(f))*(radius+2+i*.22f);if(Mathf.Abs(p.x)>Limit||Mathf.Abs(p.z)>Limit||blocked[ClampCell(p.x),ClampCell(p.z)])continue;if(actors.Any(a=>!a.Dead&&!a.D.Air&&FlatDistance(p,a.Root.transform.position)<a.D.Radius+1))continue;return p;}return Point(NearestFree(origin+Vector3.forward*(radius+3)));}
        void TickProduction(float dt){
            var active=new HashSet<Actor>();for(int i=0;i<queues.Count;i++){var q=queues[i];if(q.Producer.Dead||!active.Add(q.Producer))continue;if(Count(Kind.Power,q.Producer.Team)==0)continue;q.Left-=dt;if(q.Left>0)continue;Spawn(q.Kind,q.Producer.Team,OpenPoint(q.Producer.Root.transform.position,q.Producer.D.Radius));queues.RemoveAt(i--);}
        }
        void TickAI(float dt){
            ai-=dt;aiBuild-=dt;
            if(ai<=0){ai=difficulty==2?2.4f:difficulty==0?6.2f:3.6f;var choices=UnitKinds.Where(k=>Count(Defs[k].Producer,1)>0&&credits[1]>=Cost(k,1)).ToArray();if(choices.Length>0)Train(choices[random.Next(choices.Length)],1);}
            if(aiBuild<=0){aiBuild=difficulty==2?10:difficulty==0?22:15;var h=HQ(1);if(h!=null){Kind k=Count(Kind.Power,1)==0?Kind.Power:Count(Kind.Supply,1)<2?Kind.Supply:Count(Kind.FixedAA,1)<1?Kind.FixedAA:Kind.Defense;for(int i=0;i<25;i++){Vector3 p=h.Root.transform.position+new Vector3(Rand(-26,26),0,Rand(-26,26));if(Valid(k,p,1)&&Spend(1,Cost(k,1))){Spawn(k,1,p,true);break;}}}}
            float attackTime=difficulty==2?7:difficulty==0?24:13;if(time<attackTime)return;var target=HQ(0);
            foreach(var a in actors){if(a.Dead||a.Team!=1||a.D.Building)continue;if(a.Target==null&&a.Repath<=0){var victim=Closest(a,200);if(victim!=null&&(target==null||FlatDistance(a.Root.transform.position,victim.Root.transform.position)<26||a.D.AirOnly))a.Target=victim;else if(target!=null&&CanTarget(a,target))a.Target=target;}}
        }
        void Update(){
            UpdateCamera();HandleInput();
            if(!started||paused||ended)return;float dt=Mathf.Min(UnityEngine.Time.deltaTime,.07f);time+=dt;income+=dt;
            if(income>=3){income=0;for(int team=0;team<2;team++){int deposit=70+Count(Kind.Supply,team)*150+Count(Kind.Power,team)*20;if(team==1)deposit=(int)(deposit*(difficulty==0?.7f:difficulty==2?1.35f:1));credits[team]+=deposit;}}
            foreach(var a in actors.ToArray()){
                if(a.Dead)continue;if(a.BuildLeft>0){a.BuildLeft=Mathf.Max(0,a.BuildLeft-dt);float p=1-a.BuildLeft/a.D.Build;var desired=GetModel(ModelName(a.Kind,a.Team));if(a.BuildLeft==0){a.HP=a.D.HP;var old=a.Visual;Destroy(old);a.Visual=Visual(a.Kind,a.Team,a.Root.transform);}else a.Visual.transform.localScale*=Mathf.Pow(1/.12f,dt/a.D.Build);continue;}
                if(a.D.Range>0)Fight(a,dt);else if(!a.D.Building)MoveActor(a,dt);
            }
            TickShots(dt);if(ended)return;TickProduction(dt);TickAI(dt);actors.RemoveAll(a=>a.Dead);
        }
        void UpdateCamera(){if(!cam)return;focus.x=Mathf.Clamp(focus.x,-72,72);focus.z=Mathf.Clamp(focus.z,-72,72);cam.orthographicSize=zoom;cam.transform.position=focus+new Vector3(25,45,-34);cam.transform.LookAt(focus);}
        Vector3 GroundAt(Vector2 p){Ray ray=cam.ScreenPointToRay(p);var plane=new Plane(Vector3.up,Vector3.zero);return plane.Raycast(ray,out float d)?ray.GetPoint(d):focus;}
        void ScreenLayout(){scale=Mathf.Min(Screen.width/1600f,Screen.height/800f);SW=Screen.width/scale;SH=Screen.height/scale;miniMap=new Rect(24,100,174,174);}
        Vector2 GUIPos(Vector2 raw)=>new Vector2(raw.x/scale,(Screen.height-raw.y)/scale);
        bool OnUI(Vector2 raw){var p=GUIPos(raw);return p.y<86||p.y>SH-166||miniMap.Contains(p)||p.x>SW-112&&p.y<315;}
        void HandleInput(){
            if(!started||paused||ended)return;ScreenLayout();
            if(Input.touchCount>=2){var a=Input.GetTouch(0);var b=Input.GetTouch(1);float d=Vector2.Distance(a.position,b.position);if(pinch&&lastPinch>5)zoom=Mathf.Clamp(zoom*lastPinch/Mathf.Max(d,5),14,47);lastPinch=d;pinch=true;holding=false;return;}
            if(pinch){if(Input.touchCount==0)pinch=false;return;}
            bool down=false,up=false,move=false;Vector2 p=Vector2.zero;
            if(Input.touchCount==1){var t=Input.GetTouch(0);p=t.position;down=t.phase==TouchPhase.Began;up=t.phase==TouchPhase.Ended||t.phase==TouchPhase.Canceled;move=t.phase==TouchPhase.Moved;}
            else {p=Input.mousePosition;down=Input.GetMouseButtonDown(0);move=Input.GetMouseButton(0);up=Input.GetMouseButtonUp(0);float wheel=Input.mouseScrollDelta.y;if(wheel!=0)zoom=Mathf.Clamp(zoom-wheel*2,14,47);}
            if(down){holding=true;dragging=false;press=prev=p;pointerWorld=!OnUI(p);}
            if(holding&&move&&pointerWorld){if((p-press).magnitude>12)dragging=true;if(dragging){if(placement.HasValue)SetPlacement(GroundAt(p));else focus+=GroundAt(prev)-GroundAt(p);}prev=p;}
            if(up&&holding){if(pointerWorld&&!dragging)Tap(p);holding=false;}
        }
        void Select(IEnumerable<Actor> list){foreach(var a in selected)if(!a.Dead&&a.Ring)a.Ring.enabled=false;selected.Clear();foreach(var a in list.Where(a=>!a.Dead&&a.Team==0&&!a.D.Building)){selected.Add(a);a.Ring.enabled=true;}status=selected.Count+" units selected";}
        void Tap(Vector2 p){
            Vector3 ground=GroundAt(p);if(placement.HasValue){SetPlacement(ground);return;}
            Actor hit=null;float best=50*scale;foreach(var a in actors){if(a.Dead)continue;Vector3 pos=cam.WorldToScreenPoint(a.Root.transform.position+Vector3.up*(a.D.Building?1.8f:.7f));if(pos.z<0)continue;float d=Vector2.Distance(p,new Vector2(pos.x,pos.y));float r=a.D.Building?58*scale:38*scale;if(d<r&&d<best){best=d;hit=a;}}
            if(hit!=null&&hit.Team==0){if(hit.D.Building){status=hit.D.Name+" • "+Mathf.CeilToInt(hit.HP)+" HP";buildTab=false;return;}Select(new[]{hit});return;}
            if(selected.Count==0)return;
            if(hit!=null&&hit.Team==1){foreach(var a in selected){if(CanTarget(a,hit)){a.Target=hit;a.Ordered=true;a.Repath=0;}}status="Attack order: "+hit.D.Name;return;}
            for(int i=0;i<selected.Count;i++){var a=selected[i];a.Target=null;var offset=new Vector3((i%4-1.5f)*3,0,(i/4)*3);SetGoal(a,ground+offset,true);}status="Move order issued";
        }
        void Styles(){if(lab!=null)return;lab=new GUIStyle(GUI.skin.label){fontSize=23,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft};lab.normal.textColor=new Color(.90f,.93f,.85f);small=new GUIStyle(lab){fontSize=16,fontStyle=FontStyle.Normal};small.normal.textColor=new Color(.74f,.79f,.71f);header=new GUIStyle(lab){fontSize=40,fontStyle=FontStyle.Bold};header.normal.textColor=accent;button=new GUIStyle(GUI.skin.button){fontSize=20,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,wordWrap=true};button.normal.textColor=Color.white;price=new GUIStyle(small){fontSize=15,alignment=TextAnchor.MiddleCenter};body=new GUIStyle(small){fontSize=20,wordWrap=true};}
        void Box(Rect r,Color c){var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,white);GUI.color=old;}
        bool Btn(Rect r,string t,bool active=false,bool disabled=false){Box(r,active?new Color(.30f,.43f,.24f,.94f):panel2);var e=GUI.enabled;GUI.enabled=!disabled;bool click=GUI.Button(r,t,button);GUI.enabled=e;return click;}
        void OnGUI(){
            ScreenLayout();Styles();GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            if(!started){Menu();return;} HUD();if(paused||ended)Overlay();
        }
        void DrawFlag(Rect r,int faction){if(flags[faction])GUI.DrawTexture(r,flags[faction],ScaleMode.ScaleToFit);}
        void Menu(){
            Box(new Rect(0,0,SW,SH),new Color(.025f,.045f,.04f,.93f));
            float w=Mathf.Min(1200,SW-80),x=(SW-w)/2,y=Mathf.Max(20,(SH-700)/2);
            GUI.Label(new Rect(x,y,w,70),"DESERT COMMAND",header);GUI.Label(new Rect(x,y+64,w,35),"UNITY EDITION  /  SKIRMISH",small);
            if(creditsPage){string info=Resources.Load<TextAsset>("ASSET_CREDITS")?.text??"Asset credits: vinish.dev — CC BY 4.0. Ground: Poly Haven — CC0.";float height=body.CalcHeight(new GUIContent(info),w-40);creditsScroll=GUI.BeginScrollView(new Rect(x,y+105,w,500),creditsScroll,new Rect(0,0,w-25,Mathf.Max(500,height+20)));GUI.Label(new Rect(0,0,w-40,height+20),info,body);GUI.EndScrollView();if(Btn(new Rect(x,y+620,190,48),"BACK"))creditsPage=false;return;}
            GUI.Label(new Rect(x,y+110,400,38),"YOUR ARMY",lab);GUI.Label(new Rect(x+w*.51f,y+110,400,38),"OPPONENT",lab);
            float cw=(w*.48f-16)/3;
            for(int side=0;side<2;side++)for(int i=0;i<3;i++){
                Rect r=new Rect(x+side*w*.52f+i*cw,y+160,cw-10,155);Box(r,(side==0?i==player:i==enemy)?new Color(.26f,.37f,.20f):panel2);DrawFlag(new Rect(r.x+10,r.y+12,r.width-20,75),i);if(Btn(new Rect(r.x+6,r.y+98,r.width-12,48),Factions[i],side==0?i==player:i==enemy)){if(side==0){player=i;if(enemy==player)enemy=(player+1)%3;}else{enemy=i;if(enemy==player)player=(enemy+1)%3;}}
            }
            GUI.Label(new Rect(x,y+337,w,40),"DIFFICULTY",lab);
            for(int i=0;i<3;i++)if(Btn(new Rect(x+i*w/3,y+380,w/3-12,50),new[]{"EASY","NORMAL","HARD"}[i],i==difficulty))difficulty=i;
            GUI.Label(new Rect(x,y+446,w,40),"GRAPHICS",lab);
            for(int i=0;i<3;i++)if(Btn(new Rect(x+i*w/3,y+490,w/3-12,50),new[]{"PERFORMANCE","BALANCED","HIGH DETAIL"}[i],i==quality))quality=i;
            if(Btn(new Rect(x,y+550,w*.53f,56),unlimited?"UNLIMITED FUNDS: ON":"UNLIMITED FUNDS: OFF",unlimited))unlimited=!unlimited;
            if(Btn(new Rect(x+w*.56f,y+550,w*.44f,56),"START BATTLE",true))NewMatch();
            GUI.Label(new Rect(x,y+615,w*.75f,42),"Drag to pan • Tap to select or order • Pinch to zoom",small);
            if(Btn(new Rect(x+w-180,y+620,180,38),"ASSET CREDITS"))creditsPage=true;
        }
        void HUD(){
            Box(new Rect(0,0,SW,84),panel);DrawFlag(new Rect(20,15,70,45),player);GUI.Label(new Rect(106,5,470,40),"DESERT COMMAND  /  "+Factions[player],lab);GUI.Label(new Rect(106,40,600,32),status,small);
            GUI.Label(new Rect(SW-470,5,265,40),unlimited?"FUNDS  ∞":"FUNDS  $"+credits[0].ToString("N0"),lab);
            GUI.Label(new Rect(SW-470,43,265,28),"OPPONENT • "+Factions[enemy]+"  |  "+new[]{"EASY","NORMAL","HARD"}[difficulty],small);
            if(Btn(new Rect(SW-190,15,85,52),"BASE")){var h=HQ(0);if(h!=null)focus=h.Root.transform.position;}
            if(Btn(new Rect(SW-95,15,75,52),"II"))paused=true;
            Box(miniMap,new Color(.09f,.15f,.12f,.93f));foreach(var a in actors){if(a.Dead)continue;Vector3 p=a.Root.transform.position;float xx=miniMap.x+(p.x+80)/160*miniMap.width,yy=miniMap.y+(80-p.z)/160*miniMap.height;float d=a.D.Building?6:4;Box(new Rect(xx-d/2,yy-d/2,d,d),TeamColors[a.Team]);}
            var fp=new Vector2(miniMap.x+(focus.x+80)/160*miniMap.width,miniMap.y+(80-focus.z)/160*miniMap.height);Box(new Rect(fp.x-6,fp.y-1,12,2),Color.white);Box(new Rect(fp.x-1,fp.y-6,2,12),Color.white);
            if(GUI.Button(miniMap,GUIContent.none,GUIStyle.none)){var p=Event.current.mousePosition;focus=new Vector3((p.x-miniMap.x)/miniMap.width*160-80,0,80-(p.y-miniMap.y)/miniMap.height*160);}
            if(Btn(new Rect(SW-95,99,75,58),"+"))zoom=Mathf.Max(14,zoom-4);if(Btn(new Rect(SW-95,164,75,58),"−"))zoom=Mathf.Min(47,zoom+4);
            foreach(var a in actors){if(a.Dead||(a.HP>=a.D.HP&&!selected.Contains(a)&&a.BuildLeft<=0))continue;Vector3 p=cam.WorldToScreenPoint(a.Root.transform.position+Vector3.up*(a.D.Building?4.2f:2.0f));if(p.z<=0)continue;float x=p.x/scale,y=(Screen.height-p.y)/scale;float fill=a.BuildLeft>0?1-a.BuildLeft/a.D.Build:a.HP/a.D.HP;Box(new Rect(x-21,y,42,5),new Color(.07f,.08f,.07f,.9f));Box(new Rect(x-21,y,42*Mathf.Clamp01(fill),5),TeamColors[a.Team]);}
            float row=SH-164;Box(new Rect(0,row,SW,164),panel);
            if(Btn(new Rect(20,row+10,148,53),"SELECT ALL"))Select(actors);
            if(Btn(new Rect(178,row+10,122,53),"UNITS",!buildTab))buildTab=false;if(Btn(new Rect(310,row+10,122,53),"BUILD",buildTab))buildTab=true;
            GUI.Label(new Rect(448,row+10,SW-800,53),selected.Count+" SELECTED  |  "+queues.Count(q=>q.Producer.Team==0)+" QUEUED  |  POWER "+Count(Kind.Power,0),small);
            if(placement.HasValue){if(Btn(new Rect(SW-355,row+9,165,54),"CONFIRM",true,!placeValid))ConfirmBuild();if(Btn(new Rect(SW-180,row+9,160,54),"CANCEL"))CancelBuild();}
            var types=buildTab?BuildKinds:UnitKinds;float cell=(SW-40)/types.Length;
            for(int i=0;i<types.Length;i++){Kind k=types[i];Rect r=new Rect(20+i*cell,row+73,cell-9,77);bool allowed=unlimited||credits[0]>=Cost(k,0);if(!buildTab&&Count(Defs[k].Producer,0)==0)allowed=false;if(Btn(r,Defs[k].Name+"\n$"+Cost(k,0),placement==k,!allowed)){if(buildTab)BeginBuild(k);else Train(k,0);}}
        }
        void Overlay(){Box(new Rect(0,0,SW,SH),new Color(0,0,0,.67f));float x=SW/2-300,y=SH/2-170;Box(new Rect(x,y,600,340),panel);GUI.Label(new Rect(x+35,y+30,530,75),ended?(won?"VICTORY":"DEFEAT"):"PAUSED",header);GUI.Label(new Rect(x+35,y+112,530,55),ended?status:"Your battle is paused.",body);
            if(Btn(new Rect(x+35,y+190,530,58),ended?"PLAY AGAIN":"RESUME",true)){if(ended)NewMatch();else paused=false;}
            if(Btn(new Rect(x+35,y+257,530,52),"MAIN MENU")){started=false;ClearBattle();paused=ended=false;}
        }
    }
}
