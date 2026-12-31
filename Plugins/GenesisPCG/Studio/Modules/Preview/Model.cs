using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using P=System.Windows.Point;
using V=System.Windows.Vector;
partial class Studio {
    class Diorama:FrameworkElement {
        public Studio app;public double yaw=-.32,tilt=.76,mag=1;public P? from;
        protected override void OnRender(DrawingContext dc){app.RenderModel(dc,this);}
    }
    Diorama model;
    Window floating;
    void InitModel(){
        model=new Diorama{app=this,ClipToBounds=true,Cursor=Cursors.Hand};
        El<Border>("ModelView").Child=model;
        model.MouseLeftButtonDown+=(s,e)=>{model.from=e.GetPosition(model);model.CaptureMouse();};
        model.MouseMove+=(s,e)=>{if(model.from.HasValue){var p=e.GetPosition(model);var delta=p-model.from.Value;model.from=p;
            model.yaw+=delta.X*.012;model.tilt=Math.Max(.15,Math.Min(1.55,model.tilt+delta.Y*.01));model.InvalidateVisual();}};
        model.MouseLeftButtonUp+=(s,e)=>{model.from=null;model.ReleaseMouseCapture();};
        model.MouseWheel+=(s,e)=>{model.mag=Math.Max(.25,Math.Min(40,model.mag*(e.Delta>0?1.18:.85)));model.InvalidateVisual();};
        Btn("ResetModel").Click+=(s,e)=>{model.mag=1;model.yaw=-.32;model.tilt=.76;model.InvalidateVisual();};
        Btn("ExpandModel").Click+=(s,e)=>ExpandPreview();
    }
    void ExpandPreview(){
        if(floating!=null){floating.Close();return;}
        var pane=El<Border>("ModelView");pane.Child=null;
        floating=new Window{Title="Genesis Studio   /   3D Preview",Width=920,Height=640,Owner=window,Content=model,Background=Hue("#121B19")};
        floating.Closed+=(s,e)=>{floating.Content=null;floating=null;pane.Child=model;Btn("ExpandModel").Content="Expand";};
        Btn("ExpandModel").Content="Dock";floating.Show();
    }
    static StreamGeometry Face(P[] p,bool closed=true){
        var g=new StreamGeometry();using(var c=g.Open()){c.BeginFigure(p[0],closed,closed);for(int i=1;i<p.Length;i++)c.LineTo(p[i],true,false);}g.Freeze();return g;
    }
    void RenderModel(DrawingContext dc,Diorama v){
        double w=v.ActualWidth,h=v.ActualHeight;
        dc.DrawRectangle(Hue("#13211E"),null,new Rect(0,0,w,h));if(w<5||h<5)return;
        var edits=(ghost??(roadBeforeView?null:stagedPlan?.items)??new Shape[0]).ToDictionary(f=>f.id);
        var all=doc.items.Where(f=>!edits.ContainsKey(f.id)&&(roadBeforeView||!(stagedPlan?.remove?.Contains(f.id)??false))).Concat(edits.Values).Concat(proposal).Where(f=>Shown(f)&&f.Count()>1).ToArray();
        var picked=all.Where(f=>doc.selected.Contains(f.id)).ToArray();
        var bounds=Rect.Empty;
        if(picked.Length==0&&ground!=null)bounds=new Rect(ground.x,ground.y,ground.dx,ground.dy);
        else foreach(var f in picked.Length>0?picked:all)bounds.Union(Outline(f,false).Bounds);
        if(bounds.IsEmpty){TextAt(dc,"Capture terrain or draw a footprint",new P(14,22),Brushes.LightGray);return;}
        var origin=new P(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);
        double cs=Math.Cos(v.yaw),sn=Math.Sin(v.yaw),ct=Math.Cos(v.tilt),st=Math.Sin(v.tilt);
        double size=Math.Max(2000,Math.Max(bounds.Width,bounds.Height));
        double scale=.96*v.mag*Math.Min(w/(Math.Abs(cs)*bounds.Width+Math.Abs(sn)*bounds.Height+size*.12),h/((Math.Abs(sn)*bounds.Width+Math.Abs(cs)*bounds.Height)*st+size*.18));
        double baseZ=ground?.Height(origin)??(picked.Length>0?picked[0].points[2]:all.First().points[2]);
        if(double.IsNaN(baseZ))baseZ=ground?.min??0;
        double Depth(P p)=>(p.X-origin.X)*sn+(p.Y-origin.Y)*cs;
        P Project3(P p,double z)=>new P(w/2+scale*((p.X-origin.X)*cs-(p.Y-origin.Y)*sn),h*.55+scale*(Depth(p)*st-(z-baseZ)*ct));
        if(ground!=null){
            var t=ground;int stride=Math.Max(1,(int)(Math.Min(1,size/t.dx)*t.w/32));
            var cells=new List<(double,P[],double)>();
            for(int y=0;y<t.h-1;y+=stride)for(int x=0;x<t.w-1;x+=stride){
                P At(int i,int j)=>new P(t.x+i*t.dx/(t.w-1),t.y+j*t.dy/(t.h-1));
                var p=At(x,y);if((p-origin).Length>size*2)continue;
                int u=Math.Min(t.w-1,x+stride),b=Math.Min(t.h-1,y+stride);
                var pts=new[]{p,At(u,y),At(u,b),At(x,b)};
                var heights=new[]{t.z[y*t.w+x],t.z[y*t.w+u],t.z[b*t.w+u],t.z[b*t.w+x]};
                if(heights.Min()<-1e30)continue;
                cells.Add((Depth(p),pts.Select((q,i)=>Project3(q,heights[i])).ToArray(),(heights.Average()-t.min)/Math.Max(1,t.max-t.min)));
            }
            foreach(var cell in cells.OrderBy(x=>x.Item1)){
                var c=cell.Item3;var fill=new SolidColorBrush(Color.FromRgb((byte)(42+c*54),(byte)(74+c*59),(byte)(58+c*26)));
                dc.DrawGeometry(fill,new Pen(fill,1),Face(cell.Item2));
            }
        }
        foreach(var f in all.OrderBy(f=>Building(f)?1:0).ThenBy(f=>Depth(Mid(f)))){
            if((Mid(f)-origin).Length>size*2&&f.closed)continue;
            var pts=Ring(f);var sel=doc.selected.Contains(f.id);double z=Enumerable.Range(0,f.Count()).Max(i=>f.points[3*i+2]);
            if(f.curve){
                var geom=Outline(f,false).GetFlattenedPathGeometry(10,ToleranceType.Absolute);
                pts=geom.Figures.SelectMany(fig=>new[]{fig.StartPoint}.Concat(fig.Segments.OfType<PolyLineSegment>().SelectMany(seg=>seg.Points))).ToArray();
                if(pts.Length<2)pts=Ring(f);
            }
            if(!f.closed){
                bool bend=DisplayBend(f,out var round);
                if(bend)pts=round;
                dc.DrawGeometry(null,new Pen(sel?Brushes.Gold:Hue("#A2ABAA"),Math.Max(1,scale*f.size)),Face(pts.Select((p,i)=>Project3(p,f.curve||bend?z:f.points[3*i+2])).ToArray(),false));continue;
            }
            var roof=pts.Select(p=>Project3(p,z+f.size)).ToArray();
            if(Building(f))for(int i=0;i<pts.Length;i++){
                int j=(i+1)%pts.Length;
                dc.DrawGeometry(Hue("#7A8980"),null,Face(new[]{Project3(pts[i],z),Project3(pts[j],z),roof[j],roof[i]}));
            }
            dc.DrawGeometry(sel?Brushes.Gold:IsVilla(f)?Hue("#EAC36D"):f.layer=="Housing"?Hue("#D7DACA"):ColorOf(f.layer),new Pen(Hue("#596A60"),.65),Face(roof));
        }
    }
}
