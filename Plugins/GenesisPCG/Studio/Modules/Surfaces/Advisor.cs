using System;
using System.Linq;
using System.Net.Http;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
internal class Advisor {
    internal class Choice {
        public string Key,Reason,Skill,Source="Design rules";
        public double Value;
        public Choice(string k,double n,string why){Key=k;Value=n;Reason=why;}
    }
    // Only the reviewed, short decision guides are embedded. No tool calls or external scripts.
    static readonly Dictionary<string,string> Guides=ReadGuides();
    static Dictionary<string,string> ReadGuides(){
        var guides=new Dictionary<string,string>();
        using(var stream=typeof(Advisor).Assembly.GetManifestResourceStream("skills.json")){
            if(stream==null)return guides;
            using(var reader=new System.IO.StreamReader(stream)){
                foreach(var pair in new JavaScriptSerializer().Deserialize<D>(reader.ReadToEnd())){
                    string guide=(string)((D)pair.Value)["guide"];
                    if(guide.Length>0&&guide.Length<=160)guides.Add(pair.Key,guide);
                }
            }
        }
        return guides;
    }
    internal static int SkillCount=>Guides.Count;
    internal static string SkillList=>string.Join(Environment.NewLine,Guides.Keys.OrderBy(x=>x));
    internal static string Route(string goal,bool floor,List<Choice> choices,string changed){
        bool Has(string key)=>choices.Any(c=>c.Key==key);
        if(goal=="Terrain"){
            if(Has("Invalid")&&Has("Bounds")&&Has("Slope"))return "unreal-testing";
            if(Has("Invalid"))return "ue-physics-collision";
            if(Has("Bounds"))return "ue5-debug-validation";
            return "scenario-unreal-world-building";
        }
        if(Has("PreviewMs"))return "unreal-editor-tooling";
        if(Has("PreviewGrid")||goal=="Speed"&&Has("Resolution"))return "unreal-performance";
        if(Has("SampleCm"))return "ue-procedural-generation";
        if(Has("DoorHeight")||Has("WindowHeight")||Has("Sill")||Has("Thickness"))return "ue5-pcg-building";
        if(Has("Dirt")||Has("Wetness")){
            if(changed=="Dirt"||changed=="Wetness"||choices.All(c=>c.Key=="Dirt"||c.Key=="Wetness"))return "ue-materials-rendering";
        }
        return floor?"materials-shading-pipeline":"ue5-pcg-building";
    }
    internal static string Prompt(D values,bool floor,string goal,List<Choice> choices,string changed,string skill){
        string[] context=goal=="Terrain"?new[]{"count"}:floor?
            new[]{"StoneSize","JointCm","Width","Depth"}:new[]{"Height","Frame","Sill"};
        var relevant=new HashSet<string>(choices.Select(c=>c.Key).Concat(context));
        var settings=values.Where(k=>relevant.Contains(k.Key)&&!(k.Value is string)&&k.Value!=null)
            .ToDictionary(k=>k.Key,k=>Math.Round(Convert.ToDouble(k.Value),3));
        var info=new {area=goal=="Terrain"?"city":floor?"paving":"wall",goal,settings,
            edit=relevant.Contains(changed)?changed:null,
            options=choices.Select((x,i)=>new object[]{i,x.Key,x.Value}).ToArray()};
        string guide;
        if(!Guides.TryGetValue(skill,out guide))guide="Preserve design intent.";
        return "Choose one [index,key,value] by goal. -1 keeps current if allowed. "+guide+" "+new JavaScriptSerializer().Serialize(info);
    }
    static readonly HttpClient Http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){
        BaseAddress=new Uri("http://127.0.0.1:1234/"),Timeout=TimeSpan.FromSeconds(60),MaxResponseContentBufferSize=1024*1024};
    internal static async Task<string> Active(CancellationToken ct){
        using(var response=await Http.GetAsync("api/v1/models",ct)){
            var data=new JavaScriptSerializer().Deserialize<D>(await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
            string fallback=null;
            foreach(D m in ((System.Collections.IEnumerable)data["models"]).Cast<object>().ToArray()){
                if((string)m["type"]!="llm"||(string)m["key"]!="nvidia/nemotron-3-nano-4b")continue;
                foreach(D instance in ((System.Collections.IEnumerable)m["loaded_instances"]).Cast<object>().ToArray()){
                    var id=(string)instance["id"];
                    if(id=="genesis-local")return id;
                    if(fallback==null)fallback=id;
                }
            }
            return fallback;
        }
    }
    static readonly SemaphoreSlim Startup=new SemaphoreSlim(1,1);
    static async Task RunLms(string args){
        string lms=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".lmstudio","bin","lms.exe");
        if(!System.IO.File.Exists(lms))throw new Exception("Install LM Studio first.");
        await Task.Run(()=>{
            var info=new System.Diagnostics.ProcessStartInfo(lms,args){CreateNoWindow=true,UseShellExecute=false};
            using(var proc=System.Diagnostics.Process.Start(info)){
                if(!proc.WaitForExit(90000)||proc.ExitCode!=0)throw new Exception("Check LM Studio and the Nemotron 4B model.");
            }
        });
    }
    internal static async Task<string> StartMonitor(){
        await Startup.WaitAsync();
        try{
            try{var existing=await Active(CancellationToken.None);if(existing!=null)return existing;}
            catch(HttpRequestException){await RunLms("server start --bind 127.0.0.1 --port 1234");}
            var data=new JavaScriptSerializer().Deserialize<D>(await Http.GetStringAsync("api/v1/models"));
            bool installed=false;
            foreach(D m in ((System.Collections.IEnumerable)data["models"]).Cast<object>()){
                if((string)m["type"]!="llm")continue;
                if((string)m["key"]=="nvidia/nemotron-3-nano-4b")installed=true;
                if(((System.Collections.IEnumerable)m["loaded_instances"]).Cast<object>().Any())
                    throw new Exception("Another model is active. Review will use local rules.");
            }
            if(!installed)throw new Exception("Nemotron 4B is not installed.");
            await RunLms("load nvidia/nemotron-3-nano-4b --gpu off --context-length 4096 --parallel 1 --identifier genesis-local -y");
            return await Active(CancellationToken.None);
        }finally{Startup.Release();}
    }
    internal static List<Choice> Options(D v,bool floor,string goal,bool spline){
        var choices=new List<Choice>();
        Func<string,double> n=k=>Convert.ToDouble(v[k]);
        Action<string,double,string> add=(key,value,reason)=>{
            if(Math.Abs(n(key)-value)>.001)choices.Add(new Choice(key,Math.Round(value,3),reason));
        };
        if(floor){
            double extent=Math.Max(n("Width"),n("Depth")),res=n("Resolution");
            if(goal=="Speed"&&res>112)add("Resolution",112,"Use a lighter grid for editing. Fine cracks may disappear at this resolution.");
            if(goal=="Speed"&&res>172)add("Resolution",160,"Reduce geometry for editing while retaining more joint detail than a 112 grid.");
            if(goal=="Detail"&&res<384)add("Resolution",384,"Add geometry for close views.");
            if(goal=="Balanced"&&res>320)add("Resolution",256,"Reduce dense geometry on this paving patch.");
            if(goal=="Balanced"&&!spline&&!(bool)v["ClipToPath"]&&res<224&&extent/res>n("JointCm")*.7)
                add("Resolution",224,"Increase sampling to show narrow joints more clearly.");
            if(n("CrackChance")>.7)add("CrackChance",.45,"Leave more intact stones between damaged areas.");
            if(n("ChipChance")>.5)add("ChipChance",.24,"Reduce edge wear so the joints stay legible.");
            if(n("RecessCm")>n("StoneSize")*.14)add("RecessCm",Math.Max(.5,n("StoneSize")*.05),"Avoid deep trenches between stones.");
            if(n("Pattern")!=4 && n("JointCm")>n("StoneSize")*.15)add("JointCm",n("StoneSize")*.07,"Keep more of each stone face visible.");
        }else{
            double top=n("Height")-n("Frame")-2;
            if(((bool)v["AutoOpenings"]||n("DoorEdge")>=0)&&n("DoorHeight")>top&&top>=10&&top<=2000)add("DoorHeight",Math.Floor(top),"Leave space above the door for its frame.");
            if((bool)v["Windows"]&&n("WindowHeight")+n("Sill")>top&&top-n("Sill")>=10)
                add("WindowHeight",Math.Floor(top-n("Sill")),"Fit the window below the wall cap.");
            if((bool)v["Windows"]&&n("Sill")>=top && top>40)add("Sill",Math.Max(0,top-n("WindowHeight")-5),"Lower the sill to fit a window.");
            if(n("Thickness")>n("Height")*.4)add("Thickness",Math.Max(2,Math.Min(500,n("Height")*.15)),"Reduce excessive wall depth around corners.");
            if(spline||(bool)v["FollowGround"]){
                if(goal=="Detail"&&n("SampleCm")>25)add("SampleCm",25,"Follow the curve or ground in smaller steps.");
                if(goal=="Speed"&&n("SampleCm")<60)add("SampleCm",60,"Reduce the number of path samples.");
            }
        }
        if(n("Dirt")>.8)add("Dirt",.55,"Expose more of the base material.");
        if(n("Wetness")>.85)add("Wetness",.65,"Keep some surface roughness in wet areas.");
        if(floor&&goal=="Speed"&&choices.Any(c=>c.Key=="Resolution"))
            return choices.Where(c=>c.Key=="Resolution").ToList();
        return choices;
    }
    internal static async Task<Choice> Consult(string model,D values,bool floor,string goal,List<Choice> choices,string changed,CancellationToken token){
        string skill=Route(goal,floor,choices,changed);
        string user=Prompt(values,floor,goal,choices,changed,skill);
        bool tune=goal=="Terrain"||choices.All(c=>c.Key=="PreviewGrid"||c.Key=="PreviewMs")||goal=="Speed"&&floor&&choices.All(c=>c.Key=="Resolution");
        int[] allowed=Enumerable.Range(tune?0:-1,choices.Count+(tune?0:1)).ToArray();
        var request=new {model,temperature=0.0,max_tokens=120,reasoning_effort="none",messages=new[]{
            new {role="system",content="/no_think"},
            new {role="user",content=user}},
            response_format=new {type="json_schema",json_schema=new {name="review",strict=true,schema=new {
                type="object",properties=new {index=new {type="integer",@enum=allowed}},required=new[]{"index"},additionalProperties=false}}}};
        token.ThrowIfCancellationRequested();
        string key=model+"\n"+user;
        int i;bool cached;
        lock(Recent)cached=Recent.TryGetValue(key,out i);
        if(!cached){
            i=await Ask(request,token);
            token.ThrowIfCancellationRequested();
            if(!allowed.Contains(i))throw new Exception("Invalid model result");
            lock(Recent){
                if(Recent.Count>=48)Recent.Clear();
                Recent[key]=i;
            }
        }
        // Keep geometry validation deterministic even when the local model prefers slope.
        bool guarded=false;
        if(goal=="Terrain"){
            int priority=choices.FindIndex(c=>c.Key=="Invalid");
            if(priority<0)priority=choices.FindIndex(c=>c.Key=="Bounds");
            if(priority>=0&&i!=priority){guarded=true;i=priority;}
        }
        var selected=i<0?new Choice(null,0,"Keep the current settings for this goal."):choices[i];
        selected.Skill=skill;
        selected.Source=(guarded?"Geometry rules":cached?"Cached review":"LM Studio")+"  /  "+model+"  /  "+skill;
        return selected;
    }
    static readonly Dictionary<string,int> Recent=new Dictionary<string,int>();
    static async Task<int> Ask(object request,CancellationToken token){
        var json=new JavaScriptSerializer();
        using(var response=await Http.PostAsync("v1/chat/completions",new StringContent(json.Serialize(request),System.Text.Encoding.UTF8,"application/json"),token)){
            var payload=json.Deserialize<D>(await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
            var answer=(D)(((System.Collections.IEnumerable)payload["choices"]).Cast<object>().ToArray())[0];
            var parsed=json.Deserialize<D>((string)((D)answer["message"])["content"]);
            object index;
            if(parsed==null||!parsed.TryGetValue("index",out index)||!(index is int))throw new Exception("Invalid index");
            int i=(int)index;
            return i;
        }
    }
}
