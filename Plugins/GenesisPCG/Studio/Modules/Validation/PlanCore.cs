using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;
using V=System.Windows.Vector;
partial class Studio {
    int ActiveSeed=>int.TryParse(El<TextBox>("CitySeed").Text,out int seed)?seed:0;
    sealed class Tiles<T>{
        // 64 m cells. Oversized features use a separate list to bound memory.
        readonly Dictionary<long,List<T>> cells=new Dictionary<long,List<T>>();
        readonly List<T> large=new List<T>();
        static int Tile(double n)=>(int)Math.Floor(n/6400);
        static IEnumerable<long> Keys(Rect box){
            int x=Tile(box.Left),y=Tile(box.Top),u=Tile(box.Right),v=Tile(box.Bottom);
            if((long)(u-x+1)*(v-y+1)>1024)yield break;
            for(int i=x;i<=u;i++)for(int j=y;j<=v;j++)yield return ((long)i<<32)|(uint)j;
        }
        public void Add(Rect box,T value){
            bool any=false;
            foreach(long k in Keys(box)){
                if(!cells.TryGetValue(k,out var row))cells[k]=row=new List<T>();
                row.Add(value);any=true;
            }
            if(!any)large.Add(value);
        }
        public IEnumerable<T> Query(Rect box){
            var keys=Keys(box).ToArray();
            return (keys.Length==0?cells.Values.AsEnumerable():keys.Where(cells.ContainsKey).Select(k=>cells[k])).SelectMany(x=>x).Concat(large).Distinct();
        }
    }
    void ValidateDocument(PlanDoc d){
        if(d==null||d.items==null||d.selected==null||d.schema<0||d.schema>7||d.units!="cm"||d.crs!="LOCAL"||d.verticalDatum!="UnrealZ"||d.axes!="X-right/Y-down/Z-up")
            throw new Exception("Unsupported schema or coordinate frame.");
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in d.items)
            {
                if(!Valid(f)||!ids.Add(f.id)||f.points.Any(v=>Math.Abs(v)>1e10))throw new Exception("Invalid or duplicate feature "+f?.id);
                if(!string.IsNullOrWhiteSpace(f.meta)&&f.meta.TrimStart().StartsWith("{")&&codec.Deserialize<LinkData>(f.meta)==null)throw new Exception("Invalid metadata "+f.id);
            }
            if(d.selected.Any(k=>k==null||!ids.Contains(k)))throw new Exception("Selection references missing features.");
    }
    // Stable per intersection of a given set of roads. Preserve duplicates by traversal order.
    static string StableId(string text){
        using(var hash=System.Security.Cryptography.SHA256.Create()){
            return BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text)),0,16).Replace("-","");
        }
    }
    void BindJunctions(Network net,IEnumerable<Shape> roads){
        var nodes=new Dictionary<P,string>();
        var ordinal=new Dictionary<string,int>();
        foreach(var pair in net.graph){
            var parents=pair.Value.Select(edge=>edge.road.id).Distinct().OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            if(parents.Length<2)continue;
            string key=string.Join("/",parents);
            ordinal.TryGetValue(key,out var rank);ordinal[key]=rank+1;
            nodes[pair.Key]=StableId("junction/"+key+"/"+rank);
        }
        var segments=net.links.ToLookup(edge=>edge.road.id);
        foreach(var f in roads){
            var info=Links(f);
            info.junctions=segments[f.id].SelectMany(edge=>edge.cuts.OrderBy(p=>(p-edge.a).LengthSquared)).Where(nodes.ContainsKey).Select(k=>nodes[k]).Distinct().ToArray();
            f.meta=codec.Serialize(info);
        }
    }
    void RecordParents(Shape target,Shape[] sources){
        if(target.closed)MarkManual(target);
        var m=Links(target);
        m.parents=sources.Select(x=>x.id).Distinct().ToArray();
        target.meta=codec.Serialize(m);
    }
    void MarkManual(Shape f){
        var m=Links(f);m.manual=true;m.source="Manual";m.building=f.id;f.meta=codec.Serialize(m);
    }
    // Move the existing footprints in a common piecewise affine coordinate system.
    // The corner at i is the intersection of two offset road lines.
    P[] Envelope(Block b,int start){
        int n=b.sides.Length;
        var ring=new P[n];
        for(int i=0;i<n;i++){
            Edge l=b.sides[(start+i+n-1)%n],r=b.sides[(start+i)%n];
            V a=l.b-l.a,c=r.b-r.a;a.Normalize();c.Normalize();
            double det=Cross(a,c);
            if(det<-.00001)throw new Exception("Concave block: split it before adjusting the road.");
            P q=l.b+new V(-a.Y,a.X)*(Corridor(l.road)+40);
            P t=r.a+new V(-c.Y,c.X)*(Corridor(r.road)+40);
            ring[i]=det<.00001?t:q+a*(Cross(t-q,c)/det);
        }
        foreach(var edge in b.sides){
            V d=edge.b-edge.a;d.Normalize();
            if(ring.Any(p=>Cross(d,p-edge.a)<Corridor(edge.road)+39))throw new Exception("Road too wide for this block.");
        }
        return ring;
    }
    // Ignore a redundant control point during footprint mapping; the full
    // boundary still supplies street stations to subdivision and alley tools.
    static Block BoundaryForMapping(Block block){
        var sides=block.sides.ToList();
        for(int i=sides.Count-1;i>=0&&sides.Count>3;i--){
            int j=(i+1)%sides.Count;
            var a=sides[i];var b=sides[j];
            var u=a.b-a.a;var v=b.b-b.a;
            if(a.road.id!=b.road.id||a.road.curve||a.b!=b.a||V.Multiply(u,v)<=0||
               Math.Abs(Cross(u,v))>.000001*u.Length*v.Length)continue;
            sides[i]=new Edge{a=a.a,b=b.b,road=a.road};
            sides.RemoveAt(j);
        }
        return sides.Count==block.sides.Length?block:
            new Block{sides=sides.ToArray(),corners=sides.Select(e=>e.a).ToArray(),bounds=block.bounds,key=block.key};
    }
    Func<P,P> Mapping(Block prior,Block next){
        int n=prior.sides.Length;
        int offset=Enumerable.Range(0,n).Where(k=>Enumerable.Range(0,n).All(i=>prior.sides[i].road.id==next.sides[(i+k)%n].road.id))
            .OrderBy(k=>(prior.corners[0]-next.corners[k]).LengthSquared).DefaultIfEmpty(-1).First();
        if(offset<0)throw new Exception("Junction order changed. Move in smaller steps.");
        P[] a=Envelope(prior,0),b=Envelope(next,offset);
        P Center(P[] ring)=>new P(ring.Average(p=>p.X),ring.Average(p=>p.Y));
        P p0=Center(a),q0=Center(b);
        return p=>{
            for(int i=0;i<n;i++){
                int j=(i+1)%n;
                V u=a[i]-p0,v=a[j]-p0;
                double det=Cross(u,v);if(det<=.001)continue;
                double x=Cross(p-p0,v)/det,y=Cross(u,p-p0)/det;
                if(x>=-1e-7&&y>=-1e-7)return q0+(b[i]-q0)*x+(b[j]-q0)*y;
            }
            throw new Exception("Cannot preserve parcel coordinates.");
        };
    }
    void CheckConflicts(Shape[] current,Dictionary<string,Shape> edits){
        var grid=new Tiles<Shape>();
        foreach(var f in current.Where(f=>f.closed&&!edits.ContainsKey(f.id)))grid.Add(Outline(f,false).Bounds,f);
        foreach(var f in edits.Values.Where(Lot)){
            var g=Outline(f,false);
            if(g.GetArea()<250000)throw new Exception("Parcel below 25 m²: "+f.id);
            foreach(var other in grid.Query(g.Bounds)){
                var h=Outline(other,false);
                if(g.Bounds.IntersectsWith(h.Bounds)&&g.FillContainsWithDetail(h)!=System.Windows.Media.IntersectionDetail.Empty)
                    throw new Exception("Overlap with "+other.id+". Reduce offset or check locks.");
            }
            grid.Add(g.Bounds,f);
        }
    }
}
