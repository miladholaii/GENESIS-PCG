using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using P=System.Windows.Point;
using V=System.Windows.Vector;
partial class Studio {
    public class RoadNode {
        public string id,kind;
        public string[] roads;
        public double x,y;
        public int arms;
        public P Point()=>new P(x,y);
    }
    List<RoadNode> nodes082=new List<RoadNode>();
    string nodeRevision,activeNode,partId;
    int part=-1;
    P turnPivot;
    double startAngle,turnDegrees;
    P? guide;
    static List<RoadNode> Describe(Network net){
        var list=new List<RoadNode>();
        var ordinal=new Dictionary<string,int>();
        foreach(var pair in net.graph){
            var row=pair.Value;
            if(row.Count<2)continue;
            var ids=row.Select(a=>a.road.id).Distinct().OrderBy(k=>k,StringComparer.Ordinal).ToArray();
            double min=1;
            for(int i=0;i<row.Count;i++)for(int j=0;j<i;j++){
                var a=row[i].b-pair.Key;var b=row[j].b-pair.Key;
                min=Math.Min(min,(a*b)/(a.Length*b.Length));
            }
            if(ids.Length==1&&(row[0].road.curve||min<-.96))continue;
            string key=string.Join("/",ids);ordinal.TryGetValue(key,out int rank);ordinal[key]=rank+1;
            var kind=row.Count==2?(min<-.999?"Straight":"Elbow"):row.Count==3?(min<-.97?"T":"Y"):row.Count==4?"Cross":"Multi";
            list.Add(new RoadNode{id=StableId("junction/"+key+"/"+rank),kind=kind,roads=ids,x=pair.Key.X,y=pair.Key.Y,arms=row.Count});
        }
        return list;
    }
    readonly Dictionary<string,P[]> rounded082=new Dictionary<string,P[]>();
    void CacheBends(Network net){
        rounded082.Clear();
        var paths=new Dictionary<string,List<P>[]>();
        foreach(var pair in net.graph){
            if(pair.Value.Count!=2)continue;
            var x=pair.Value[0];var y=pair.Value[1];
            if(x.road.curve||y.road.curve)continue;
            V a=x.b-pair.Key,b=y.b-pair.Key;
            double room=Math.Min(a.Length,b.Length)*.49;
            a.Normalize();b.Normalize();double cos=a*b;
            if(cos<-.96||cos>=.85)continue;
            double r=0;
            foreach(var f in new[]{x.road,y.road}){
                double inner=Links(f).bendRadius;
                r=Math.Max(r,Math.Max(Corridor(f)+20,f.size*.5+(inner>0?inner:300)));
            }
            double tan=Math.Sqrt((1+cos)/(1-cos));
            double cut=Math.Min(room,Math.Max(r*tan,Math.Max(Corridor(x.road),Corridor(y.road))+105));
            if(cut/tan<=Math.Max(x.road.size,y.road.size)*.5+10)continue;
            double h=4d/3*Math.Tan(Math.Acos(-cos)*.25)/tan;
            P Arc(double t){
                double u=1-t;
                return pair.Key+a*(cut*(u*u*u+3*u*u*t*(1-h)))+b*(cut*(t*t*t+3*t*t*u*(1-h)));
            }
            void Replace(Edge edge,bool first){
                var f=edge.road;
                if(!paths.TryGetValue(f.id,out var parts))paths[f.id]=parts=Ring(f).Select(p=>new List<P>{p}).ToArray();
                for(int i=0;i<parts.Length;i++)if(NodeKey(f.At(i))==pair.Key){
                    bool back=i>0&&((f.At(i-1)-pair.Key)*(edge.b-pair.Key))>0;
                    var curve=Enumerable.Range(0,13).Select(j=>Arc(first?j/24d:1-j/24d)).ToList();
                    if(!back)curve.Reverse();
                    if(parts[i].Count==1)parts[i]=curve;
                    else if(back)parts[i].InsertRange(0,curve.Take(12));
                    else parts[i].AddRange(curve.Skip(1));
                    break;
                }
            }
            Replace(x,true);Replace(y,false);
        }
        foreach(var pair in paths)rounded082[pair.Key]=pair.Value.SelectMany(a=>a).ToArray();
    }
    bool DisplayBend(Shape f,out P[] pts){
        pts=null;return Road(f)&&ghost==null&&stagedPlan==null&&rounded082.TryGetValue(f.id,out pts);
    }
    PathGeometry DisplayPath(Shape f){
        if(!DisplayBend(f,out var pts))return Outline(f,true);
        var fig=new PathFigure{StartPoint=Screen(pts[0])};
        fig.Segments.Add(new PolyLineSegment(pts.Skip(1).Select(Screen),true));
        return new PathGeometry(new[]{fig});
    }
    public class LaneGuide {
        public string road;
        public double[] forward,reverse;
    }
    LaneGuide[] Guides082(){
        return doc.items.Where(Road).Select(f=>{
            if(!DisplayBend(f,out var points))points=Enumerable.Range(0,f.Count()-1).SelectMany(i=>Enumerable.Range(0,SpanSamples(f,i)).Select(j=>OnSpan(f,i,j/(double)SpanSamples(f,i)))).Concat(new[]{f.At(f.Count()-1)}).ToArray();
            double[] Lane(int sign){
                var result=new List<double>();
                for(int i=0;i<points.Length;i++){
                    int j=sign>0?i:points.Length-1-i;
                    var t=points[Math.Min(points.Length-1,j+1)]-points[Math.Max(0,j-1)];
                    if(t.Length<.01)continue;t.Normalize();
                    var p=points[j]+new V(-t.Y,t.X)*(sign*f.size*.25);
                    result.Add(p.X);result.Add(p.Y);
                }
                return result.ToArray();
            }
            return new LaneGuide{road=f.id,forward=Lane(1),reverse=Lane(-1)};
        }).ToArray();
    }
    void RefreshNodes(){
        if(nodeRevision==planRev)return;
        nodes082.Clear();nodeRevision=planRev;
        rounded082.Clear();try{var net=new Network(doc.items);nodes082=Describe(net);CacheBends(net);}catch(Exception ex){Report(ex.Message);}
        part=-1;partId=null;guide=null;
    }
    RoadNode CurrentNode=>nodes082.FirstOrDefault(n=>n.id==activeNode);
    P Pivot082(Shape f){
        int i=El<ComboBox>("Pivot082").SelectedIndex;
        if(!Road(f))return Mid(f);
        if(i==1)return f.At(0);
        if(i==2)return f.At(f.Count()-1);
        if(i==3){
            var n=CurrentNode;
            if(n!=null&&n.roads.Contains(f.id))return n.Point();
            var matches=nodes082.Where(x=>x.roads.Contains(f.id)).ToArray();
            if(matches.Length==1)return matches[0].Point();
            throw new Exception("Pick a junction marker, then its road.");
        }
        return Mid(f);
    }
    Shape Turn(Shape f,P pivot,double angle,double scale){
        var r=f.Copy();var m=Links(f);
        V Transform(V v)=>new V(v.X*Math.Cos(angle)-v.Y*Math.Sin(angle),v.X*Math.Sin(angle)+v.Y*Math.Cos(angle))*scale;
        for(int i=0;i<f.Count();i++){
            Put(r,i,pivot+Transform(f.At(i)-pivot));
            if(m.handles?.Length==f.Count()*2){var v=Transform(Tangent(f,i,m.handles));m.handles[2*i]=v.X;m.handles[2*i+1]=v.Y;}
        }
        r.meta=codec.Serialize(m);return r;
    }
    bool RoadPage=>page=="Roads"&&mode=="Select";
    double FreeAngle(Shape f,P pivot){
        for(int j=0;j<12;j++){
            double a=-Math.PI/2+j*Math.PI/6;
            P q=Screen(pivot)+new V(Math.Cos(a),Math.Sin(a))*68;
            if(Ring(f).All(p=>(Screen(p)-q).Length>21)&&q.X>10&&q.Y>10&&q.X<board.ActualWidth-10&&q.Y<board.ActualHeight-10)return a;
        }
        return -Math.PI/2;
    }
    P Knob(P pivot)=>Screen(pivot)+new V(Math.Cos(startAngle+turnDegrees*Math.PI/180),Math.Sin(startAngle+turnDegrees*Math.PI/180))*68;
    void Overlay082(DrawingContext dc){
        if(guide.HasValue)dc.DrawEllipse(Brushes.LimeGreen,new Pen(Brushes.White,2),Screen(guide.Value),7,7);
        if(!RoadPage||stagedPlan?.roadMove==true||roadChecking)return;
        foreach(var n in nodes082){
            if(!n.roads.Any(k=>doc.selected.Contains(k))&&zoom<.01)continue;
            var p=Screen(n.Point());
            dc.DrawEllipse(n.id==activeNode?Brushes.Gold:Hue("#57D1B3"),new Pen(Brushes.Black,1),p,5,5);
        }
        var a=Picked();if(a.Length!=1||!Road(a[0])||a[0].locked)return;
        var f=a[0];
        if(partId==f.id&&part>=0&&part+1<f.Count()){
            var pen=new Pen(Brushes.Gold,4);var prev=f.At(part);
            for(int j=1;j<=24;j++){var p=OnSpan(f,part,j/24d);dc.DrawLine(pen,Screen(prev),Screen(p));prev=p;}
        }
        P pivot;
        try{pivot=drag=="rotate"?turnPivot:Pivot082(f);}catch{return;}
        if(drag!="rotate"){startAngle=FreeAngle(f,pivot);turnDegrees=0;}
        var center=Screen(pivot);var end=Knob(pivot);
        dc.DrawEllipse(null,new Pen(Hue("#AAFFC765"),1),center,68,68);
        dc.DrawLine(new Pen(Brushes.Gold,1),center,end);
        dc.DrawEllipse(Brushes.Gold,null,end,7,7);
        TextAt(dc,drag=="rotate"?turnDegrees.ToString("0.#")+"°":"↻",end+new V(11,-9),Brushes.Gold,15);
    }
    bool RoadPress(P q,bool twice){
        if(!RoadPage||detach082)return false;
        var sel=Picked();
        if(sel.Length==1&&Road(sel[0])&&!sel[0].locked){
            try{
                turnPivot=Pivot082(sel[0]);
                startAngle=FreeAngle(sel[0],turnPivot);turnDegrees=0;
                if((q-Knob(turnPivot)).Length<=10){drag="rotate";ghost=new[]{sel[0].Copy()};board.CaptureMouse();return true;}
            }catch{}
        }
        var node=nodes082.Where(n=>(Screen(n.Point())-q).Length<=7).OrderBy(n=>(Screen(n.Point())-q).Length).FirstOrDefault();
        if(node!=null&&!twice&&!sel.Any(f=>Road(f)&&Ring(f).Any(p=>(Screen(p)-q).Length<9))){
            activeNode=node.id;part=-1;SelectPlan(node.roads);
            Label("Node082").Text=node.kind+" · "+node.arms+" arms · "+node.id.Substring(0,6);return true;
        }
        if(twice){
            var f=Hit(q);if(f==null||!Road(f))return false;
            part=Enumerable.Range(0,f.Count()-1).OrderBy(i=>{NearestSpan(f,i,World(q),out var h);return (h-World(q)).LengthSquared;}).First();
            partId=f.id;SelectPlan(new[]{f.id});Label("Node082").Text="Span "+(part+1)+" · drag to move";board.InvalidateVisual();return true;
        }
        return false;
    }
    void TurnMove(P q){
        var d=q-Screen(turnPivot);if(d.Length<4)return;
        turnDegrees=(Math.Atan2(d.Y,d.X)-startAngle)*180/Math.PI;
        turnDegrees=Math.IEEERemainder(turnDegrees,360);
        var step=new[]{0,15,30,45,60,90}[Math.Max(0,El<ComboBox>("Snap082").SelectedIndex)];
        if(step>0)turnDegrees=Math.Round(turnDegrees/step)*step;
        ghost[0]=Turn(Picked().Single(),turnPivot,turnDegrees*Math.PI/180,1);
        El<TextBox>("Degrees082").Text=El<TextBox>("SpinValue").Text=turnDegrees.ToString("0.##");
    }
    // Project on the original host first. Moving past its centreline must not add an exit.
    P Slide(Shape old,int i,P p,out bool attached){
        attached=false;
        if(!JoinEnabled||i!=0&&i!=old.Count()-1)return p;
        var roads=doc.items.Where(h=>Road(h)&&h.id!=old.id).ToArray();
        foreach(var h in roads){
            if((h.At(0)-old.At(i)).Length<=1||(h.At(h.Count()-1)-old.At(i)).Length<=1)continue;
            for(int j=0;j<h.Count()-1;j++){
                NearestSpan(h,j,old.At(i),out var initial);
                if((initial-old.At(i)).Length>1)continue;
                NearestSpan(h,j,p,out var nearest);
                double best=(nearest-p).Length;
                for(int l=0;l<h.Count()-1;l++){
                    NearestSpan(h,l,p,out var candidate);
                    if((candidate-p).Length<best){best=(candidate-p).Length;nearest=candidate;}
                }
                attached=true;return nearest;
            }
        }
        var r=JoinEnd(p,old.At(i==0?1:i-1),roads);
        attached=(r-p).Length>.01||roads.Any(h=>Enumerable.Range(0,h.Count()-1).Any(k=>{NearestSpan(h,k,p,out var u);return (u-p).Length<1;}));
        return r;
    }
    void Radius082(){
        var values=Picked().Where(Road).Select(f=>f.Copy()).ToArray();
        if(values.Length==0||values.Any(f=>f.locked))throw new Exception("Select editable roads.");
        foreach(var f in values){var m=Links(f);m.bendRadius=Setting("Radius082",.5,30)*100;f.meta=codec.Serialize(m);}
        Commit(values);
    }
    Shape[] Template082(P c,int kind,int combo,double degrees){
        Shape Path082(int type,params P[] points){
            var f=new Shape{layer=type==0?"Alley":"Street",size=type==0?500:type==1?750:1400,points=new double[3*points.Length]};
            for(int i=0;i<points.Length;i++)Put(f,i,points[i]);
            ProfileRoad(f);var m=Links(f);m.bendRadius=Setting("Radius082",.5,30)*100;m.divide=type==2;f.meta=codec.Serialize(m);return f;
        }
        int a=new[]{1,1,0,2,2,0}[combo],b=new[]{1,0,0,1,2,1}[combo];
        var v=new V(Math.Cos(degrees*Math.PI/180),Math.Sin(degrees*Math.PI/180))*3000;
        var h=new V(3000,0);
        if(kind==3)return new[]{Path082(a,c,c+h),Path082(b,c,c+v)};
        if(kind==2)return new[]{Path082(a,c,c-new V(0,3000)),Path082(b,c,c+new V(2600,1500)),Path082(b,c,c+new V(-2600,1500))};
        return new[]{Path082(a,c-h,c+h),kind==0?Path082(b,c,c+v):Path082(b,c-v,c+v)};
    }
    void Stamp082(P p){
        var items=Template082(p,El<ComboBox>("Kind082").SelectedIndex,El<ComboBox>("Mix082").SelectedIndex,Setting("Angle082",40,140));
        if(items.Any(x=>!Valid(x)))throw new Exception("Place the junction inside the captured terrain.");
        if(doc.items.Any(x=>Building(x)&&items.Any(r=>Touch(x,new Edge{a=r.At(0),b=r.At(1),road=r}))))throw new Exception("Move the template away from existing buildings.");
        Mode("Select");Commit(items);
    }
}
