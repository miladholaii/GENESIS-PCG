using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class Studio {
    const double NoWrite=-90000000000d;
    class Site {
        public Terrain g;public double[] z,slope;public byte[] mask;
        public double sx,sy,cut,fill,grade;
        public Site CopyForGrade(){
            var copy=(Site)MemberwiseClone();copy.z=(double[])z.Clone();return copy;
        }
        public P At(int k)=>new P(g.x+k%g.w*sx,g.y+k/g.w*sy);
        public int Index(P p){
            double x=(p.X-g.x)/sx,y=(p.Y-g.y)/sy;
            return x<0||y<0||x>g.w-1||y>g.h-1?-1:(int)Math.Round(x)+g.w*(int)Math.Round(y);
        }
        public IEnumerable<int> Area(Rect r,double pad){
            int x0=Math.Max(0,(int)Math.Floor((r.Left-pad-g.x)/sx)),x1=Math.Min(g.w-1,(int)Math.Ceiling((r.Right+pad-g.x)/sx));
            int y0=Math.Max(0,(int)Math.Floor((r.Top-pad-g.y)/sy)),y1=Math.Min(g.h-1,(int)Math.Ceiling((r.Bottom+pad-g.y)/sy));
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)yield return y*g.w+x;
        }
        IEnumerable<int> Near(int k){
            int x=k%g.w,y=k/g.w;
            for(int v=Math.Max(0,y-1);v<=Math.Min(g.h-1,y+1);v++)
                for(int u=Math.Max(0,x-1);u<=Math.Min(g.w-1,x+1);u++)if(u!=x||v!=y)yield return u+v*g.w;
        }
        public void Analyze(double run){
            int n=g.z.Length;var raw=g.baseZ;
            mask=new byte[n];slope=new double[n];z=raw.Select(v=>(double)v).ToArray();
            sx=g.dx/(g.w-1);sy=g.dy/(g.h-1);
            var steep=new HashSet<int>();
            for(int k=0;k<n;k++){
                if(raw[k]<-1e30){mask[k]=4;continue;}
                int x=k%g.w,y=k/g.w;
                double Diff(int a,int b,double step){
                    if(raw[a]<-1e30)a=k;if(raw[b]<-1e30)b=k;
                    return (raw[b]-raw[a])/(step*(a==k||b==k?1:2));
                }
                double dx=Diff(x>0?k-1:k,x+1<g.w?k+1:k,sx),dy=Diff(y>0?k-g.w:k,y+1<g.h?k+g.w:k,sy);
                slope[k]=Math.Atan(Math.Sqrt(dx*dx+dy*dy))*180/Math.PI;
                if(slope[k]>65)steep.Add(k);
            }
            var up=new Queue<int>();
            for(int i=0;i<n;i++){
                if(!steep.Remove(i))continue;
                var group=new List<int>{i};
                for(int j=0;j<group.Count;j++)foreach(int a in Near(group[j]))if(steep.Remove(a))group.Add(a);
                // Require a continuous ascent, not just a long contour along a short cliff.
                var dist=new Dictionary<int,double>();
                foreach(int k in group.OrderBy(k=>raw[k])){
                    double d=0;
                    foreach(int a in Near(k))if(dist.TryGetValue(a,out double prior)&&raw[a]<raw[k]){
                        double len=(At(k)-At(a)).Length;
                        if((raw[k]-raw[a])/len>Math.Tan(65*Math.PI/180))d=Math.Max(d,prior+len);
                    }
                    dist[k]=d;
                }
                if(dist.Values.Max()<run||group.Count*sx*sy<run*run*.5)continue;
                foreach(int k in group){mask[k]=3;up.Enqueue(k);}
            }
            while(up.Count>0){
                int k=up.Dequeue();
                foreach(int a in Near(k))if(mask[a]==0&&raw[a]>=raw[k]&&(raw[a]>raw[k]||slope[k]<65)){
                    mask[a]=3;up.Enqueue(a);
                }
            }
            // Protect the foot of the slope and the interpolation boundary.
            var edge=Enumerable.Range(0,n).Where(k=>mask[k]==3).ToArray();
            foreach(int k in edge)foreach(int a in Near(k))if(mask[a]==0)mask[a]=3;
        }
        public void Prepare(string mode,double strength,double step,bool current=false){
            var source=current?g.z:g.baseZ;
            if(current)for(int i=0;i<z.Length;i++)z[i]=source[i];
            var temp=new double[z.Length];
            for(int pass=0;pass<12;pass++){
                for(int k=0;k<z.Length;k++){
                    if(mask[k]!=0){temp[k]=z[k];continue;}
                    double sum=z[k]*2;int m=2;
                    int x=k%g.w,y=k/g.w;
                    for(int j=Math.Max(0,y-1);j<=Math.Min(g.h-1,y+1);j++)
                        for(int i=Math.Max(0,x-1);i<=Math.Min(g.w-1,x+1);i++){
                            int a=j*g.w+i;
                            if(a!=k&&mask[a]==0){sum+=z[a];m++;}
                        }
                    temp[k]=sum/m;
                }
                var swap=z;z=temp;temp=swap;
            }
            for(int k=0;k<z.Length;k++){
                if(mask[k]!=0){z[k]=NoWrite;continue;}
                double raw=source[k],v=raw+(z[k]-raw)*strength;
                if(mode=="Terraced"||mode=="Automatic"&&slope[k]>=15){
                    double t=(v-g.min)/step,b=Math.Floor(t),f=Math.Max(0,Math.Min(1,(t-b-.28)/.44));
                    v=g.min+step*(b+f*f*(3-2*f));
                }
                double fade=Math.Min(1,Math.Min(Math.Min(k%g.w,g.w-1-k%g.w)*sx,Math.Min(k/g.w,g.h-1-k/g.w)*sy)/400);
                z[k]=raw+fade*Math.Max(-cut,Math.Min(fill,v-raw));
            }
        }
        public D Payload(string id){
            var data=new D{{"capture",id},{"selected",new string[0]},{"nx",g.w},{"ny",g.h},{"cut",cut/100},{"fill",fill/100},{"bed",z.Select(v=>Math.Round(v,3)).ToArray()}};
            if(mask.Contains((byte)6))data["gaeaProtection"]=Convert.ToBase64String(mask.Select(v=>v==6?(byte)1:(byte)0).ToArray());
            return data;
        }
    }
    Site site;
    void InvalidateTerrainAnalysis(){
        site=null;buildableContours=Array.Empty<P[]>();
        if(ground!=null){ground.site=null;ClearCity();board.InvalidateVisual();}
    }
    double Setting(string name,double lo,double hi){
        if(!double.TryParse(El<TextBox>(name).Text,out double v)||!(v>=lo&&v<=hi))throw new Exception(name+" must be "+lo+" to "+hi);
        return v;
    }
    Site Analyze(bool current=false,bool maskOnly=false){
        if(ground==null)throw new Exception("Capture terrain first.");
        var t=new Site{g=ground,cut=Setting("Depth",0,25)*100,fill=Setting("Fill",0,25)*100,grade=Setting("Grade",1,25)/100};
        t.Analyze(Setting("MinRun",1,200)*100);
        if(El<CheckBox>("ProtectLowland").IsChecked==true){
            double water=zeroCm+Setting("WaterLevel",-100000,100000)*100;
            for(int k=0;k<t.mask.Length;k++)if(t.mask[k]==0&&ground.baseZ[k]<=water)t.mask[k]=5;
        }
        foreach(var f in doc.items.Where(f=>f.locked||f.closed&&(f.layer=="Exclude"||f.layer=="Water"||Links(f).manual))){
            var ring=Enumerable.Range(0,f.Count()).Select(f.At).ToArray();
            foreach(int k in t.Area(Outline(f,false).Bounds,100+f.size/2)){
                var pt=t.At(k);
                if(f.closed?HitTest(ring,pt):Enumerable.Range(1,f.Count()-1).Any(i=>new Edge{a=f.At(i-1),b=f.At(i)}.Distance(pt)<=f.size/2+100))t.mask[k]=4;
            }
        }
        if(LimitZone!=null){
            ValidateZones(zones,true);
            var border=Ring(LimitZone);var exclude=zones.Where(z=>z.meta=="Exclude").Select(Ring).ToArray();
            for(int k=0;k<t.mask.Length;k++){
                var pt=t.At(k);
                if(!HitTest(border,pt)||exclude.Any(r=>HitTest(r,pt)))t.mask[k]=4;
            }
        }
        ApplyTerrainMaskProtection(t);
        if(maskOnly)return t;
        var mode=El<ComboBox>("TerrainMode").Text;
        t.Prepare(mode,Setting("SmoothPct",0,100)/100,Setting("StepM",1,30)*100,current);
        site=t;ground.site=t;
        Label("SiteInfo").Text=String.Format("Mountain {0:0.0}%   ·   Protected {1:0.0}%",100.0*t.mask.Count(v=>v==3)/t.mask.Length,100.0*t.mask.Count(v=>v==4)/t.mask.Length);
        return t;
    }
    static double Ramp(double u,double len){
        double flat=Math.Min(500,len*.22);u=Math.Max(0,Math.Min(1,(len*u-flat)/(len-2*flat)));
        return u*u*(3-2*u);
    }
    class Station {
        public double lo,hi,z;public P p;
        public List<Tuple<Station,double>> links=new List<Tuple<Station,double>>();
    }
    class Conflict:Exception{
        public P pos;
        public Conflict(P q,string message):base(message+String.Format(" near ({0:0.#}, {1:0.#}) m",q.X/100,q.Y/100)){pos=q;}
    }
    static bool Building(Shape f)=>Lot(f)&&f.layer!="Park";
    Site Engineer(Shape[] items,Site t,Edge[] stationary=null,Dictionary<P,double> constraints=null,
        System.Web.Script.Serialization.JavaScriptSerializer workerCodec=null){
        var nodes=new Dictionary<P,Station>();var roads=items.Where(Road).ToArray();
        var segments=new List<Edge>();var raw=t.g.baseZ;
        var elevations=constraints??pins;
        var serializer=workerCodec??codec;
        var metadata=items.ToDictionary(f=>f.id,f=>Links(f,serializer));
        Station Node(P p){
            p=NodeKey(p);if(nodes.TryGetValue(p,out var s))return s;
            int k=t.Index(p);
            if(k<0||t.mask[k]!=0)throw new Conflict(p,"Protected road");
            s=new Station{p=p,lo=raw[k]-t.cut,hi=raw[k]+t.fill,z=t.z[k]};
            if(elevations.TryGetValue(p,out double h)){s.lo=Math.Max(h,s.lo);s.hi=Math.Min(h,s.hi);}
            if(stationary!=null)foreach(var e in stationary.Where(e=>e.Distance(p)<1.1)){
                var f=e.road;
                int i=Enumerable.Range(0,f.Count()-1).First(j=>f.At(j)==e.a&&f.At(j+1)==e.b);
                double u=Ramp(Project(e.a,e.b,p),(e.b-e.a).Length);
                double z=f.points[3*i+2]*(1-u)+f.points[3*i+5]*u;
                s.lo=Math.Max(z,s.lo);s.hi=Math.Min(z,s.hi);
            }
            nodes.Add(p,s);return s;
        }
        foreach(var f in roads){
            if(f.curve)throw new Exception("Convert curves to straight segments before grading.");
            for(int i=1;i<f.Count();i++){
                var a=Node(f.At(i-1));var b=Node(f.At(i));double len=(a.p-b.p).Length;
                if(len<1)throw new Conflict(a.p,"Short road");
                double max=.99*t.grade*(f.layer=="Street"?.8:1)*(len-2*Math.Min(500,len*.22))/1.5;
                a.links.Add(Tuple.Create(b,max));b.links.Add(Tuple.Create(a,max));
                segments.Add(new Edge{a=a.p,b=b.p,road=f});
            }
        }
        // Propagate lower and upper feasible elevations in both directions.
        var queue=new Queue<Station>(nodes.Values);
        while(queue.Count>0){
            var a=queue.Dequeue();
            if(a.lo>a.hi+.001)throw new Conflict(a.p,"Grade or earthwork infeasible");
            foreach(var pair in a.links){
                var b=pair.Item1;double d=pair.Item2;
                if(b.lo<a.lo-d-.001||b.hi>a.hi+d+.001){
                    b.lo=Math.Max(b.lo,a.lo-d);b.hi=Math.Min(b.hi,a.hi+d);queue.Enqueue(b);
                }
            }
        }
        foreach(var a in nodes.Values)a.z=Math.Max(a.lo,Math.Min(a.hi,a.z));
        // A lower envelope of slope-bounded cones cannot violate the propagated intervals.
        foreach(var a in nodes.Values)queue.Enqueue(a);
        while(queue.Count>0){
            var a=queue.Dequeue();
            foreach(var pair in a.links)if(pair.Item1.z>a.z+pair.Item2+.00001){
                pair.Item1.z=a.z+pair.Item2;queue.Enqueue(pair.Item1);
            }
        }
        foreach(var road in roads){
            for(int i=0;i<road.Count();i++)road.points[3*i+2]=Node(road.At(i)).z;
            var m=metadata[road.id];m.engineered=true;road.meta=serializer.Serialize(m);
        }
        double Bed(Edge e,P p)=>Node(e.a).z+(Node(e.b).z-Node(e.a).z)*Ramp(Project(e.a,e.b,p),(e.b-e.a).Length);
        var distance=Enumerable.Repeat(double.MaxValue,raw.Length).ToArray();
        var prepared=t.z.ToArray();
        foreach(var e in segments){
            var roadInfo=metadata[e.road.id];
            double width=e.road.size/2;
            double walkL=roadInfo.walkL,walkR=roadInfo.walkR;
            if(roadInfo.sectionVersion==0&&roadInfo.arcAngle==0)walkL=walkR=e.road.layer=="Street"?325:200;
            double maxWalk=Math.Max(walkL,walkR);
            width+=maxWalk+(e.road.size>320||e.road.layer=="Street"?47:15);
            foreach(int k in t.Area(new Rect(e.a,e.b),width+180)){
                P p=t.At(k);double d=e.Distance(p)-width;
                d+=maxWalk-(Cross(e.b-e.a,p-e.a)<0?walkL:walkR);
                if(d>180||d>=distance[k])continue;
                if(t.mask[k]!=0){if(d<=0)throw new Conflict(p,"Protected corridor");continue;}
                double z=Bed(e,p);
                if(d<=0&&(z<raw[k]-t.cut-1||z>raw[k]+t.fill+1))throw new Conflict(p,"Road exceeds cut/fill");
                t.z[k]=z+(prepared[k]-z)*Math.Max(0,d)/180;distance[k]=d;
            }
        }
        foreach(var f in items.Where(Building)){
            var ring=Enumerable.Range(0,f.Count()).Select(f.At).ToArray();
            var center=Mid(f);
            var bounds=ring.Aggregate(Rect.Empty,(r,p)=>{r.Union(p);return r;});
            var keys=t.Area(bounds,0).Where(k=>HitTest(ring,t.At(k))).ToArray();
            if(keys.Length==0||keys.Any(k=>t.mask[k]!=0||distance[k]<=0))throw new Conflict(center,"Protected or overlapping foundation");
            var data=metadata[f.id];
            var fronts=segments.Where(e=>data.roads==null||data.roads.Contains(e.road.id)).OrderBy(e=>e.Distance(center)).ToArray();
            double avg=keys.Average(k=>(double)raw[k]),z=avg;
            if(fronts.Length>0){
                var front=fronts.First();z=Bed(front,center);
                data.entranceRoad=front.road.id;
                var side=Cross(front.b-front.a,center-front.a)<0;
                var fm=metadata[front.road.id];
                z+=(front.road.layer=="Street"?22:19)+((side?fm.walkL:fm.walkR)>0?15:0);
                data.frontZ=z;
                var rear=fronts.OrderBy(e=>Vector.Multiply(e.b-e.a,front.b-front.a)/(e.b-e.a).Length).First();
                data.rearZ=Bed(rear,center);data.levels=(int)(Math.Abs(data.rearZ-z)/320);
            }
            if(keys.Any(k=>z<raw[k]-t.cut-1||z>raw[k]+t.fill+1))throw new Conflict(center,"Foundation exceeds cut/fill");
            foreach(int k in keys)t.z[k]=z;
            for(int i=0;i<f.Count();i++)f.points[3*i+2]=z;
            data.engineered=true;data.padZ=z;data.foundationDepth=Math.Max(0,z-keys.Min(k=>raw[k]));
            data.sides=ring.Select(_=>z).ToArray();f.meta=serializer.Serialize(data);
        }
        return t;
    }
}
