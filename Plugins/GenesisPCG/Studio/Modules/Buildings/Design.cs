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
    bool Drawing=>mode=="LevelPen"||mode=="Line"||mode=="Curve"||mode=="Polygon"||mode=="Zone"||mode=="Sculpt";
    bool AtStart(P q)=>Drawing&&draft.Count>=3&&(Screen(draft[0])-q).Length<=12;
    void ClosePath(){
        if(draft.Count>0){
            if(!Drawing||draft.Count<3){Report("Add at least three corners.");return;}
            if((draft.Last()-draft.First()).Length<1)draft.RemoveAt(draft.Count-1);
            if(mode=="LevelPen"||mode=="Zone"||mode=="Sculpt"){Finish();return;}
            var f=Create(draft,true,mode=="Curve");
            if(RoadLayer(f)){ProfileRoad(f);ApplyDraftRoad(f);}
            if(!Valid(f)){Report("Check the boundary for crossings and terrain coverage.");return;}
            if(Lot(f)&&!ValidateDevelopmentDraw(f))return;
            if(Lot(f))MarkManual(f);
            if(Building(f))Place(f);else Commit(new[]{f});
            Mode("Select");return;
        }
        var a=Picked();if(a.Length!=1||a[0].locked||a[0].Count()<3){Report("Select an unlocked spline with 3+ points.");return;}
        var current=a[0].Copy();current.closed=!current.closed;

        if(current.closed)MarkManual(current);Commit(new[]{current});
    }
    void ToggleCurve(){
        var a=Picked();if(a.Length==0||a.Any(x=>x.locked)){Report("Select an unlocked spline.");return;}
        var list=a.Select(x=>x.Copy()).ToArray();foreach(var f in list){f.curve=!f.curve;if(f.closed)MarkManual(f);}
        if(list.Any(Road))Reflow(list);else Commit(list);
    }
    void Vertex(bool add){
        var a=Picked();if(a.Length!=1||a[0].locked){Report("Select one editable shape.");return;}
        var f=a[0].Copy();if(Road(f)){RoadTool(add?"Insert":"Delete point");return;}
        var pts=Ring(f).ToList();int k=lastVertex>=0&&lastVertex<pts.Count?lastVertex:0;
        if(add)pts.Insert(k+1,pts[k]+(pts[(k+1)%pts.Count]-pts[k])*.5);
        else if(pts.Count>(f.closed?3:2))pts.RemoveAt(k);else return;
        var changed=Create(pts,f.closed,f.curve,f);changed.id=f.id;MarkManual(changed);Commit(new[]{changed});
    }
    bool Fuse=>El<CheckBox>("Fuse").IsChecked==true&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
    // Translate the whole footprint to a parallel face, never warp individual corners.
    void FaceSnap(Shape f){
        if(!Fuse||f.curve||El<CheckBox>("Snap").IsChecked!=true)return;
        var ring=Ring(f);var g=Outline(f,false);var bounds=g.Bounds;
        double best=Math.Min(75,9/zoom);bounds.Inflate(best,best);V delta=new V();
        foreach(var b in doc.items.Where(b=>Building(b)&&b.id!=f.id&&!b.curve)){
            var h=Outline(b,false);if(!bounds.IntersectsWith(h.Bounds))continue;
            if(Geometry.Combine(g,h,GeometryCombineMode.Intersect,null).GetArea()>1)return;
            for(int j=0;j<b.Count();j++){
                var a=b.At(j);var d=b.At((j+1)%b.Count())-a;double len=d.Length;d.Normalize();
                var n=new V(-d.Y,d.X);
                for(int i=0;i<ring.Length;i++){
                    var x=ring[i]-a;var y=ring[(i+1)%ring.Length]-a;
                    if(Math.Abs(V.Multiply(n,x-y))>.05)continue;
                    double u=x*d,v=y*d;
                    if(Math.Min(len,Math.Max(u,v))-Math.Max(0,Math.Min(u,v))<30)continue;
                    double dist=x*n;
                    if(Math.Abs(dist)<best){best=Math.Abs(dist);delta=-n*dist;}
                }
            }
        }
        if(delta.Length>.001)for(int i=0;i<ring.Length;i++)Put(f,i,ring[i]+delta);
    }
    void Place(Shape f){
        if(!Valid(f)){Report("Invalid footprint.");return;}
        MarkManual(f);
        if(!Fuse){Commit(new[]{f});return;}
        Geometry g=Outline(f,false);
        var parts=new List<Shape>{f};
        foreach(var b in doc.items.Where(x=>Building(x)&&x.id!=f.id)){
            var h=Outline(b,false);
            if(!g.Bounds.IntersectsWith(h.Bounds)||Geometry.Combine(g,h,GeometryCombineMode.Intersect,null).GetArea()<4)continue;
            if(b.locked){Report("Locked building. Move stopped.");return;}
            g=Geometry.Combine(g,h,GeometryCombineMode.Union,null);parts.Add(b);
        }
        if(parts.Count<2){Commit(new[]{f});return;}
        var pts=Polygon(g);
        if(pts==null||pts.Count>1024){Report("Cannot join footprints with holes or over 1024 points.");return;}
        var joined=Create(pts,true,false,f);joined.id=f.id;joined.size=parts.Max(b=>b.size);
        if(ground==null)for(int i=0;i<joined.Count();i++)joined.points[i*3+2]=f.points[2];
        RecordParents(joined,parts.ToArray());
        Commit(new[]{joined},parts.Skip(1).Select(x=>x.id).ToArray(),new[]{joined.id});
    }
    void Sketch(DrawingContext dc){
        if(mode=="Brush")dc.DrawEllipse(Hue("#226AE0A7"),new Pen(Hue("#98FFCE"),1.5),Screen(cursor),BrushRadius*zoom,BrushRadius*zoom);
        if(draft.Count==0)return;
        var color=Hue("#F7CC75");var a=Screen(draft[0]);var end=Screen(cursor);
        if(mode=="ZeroArea"){
            dc.DrawRectangle(Hue("#2977E5BC"),new Pen(Hue("#98FFCE"),1.5){DashStyle=DashStyles.Dash},new Rect(a,end));return;
        }
        var trail=draft.Concat(new[]{cursor}).ToArray();
        if(mode=="Curve"&&trail.Length>=3)dc.DrawGeometry(null,new Pen(color,2),Outline(NewCurve(trail),true));
        for(int i=0;i<draft.Count;i++){
            var p=Screen(draft[i]);var q=Screen(trail[i+1]);
            if(mode!="Curve"||trail.Length==2)dc.DrawLine(new Pen(color,2){DashStyle=i==draft.Count-1?DashStyles.Dash:DashStyles.Solid},p,q);
            dc.DrawRectangle(Hue("#14231F"),new Pen(Brushes.White,1.5),new Rect(p-new V(4,4),new Size(8,8)));
        }
        if(AtStart(end)){
            dc.DrawEllipse(null,new Pen(Hue("#65FFC0"),2.5),a,12,12);
            var p=a+new V(12,-36);dc.DrawRoundedRectangle(Hue("#162721"),new Pen(Hue("#87F7BF"),1),new Rect(p,new Size(139,28)),4,4);
            TextAt(dc,"Click to close spline",p+new V(10,5),Brushes.White);
        }
        if(mode=="Measure")TextAt(dc,((cursor-draft[0]).Length/100).ToString("N2")+" m",end+new V(10,-22),Brushes.White,15);
    }
    Shape NewCurve(P[] points){var f=NewZone("Boundary",points);f.closed=false;f.curve=true;return f;}
    void KeyTool(KeyEventArgs e){
        if(Keyboard.Modifiers!=ModifierKeys.None)return;
        switch(e.Key){case Key.V:Tool("Select");break;case Key.P:Tool("Pan");break;case Key.L:Tool("Line");break;case Key.C:Tool("Curve");break;case Key.M:Tool("Measure");break;case Key.F:FitMap();break;}
    }

    int handleIndex,handleSign;
    static double[] HandleData(Shape f){
        if(!string.IsNullOrEmpty(f.meta)&&f.meta.Contains("\"handles\":[")){
            try{return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<LinkData>(f.meta).handles;}catch{}
        }
        return null;
    }
    static V Tangent(Shape f,int i,double[] h){
        int n=f.Count();
        if(h!=null&&h.Length==2*n)return new V(h[i*2],h[i*2+1]);
        return (f.At(i+1<n?i+1:f.closed?0:n-1)-f.At(i>0?i-1:f.closed?n-1:0))*.5;
    }
    void DrawHandles(DrawingContext dc,Shape f){
        var h=HandleData(f);var pen=new Pen(Hue("#FFC86A"),1.4);
        for(int i=0;i<f.Count();i++)foreach(int sign in new[]{-1,1}){
            var p=Screen(f.At(i));var q=p+Tangent(f,i,h)*(sign*zoom/3);
            dc.DrawLine(pen,p,q);dc.DrawEllipse(Hue("#FFCE75"),null,q,4,4);
        }
    }
    bool GrabHandle(P q){
        var list=Picked();if(list.Length!=1||list[0].locked||!list[0].curve)return false;
        var f=list[0];var h=HandleData(f);
        for(int i=0;i<f.Count();i++)foreach(int sign in new[]{-1,1})
            if((Screen(f.At(i))+Tangent(f,i,h)*(sign*zoom/3)-q).Length<6&&(Screen(f.At(i))-q).Length>5){
                drag="handle";handleIndex=i;handleSign=sign;ghost=new[]{f.Copy()};board.CaptureMouse();return true;
            }
        return false;
    }
    void MoveHandle(P p){
        var f=ghost[0];var m=Links(f);
        if(m.handles==null||m.handles.Length!=2*f.Count())m.handles=Enumerable.Range(0,f.Count()).SelectMany(i=>{var t=Tangent(f,i,null);return new[]{t.X,t.Y};}).ToArray();
        var v=(p-f.At(handleIndex))*(3*handleSign);m.handles[2*handleIndex]=v.X;m.handles[2*handleIndex+1]=v.Y;f.meta=codec.Serialize(m);
    }
}
