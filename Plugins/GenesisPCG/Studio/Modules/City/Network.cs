using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Threading.Tasks;
using P=System.Windows.Point;
using V=System.Windows.Vector;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class Studio {
    static bool RoadLayer(Shape f)=>f.layer=="Street"||f.layer=="Alley"||f.layer=="Avenue";
    static bool Road(Shape f)=>!f.closed&&RoadLayer(f)&&f.Count()>1;
    static bool Lot(Shape f)=>f.closed&&(f.layer=="Housing"||f.layer=="Market"||f.layer=="Park"||f.layer=="Landmark");
    static P Mid(Shape f)=>new P(Enumerable.Range(0,f.Count()).Average(i=>f.points[i*3]),Enumerable.Range(0,f.Count()).Average(i=>f.points[i*3+1]));
    static P NodeKey(P p)=>new P(Math.Round(p.X,1),Math.Round(p.Y,1));
    static double Cross(V a,V b)=>V.CrossProduct(a,b);
    static double Project(P a,P b,P p)=>Math.Max(0,Math.Min(1,V.Multiply(p-a,b-a)/Math.Max(.001,(b-a).LengthSquared)));
    static bool Changed(Shape a,Shape b)=>a.size!=b.size||a.curve!=b.curve||a.layer!=b.layer||!a.points.SequenceEqual(b.points);
    static bool HitTest(P[] ring,P q){
        bool inside=false;
        for(int i=0,j=ring.Length-1;i<ring.Length;j=i++){
            var p=ring[i];var r=ring[j];
            if((p.Y>q.Y)!=(r.Y>q.Y)&&q.X<(r.X-p.X)*(q.Y-p.Y)/(r.Y-p.Y)+p.X)inside=!inside;
        }
        return inside;
    }
    class Edge {
        public P a,b;public Shape road;
        public List<P> cuts=new List<P>();
        public Edge twin;public bool walked;
        public double Angle=>Math.Atan2(b.Y-a.Y,b.X-a.X);
        public double Distance(P p)=>(a+(b-a)*Project(a,b,p)-p).Length;
    }
    class Block {
        public P[] corners;public Edge[] sides;
        public Rect bounds;public string key;
        public List<Shape> lots=new List<Shape>();
        public bool Contains(P p)=>bounds.Contains(p)&&HitTest(corners,p);
    }
    class Network {
        public List<Block> blocks=new List<Block>();
        public List<Edge> links=new List<Edge>();
        public Dictionary<P,List<Edge>> graph=new Dictionary<P,List<Edge>>();
        public readonly Dictionary<string,List<Block>> dependents=new Dictionary<string,List<Block>>();
        public readonly Dictionary<string,Block> parent=new Dictionary<string,Block>();
        void Add(Edge e){
            if(!graph.ContainsKey(e.a))graph.Add(e.a,new List<Edge>());
            graph[e.a].Add(e);
        }
        public Network(IEnumerable<Shape> source){
            foreach(var f in source.Where(f=>RoadLayer(f)&&f.Count()>1)){
                for(int i=1;i<f.Count();i++){
                    int samples=SpanSamples(f,i-1);
                    for(int j=0;j<samples;j++){
                        var a=NodeKey(OnSpan(f,i-1,(double)j/samples));var b=NodeKey(OnSpan(f,i-1,(double)(j+1)/samples));
                        if((b-a).Length<1)continue;
                        links.Add(new Edge{a=a,b=b,road=f,cuts=new List<P>{a,b}});
                        if(links.Count>12000)throw new Exception("Limit the network to 12,000 segments.");
                    }
                }
                if(f.closed&&(f.At(0)-f.At(f.Count()-1)).Length>=1){
                    var a=NodeKey(f.At(f.Count()-1));var b=NodeKey(f.At(0));
                    links.Add(new Edge{a=a,b=b,road=f,cuts=new List<P>{a,b}});
                }
            }
            if(links.Count>12000)throw new Exception("Limit the network to 12,000 segments.");
            var ordered=links.OrderBy(e=>Math.Min(e.a.X,e.b.X)).ToArray();
            for(int i=0;i<ordered.Length;i++){
                var e=ordered[i];var rect=new Rect(e.a,e.b);rect.Inflate(.16,.16);
                for(int j=i+1;j<ordered.Length;j++){
                    var f=ordered[j];var box=new Rect(f.a,f.b);
                    if(box.Left>rect.Right)break;
                    if(!rect.IntersectsWith(box))continue;
                    var d=e.b-e.a;var u=f.b-f.a;double den=Cross(d,u);
                    if(e.road!=f.road){
                        foreach(var p0 in new[]{e.a,e.b})if(f.Distance(p0)<.16)f.cuts.Add(p0);
                        foreach(var p0 in new[]{f.a,f.b})if(e.Distance(p0)<.16)e.cuts.Add(p0);
                    }
                    if(Math.Abs(den)<.00001)continue;
                    double t=Cross(f.a-e.a,u)/den,h=Cross(f.a-e.a,d)/den;
                    if(t<0||t>1||h<0||h>1)continue;
                    var p=NodeKey(e.a+d*t);e.cuts.Add(p);f.cuts.Add(p);
                }
            }
            foreach(var e in links){
                var cuts=e.cuts.Distinct().OrderBy(q=>(q-e.a).LengthSquared).ToArray();
                for(int i=1;i<cuts.Length;i++){
                    P a=cuts[i-1],b=cuts[i];
                    if((b-a).Length<1)continue;
                    var l=new Edge{a=a,b=b,road=e.road};var r=new Edge{a=b,b=a,road=e.road,twin=l};l.twin=r;Add(l);Add(r);
                }
            }
            // Sort outgoing half-edges; bounded faces have positive signed area.
            foreach(var list in graph.Values)list.Sort((a,b)=>a.Angle.CompareTo(b.Angle));
            foreach(var start in graph.Values.SelectMany(row=>row)){
                if(start.walked)continue;
                var edges=new List<Edge>();var e=start;
                while(!e.walked){
                    e.walked=true;edges.Add(e);
                    var row=graph[e.b];e=row[(row.IndexOf(e.twin)+row.Count-1)%row.Count];
                }
                if(e!=start)continue;
                // A cul-de-sac is traversed twice and does not open the surrounding block.
                var walked=new HashSet<Edge>(edges);
                edges.RemoveAll(edge=>walked.Contains(edge.twin));
                if(edges.Count<3||edges.Count>1024)continue;
                var points=edges.Select(x=>x.a).ToArray();
                if(edges.Sum(x=>Cross(x.a-points[0],x.b-points[0]))<50000||points.Distinct().Count()!=points.Length)continue;
                var b=new Block{corners=points,sides=edges.ToArray(),bounds=Rect.Empty};
                foreach(var p in points)b.bounds.Union(p);
                b.key=string.Join("|",edges.Select(x=>x.road.id).Distinct().OrderBy(n=>n));
                blocks.Add(b);
            }
            var spatial=new Tiles<Block>();
            foreach(var b in blocks){
                spatial.Add(b.bounds,b);
                foreach(var id in b.sides.Select(x=>x.road.id).Distinct()){
                    if(!dependents.TryGetValue(id,out var list))dependents[id]=list=new List<Block>();
                    list.Add(b);
                }
            }
            foreach(var f in source.Where(Lot)){
                var c=Mid(f);var b=spatial.Query(new Rect(c,c)).FirstOrDefault(x=>x.Contains(c));if(b!=null){b.lots.Add(f);parent.Add(f.id,b);}
            }
        }
    }
    class LinkData {
        public string city,district,block,building,style,zoneUse;
        public int schema=7,seed;
        public string source="Generated",rules="City07";
        public bool manual,engineered;
        public bool plantBeds=true,divide=true;
        public double spacing=800,median=160;
        public int sectionVersion;
        public RoadSection section;
        public string pattern;
        public string development,neighborhoodName;
        public string cityGraphId,cityGraphBlock,cityGraphDistrict,cityGraphFrontage,cityGraphLevel;
        public string parcelSource;
        public string housingTarget;
        public double frontageAngle;
        public double[][] patternPaths;
        public double bendRadius;
        public double arcAngle,walkL,walkR;
        public int arcSide,arcStart,arcEnd;
        public string[] parents,junctions;
        public string entranceId;
        public double padZ,frontZ,rearZ,foundationDepth;
        public string entranceRoad;
        public string[] roads;
        public double[] sides,streetZ,handles;
        public int levels;
    }
    LinkData Links(Shape f)=>Links(f,codec);
    LinkData Links(Shape f,System.Web.Script.Serialization.JavaScriptSerializer reader){
        try{return String.IsNullOrEmpty(f.meta)?new LinkData():reader.Deserialize<LinkData>(f.meta)??new LinkData();}
        catch{return new LinkData();}
    }
    static string Identity()=>Guid.NewGuid().ToString("N").ToUpperInvariant();
    string Style()=>El<System.Windows.Controls.RadioButton>("Organic").IsChecked==true?"Organic":El<System.Windows.Controls.RadioButton>("Engineered").IsChecked==true?"Engineered":"Hybrid";
    void Attach(Block b,Shape f,string city,string district,string block,string style){
        var edges=b.sides.GroupBy(x=>x.road.id).Select(group=>group.OrderBy(x=>x.Distance(Mid(f))).First()).OrderBy(e=>e.Distance(Mid(f))).Take(256).ToArray();
        var z=edges.Select(e=>{
            var p=Mid(f);var q=e.a+(e.b-e.a)*Project(e.a,e.b,p);
            var h=ground==null?double.NaN:ground.Height(q);
            return Math.Round(double.IsNaN(h)?e.road.points[2]:h,1);
        }).ToArray();
        var data=new LinkData{city=city,district=district,block=block,building=f.id,style=style,
            roads=edges.Select(e=>e.road.id).ToArray(),streetZ=z,
            sides=Enumerable.Range(0,f.Count()).Select(i=>Math.Round((f.points[3*i+2]+f.points[3*((i+1)%f.Count())+2])/2,1)).ToArray(),
            levels=z.Length<2?0:(int)Math.Floor((z.Max()-z.Min())/320)};
        var old=Links(f);
        data.seed=String.IsNullOrEmpty(f.meta)?ActiveSeed:old.seed;
        data.pattern=old.pattern;data.patternPaths=old.patternPaths;
        data.development=old.development;data.neighborhoodName=old.neighborhoodName;
        data.parcelSource=old.parcelSource;data.frontageAngle=old.frontageAngle;
        data.housingTarget=old.housingTarget;
        data.handles=old.handles;data.zoneUse=old.zoneUse;if(old.zoneUse!=null)data.district=old.district;
        data.parents=old.parents;data.manual=old.manual;data.source=old.source;
        var heights=Enumerable.Range(0,f.Count()).Select(i=>f.points[3*i+2]).ToArray();
        data.padZ=heights.Max();data.foundationDepth=data.padZ-heights.Min();
        // Find the opposite side by inward normal, not the next-nearest street at a corner.
        var axis=edges[0].b-edges[0].a;axis.Normalize();
        int rear=Enumerable.Range(1,edges.Length-1).OrderBy(i=>{
            var direction=edges[i].b-edges[i].a;direction.Normalize();
            return V.Multiply(axis,direction);
        }).FirstOrDefault();
        data.frontZ=z.First();data.rearZ=z[rear];
        data.levels=(int)Math.Floor(Math.Abs(data.frontZ-data.rearZ)/320);
        data.entranceRoad=edges.First().road.id;
        data.entranceId=StableId("main/"+f.id);
        f.meta=codec.Serialize(data);
    }
    double Walk(string kind)=>Setting(kind=="Street"?"StreetWalk":"AlleyWalk",0,8)*100;
    void ProfileRoad(Shape f){
        var m=Links(f);
        if(m.section!=null)return;
        m.sectionVersion=1;m.plantBeds=El<CheckBox>("PlantBeds").IsChecked==true;
        m.divide=El<CheckBox>("Divide").IsChecked==true;
        m.spacing=Setting("BedSpacing",4,30)*100;m.median=Setting("MedianM",1,5)*100;
        if(m.arcAngle==0)m.walkL=m.walkR=Walk(f.layer);
        f.meta=codec.Serialize(m);
    }
    double Corridor(Shape f,LinkData data=null){
        var m=data??Links(f);
        double width=m.sectionVersion>0||m.arcAngle>0?Math.Max(m.walkL,m.walkR):f.layer=="Street"?325:200;
        return f.size/2+width+(f.size>320||f.layer=="Street"?47:15);
    }
    void UpdateProfile(){
        try{
            var list=Picked().Select(f=>f.Copy()).ToArray();
            if(list.Length==0||list.Any(f=>!Road(f)||f.locked))throw new Exception("Select unlocked roads.");
            foreach(var f in list)ProfileRoad(f);
            if(list.All(f=>f.curve||Math.Abs(Corridor(f)-Corridor(doc.items.First(old=>old.id==f.id)))<.01))Commit(list);
            else Reflow(list);
        }catch(Exception ex){Report(ex.Message);}
    }
    void Bind(IEnumerable<Shape> batch){
        var city=Identity();var district=Identity();var style=Style();
        var graph=new Network(batch);
        foreach(var road in batch.Where(Road))road.meta=codec.Serialize(new LinkData{city=city,district=district,style=style,seed=ActiveSeed});
        foreach(var f in batch.Where(Road))ProfileRoad(f);
        BindJunctions(graph,batch.Where(Road));
        foreach(var block in graph.blocks){
            string id=Identity();
            foreach(var f in block.lots)Attach(block,f,city,district,id,style);
        }
    }
    // Clip each block to road setbacks, then subdivide in local frontage coordinates.
    static List<P> Clip(List<P> polygon,Func<P,double> side){
        var output=new List<P>();if(polygon.Count==0)return output;
        P a=polygon.Last();double u=side(a);
        foreach(var b in polygon){
            double v=side(b);
            if((u<0)!=(v<0))output.Add(a+(b-a)*(u/(u-v)));
            if(v>=0)output.Add(b);a=b;u=v;
        }
        for(int i=output.Count-1;i>=0&&output.Count>1;i--)if((output[i]-output[(i+1)%output.Count]).Length<2)output.RemoveAt(i);
        return output;
    }
    IEnumerable<List<P>> Parcels(Block b,bool openSpace){
        var ring=b.corners.ToList();
        foreach(var e in b.sides){
            var dir=e.b-e.a;dir.Normalize();
            ring=Clip(ring,p=>Cross(dir,p-e.a)-Corridor(e.road)-40);
        }
        if(ring.Count<3)yield break;
        var origin=b.bounds.TopLeft;
        var side=b.sides.OrderByDescending(e=>Math.Abs(e.a.X-e.b.X)).First();
        V axis=side.b-side.a;if(axis.X<0)axis=-axis;axis.Normalize();
        V normal=new V(-axis.Y,axis.X);
        double X(P p)=>V.Multiply(p-origin,axis);
        double Y(P p)=>V.Multiply(p-origin,normal);
        double min=ring.Min(X),top=ring.Min(Y),w=ring.Max(X)-min,h=ring.Max(Y)-top;
        if(w<550||h<550)yield break;
        int cols=openSpace?1:Math.Min(16,Math.Max(1,(int)Math.Floor(w/1200)));
        int rows=openSpace||h<1900?1:2;
        for(int i=0;i<cols;i++)for(int j=0;j<rows;j++){
            var pts=Clip(ring,p=>X(p)-min-i*w/cols-22);
            pts=Clip(pts,p=>min+(i+1)*w/cols-X(p)-22);
            pts=Clip(pts,p=>Y(p)-top-j*h/rows-22);
            pts=Clip(pts,p=>top+(j+1)*h/rows-Y(p)-22);
            if(pts.Count>=3&&Enumerable.Range(0,pts.Count).Sum(k=>Cross(pts[k]-origin,pts[(k+1)%pts.Count]-origin))>500000)yield return pts;
        }
    }
}
