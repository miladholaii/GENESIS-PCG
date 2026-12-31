using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using P=System.Windows.Point;
using D=System.Collections.Generic.Dictionary<string,object>;

partial class Studio {
    class Sample {
        public P p;public double raw,z,next;public bool pin;
        public List<Sample> adjacent=new List<Sample>();
    }
    class Section {
        public Shape road;public bool sculpt;public List<Sample> pts=new List<Sample>();
    }
    class Chart:FrameworkElement {
        public Studio app;
        protected override void OnRender(DrawingContext dc){app.DrawSection(dc);}
    }
    Chart chart;
    Dictionary<P,double> pins=new Dictionary<P,double>();
    Section profile;
    double minZ,spanZ;
    int dragHeight=-1;
    string gradeToken="";
    int gradeSeq;
    void DrawSection(DrawingContext dc){
        var w=chart.ActualWidth;var h=chart.ActualHeight;
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(17,24,32)),null,new Rect(0,0,w,h));
        if(profile==null||profile.pts.Count<2||w<100)return;
        var a=profile.pts;
        if(dragHeight<0){
            minZ=Math.Min(a.Min(p=>p.raw),a.Min(p=>p.z))-200;
            spanZ=Math.Max(500,Math.Max(a.Max(p=>p.raw),a.Max(p=>p.z))+200-minZ);
        }
        double Y(double z)=>h-12-(z-minZ)*(h-30)/spanZ;
        double X(int i)=>52+(w-64)*i/(a.Count-1);
        for(int j=0;j<=2;j++){
            double z=minZ+spanZ*j/2;dc.DrawLine(new Pen(Brushes.DarkSlateGray,1),new P(50,Y(z)),new P(w,Y(z)));
            TextAt(dc,LocalZ(z).ToString("0.0")+" m",new P(2,Y(z)-7),Brushes.LightSlateGray,10);
        }
        if(zeroCm>=minZ&&zeroCm<=minZ+spanZ)
            dc.DrawLine(new Pen(Hue("#89DFBB"),1){DashStyle=DashStyles.Dash},new P(52,Y(zeroCm)),new P(w,Y(zeroCm)));
        var line=new Pen(Brushes.IndianRed,1.5);var bed=new Pen(Brushes.DeepSkyBlue,2.3);
        for(int i=1;i<a.Count;i++){
            var s=a[i-1];var t=a[i];
            var p=new P(X(i-1),Y(s.raw));var q=new P(X(i),Y(t.raw));
            var l=new P(X(i-1),Y(s.z));var r=new P(X(i),Y(t.z));
            dc.DrawGeometry(new SolidColorBrush(s.z<s.raw?Color.FromArgb(145,244,103,88):Color.FromArgb(155,70,156,240)),null,
                new PathGeometry(new[]{new PathFigure(p,new[]{new PolyLineSegment(new[]{q,r,l},true)},true)}));
            dc.DrawLine(line,p,q);dc.DrawLine(bed,l,r);
            if(t.pin||t.adjacent.Count>2)dc.DrawEllipse(t.pin?Brushes.Gold:Brushes.White,null,r,3,3);
        }
        TextAt(dc,profile.sculpt?"Red original  /  Blue sculpt preview":"Red original  /  Blue design   ·   Drag gold nodes to set elevation",new P(54,1),Brushes.LightSteelBlue,11);
    }
    void SetHeight(P p){
        if(profile==null||dragHeight<0||dragHeight>=profile.pts.Count)return;
        var s=profile.pts[dragHeight];
        s.z=minZ+spanZ*Math.Max(0,Math.Min(1,(chart.ActualHeight-12-p.Y)/(chart.ActualHeight-30)));
        s.pin=true;pins[NodeKey(s.p)]=s.z;chart.InvalidateVisual();
    }
    class GradeResult {
        public List<Section> roads=new List<Section>();public int failures,clamped;public Sample problem;
    }
    static GradeResult Solve(Shape[] shapes,Terrain g,Dictionary<P,double> controls,double grade,double cut,double fill,string style){
        var result=new GradeResult();
        var graph=new Network(shapes);
        var nodes=new Dictionary<P,Sample>();
        var edges=new List<Tuple<Sample,Sample,double>>();
        foreach(var group in graph.links.GroupBy(e=>e.road)){
            var f=group.Key;if(f.curve)throw new Exception("Straighten curved roads before grading.");
            var section=new Section{road=f};result.roads.Add(section);
            foreach(var e in group){
                var pts=e.cuts.Distinct().OrderBy(x=>(x-e.a).LengthSquared).ToArray();
                for(int j=1;j<pts.Length;j++){
                    var a=pts[j-1];var b=pts[j];int n=Math.Max(1,(int)Math.Ceiling((b-a).Length/110));
                    if(n>8000||nodes.Count+n>60000)throw new Exception("Select a smaller network.");
                    for(int k=section.pts.Count==0?0:1;k<=n;k++){
                        var p=NodeKey(a+(b-a)*(k/(double)n));
                        if(!nodes.TryGetValue(p,out var s)){
                            double z=g.Height(p,true);
                            if(double.IsNaN(z))throw new Exception("Capture all road vertices first.");
                            nodes.Add(p,s=new Sample{p=p,z=z,raw=z});
                        }
                        if(section.pts.Count>0){
                            var t=section.pts.Last();t.adjacent.Add(s);s.adjacent.Add(t);
                            edges.Add(Tuple.Create(t,s,(s.p-t.p).Length*grade*(f.layer=="Street"?.8:1)));
                        }
                        section.pts.Add(s);
                    }
                }
            }
            if(section.pts.Count>0){section.pts.First().pin=true;section.pts.Last().pin=true;}
        }
        double Bound(Sample s,double z)=>Math.Max(s.raw-cut,Math.Min(s.raw+fill,z));
        foreach(var s in nodes.Values)if(controls.TryGetValue(s.p,out double z)){s.pin=true;s.z=Bound(s,z);}
        // Weighted smoothing and projected edge constraints. Junction samples are shared.
        var array=nodes.Values.ToArray();
        double adherence=style=="Organic"?.032:style=="Hybrid"?.004:.00045;
        for(int pass=0;pass<160;pass++){
            foreach(var s in array){
                if(s.pin||s.adjacent.Count==0)continue;
                double sum=0;foreach(var t in s.adjacent)sum+=t.z;
                s.next=Bound(s,.35*s.z+.65*((1-adherence)*sum/s.adjacent.Count+adherence*s.raw));
            }
            foreach(var s in array)if(!s.pin)s.z=s.next;
            for(int i=0;i<edges.Count;i++){
                var edge=edges[pass%2==0?i:edges.Count-1-i];var l=edge.Item1;var r=edge.Item2;
                double d=l.z-r.z;
                if(Math.Abs(d)<=edge.Item3)continue;
                double excess=(Math.Abs(d)-edge.Item3)*Math.Sign(d);
                if(!l.pin)l.z=Bound(l,l.z-excess*(r.pin?1:.5));
                if(!r.pin)r.z=Bound(r,r.z+excess*(l.pin?1:.5));
            }
        }
        result.failures=edges.Count(x=>Math.Abs(x.Item1.z-x.Item2.z)>x.Item3+.2);
        result.problem=edges.FirstOrDefault(x=>Math.Abs(x.Item1.z-x.Item2.z)>x.Item3+.2)?.Item1;
        result.clamped=array.Count(s=>s.raw-s.z>=cut-.1||s.z-s.raw>=fill-.1);
        return result;
    }
    void Design(bool apply,bool all=false){
        try{
            if(pending!=""||proposal.Length>0||stagedPlan!=null)throw new Exception("Finish the current edit first.");
            var old=doc.items.ToDictionary(f=>f.id);
            var items=doc.items.Where(f=>!f.locked&&(Road(f)||Building(f)&&!Links(f).manual)).Select(f=>f.Copy()).ToArray();
            var roads=items.Where(Road).ToArray();
            if(roads.Length==0)throw new Exception("No editable roads.");
            var bed=Engineer(items,Analyze());
            var road=roads.FirstOrDefault(r=>doc.selected.Contains(r.id))??roads.First();
            profile=new Section{road=road};
            for(int i=1;i<road.Count();i++){
                P a=road.At(i-1),b=road.At(i);double len=(b-a).Length;
                int steps=Math.Max(2,(int)Math.Ceiling(len/100));
                for(int j=i==1?0:1;j<=steps;j++){
                    double u=j/(double)steps;P p=a+(b-a)*u;
                    double z=road.points[3*i-1]+(road.points[3*i+2]-road.points[3*i-1])*Ramp(u,len);
                    profile.pts.Add(new Sample{p=p,raw=ground.Height(p,true),z=z,pin=j==0||j==steps});
                }
            }
            El<Border>("Profile").Visibility=Visibility.Visible;chart.InvalidateVisual();
            Label("GradeInfo").Text=roads.Length+" roads · grade checked · level cross sections";
            if(!apply)return;
            var updates=items.Where(f=>!Links(old[f.id]).engineered||f.points.Zip(old[f.id].points,(a,b)=>Math.Abs(a-b)).Any(d=>d>.01)).ToArray();
            if(updates.Length==0)Send("plan.grade",bed.Payload(terrainId));
            else Commit(updates,null,doc.selected,automatic:true,bed:bed);
            gradeToken=pending;
        }catch(Exception ex){Label("GradeInfo").Text=ex.Message;Report(ex.Message);}
    }
    void InitRoads(){
        chart=new Chart{app=this,ClipToBounds=true};El<Border>("Profile").Child=chart;
        chart.MouseDown+=(s,e)=>{
            if(profile==null||profile.road==null||chart.ActualWidth<100)return;
            dragHeight=(int)Math.Round(Math.Min(1,Math.Max(0,(e.GetPosition(chart).X-52)/(chart.ActualWidth-64)))*(profile.pts.Count-1));
            dragHeight=Enumerable.Range(0,profile.pts.Count).Where(i=>profile.pts[i].pin).OrderBy(i=>Math.Abs(i-dragHeight)).First();
            chart.CaptureMouse();SetHeight(e.GetPosition(chart));
        };
        chart.MouseMove+=(s,e)=>{if(dragHeight>=0)SetHeight(e.GetPosition(chart));};
        chart.MouseUp+=(s,e)=>{dragHeight=-1;chart.ReleaseMouseCapture();Design(false);};
        Btn("ProfileBtn").Click+=(s,e)=>Design(false);
        Btn("ResetZ").Click+=(s,e)=>{pins.Clear();Design(false);};
        Btn("HideZ").Click+=(s,e)=>El<Border>("Profile").Visibility=Visibility.Collapsed;
        Btn("ApplyEdit").Click+=(s,e)=>ApplyStage();
        Btn("CancelEdit").Click+=(s,e)=>{Discard();Report("Preview cancelled.");};
        Btn("Selection").Click+=(s,e)=>{if(doc.selected.Length>0)Reflow(new Shape[0],true,false,true);else Report("Select a road or parcel.");};
        Btn("Entire").Click+=(s,e)=>Reflow(new Shape[0],true,true,true);
        foreach(string op in new[]{"Straighten","Smooth","Insert","Delete point","Offset"}){
            var btn=new Button{Content=op,Padding=new Thickness(8,5,8,5)};
            btn.Click+=(s,e)=>RoadTool(op);El<WrapPanel>("RoadOps").Children.Add(btn);
        }
    }
}
