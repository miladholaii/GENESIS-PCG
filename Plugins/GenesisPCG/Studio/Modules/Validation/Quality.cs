using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;
partial class Studio {
    class Finding {
        public Shape item;
        public P point;
        public string note;
        public Brush color;
    }
    readonly List<Finding> findings=new List<Finding>();
    int focusIssue=-1;
    void ClearChecks(){
        findings.Clear();focusIssue=-1;
        Label("AuditSummary").Text="Run checks after edits";
        board.InvalidateVisual();
    }
    void InspectPlan(){
        ClearChecks();
        var found=new List<Finding>();
        var ids=new HashSet<string>(doc.items.Where(Road).Select(f=>f.id),StringComparer.OrdinalIgnoreCase);
        var net=new Network(doc.items);
        var roads=new Tiles<Edge>();
        foreach(var e in net.links)roads.Add(new Rect(e.a,e.b),e);
        var footprints=new Tiles<Shape>();
        var boundary=LimitZone==null?null:Outline(LimitZone,false);
        var excluded=zones.Where(z=>z.meta=="Exclude").Select(z=>Outline(z,false)).ToArray();
        if(!double.TryParse(El<TextBox>("Grade").Text,out double max)||!(max>=1&&max<=25))max=15;
        foreach(var f in doc.items){
            void Flag(string msg,P p,bool warning=false){
                found.Add(new Finding{item=f,point=p,note=msg,color=warning?Brushes.Orange:Brushes.OrangeRed});
            }
            if(!Valid(f)){Flag("Invalid control polygon",f.At(0));continue;}
            var pts=Ring(f);
            if(ground!=null&&pts.Any(p=>double.IsNaN(ground.Height(p))))Flag("Outside terrain / missing sample",Mid(f));
            if(Road(f)){
                for(int i=1;i<pts.Length;i++){
                    var len=(pts[i]-pts[i-1]).Length;
                    if(Math.Abs(f.points[3*i+2]-f.points[3*i-1])*100>len*max+.1){
                        Flag("Spline grade exceeds "+max+"%",pts[i]);break;
                    }
                }
                if(new[]{pts.First(),pts.Last()}.All(p=>!roads.Query(new Rect(p.X-1,p.Y-1,2,2)).Any(e=>e.road!=f&&e.Distance(p)<1))
                  &&!net.graph.Values.Any(row=>row.Any(e=>e.road==f)&&row.Any(e=>e.road!=f)))Flag("Isolated road",Mid(f),true);
            }
            if(!Building(f))continue;
            var g=Outline(f,false);var box=g.Bounds;
            if(boundary!=null&&!boundary.FillContains(g))Flag("Outside boundary",Mid(f));
            if(excluded.Any(x=>Geometry.Combine(g,x,GeometryCombineMode.Intersect,null).GetArea()>1))Flag("No-build zone",Mid(f));
            foreach(var b in footprints.Query(box)){
                var h=Outline(b,false);
                if(box.IntersectsWith(h.Bounds)&&Geometry.Combine(g,h,GeometryCombineMode.Intersect,null).GetArea()>1){
                    Flag("Overlap with "+b.id.Substring(0,6),Mid(f));break;
                }
            }
            footprints.Add(box,f);
            var data=Links(f);
            if((data.roads??new string[0]).Any(k=>!ids.Contains(k))||(!string.IsNullOrEmpty(data.entranceRoad)&&!ids.Contains(data.entranceRoad)))Flag("Missing road reference",Mid(f));
            box.Inflate(3000,3000);
            if(!roads.Query(box).Any(e=>pts.Any(p=>e.Distance(p)<=3000)))Flag("Check access (>30 m from vertices)",Mid(f),true);
            if(ground!=null){
                var delta=pts.Select((p,i)=>f.points[i*3+2]-ground.Height(p)).Where(x=>!double.IsNaN(x)).ToArray();
                if(delta.Length>0&&delta.Min()>50)Flag("Check floating base",Mid(f),true);
                if(delta.Length>0&&delta.Max() < -50)Flag("Check buried base",Mid(f),true);
            }
        }
        findings.AddRange(found);
        Label("AuditSummary").Text=found.Count+" markers · "+found.Count(f=>f.color==Brushes.OrangeRed)+" errors";
        Status(Label("AuditSummary").Text+" · "+doc.items.Length+" applied items. Click markers or use Next."+(ground==null?" Terrain not checked.":""));
        board.InvalidateVisual();
    }
    void DrawChecks(DrawingContext dc){
        foreach(var issue in findings){
            P p=Screen(issue.point);
            if(p.X<0||p.Y<0||p.X>board.ActualWidth||p.Y>board.ActualHeight)continue;
            dc.DrawEllipse(issue.color,new Pen(Brushes.Black,1),p,6,6);
        }
    }
    bool PickCheck(P q){
        int i=findings.FindIndex(f=>(Screen(f.point)-q).Length<=8);
        if(i<0)return false;VisitCheck(i);return true;
    }
    void VisitCheck(int i){
        if(findings.Count==0){Status("No active markers. Run plan checks first.");return;}
        focusIssue=i%findings.Count;
        var f=findings[focusIssue];
        zoom=Math.Max(zoom,.08);
        offset=new P(board.ActualWidth*.5-f.point.X*zoom,board.ActualHeight*.5-f.point.Y*zoom);
        Label("AuditSummary").Text=(focusIssue+1)+" / "+findings.Count+" · "+f.item.id.Substring(0,6)+" · "+f.note;
        if(pending==""&&connected)SelectPlan(new[]{f.item.id});
        board.InvalidateVisual();
    }
}