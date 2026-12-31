using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using D=System.Collections.Generic.Dictionary<string,object>;
using P=System.Windows.Point;

partial class Studio {
    string[] terrainMoves=Array.Empty<string>(),pendingTerrainMoves;
    P? roadMoveConflict;
    bool roadBeforeView,roadChecking;
    StreamGeometry roadCutPreview,roadFillPreview;

    D[] TerrainHistory(string[] target){
        int shared=0;
        while(shared<terrainMoves.Length&&shared<target.Length&&terrainMoves[shared]==target[shared])shared++;
        var commands=terrainMoves.Skip(shared).Reverse().Select(id=>new D{{"id",id},{"redo",false}})
            .Concat(target.Skip(shared).Select(id=>new D{{"id",id},{"redo",true}})).ToArray();
        return commands.Length==0?null:commands;
    }

    void ReviewOrReflow(Shape[] edits){
        bool review=El<CheckBox>("ReviewRoadMoves").IsChecked==true&&edits.Any(Road);
        if(review){
            Discard();roadChecking=true;
            Label("RoadMoveSummary").Text="Checking connected roads, parcels and terrain…";
            Btn("AcceptRoadMove").IsEnabled=false;Btn("RoadCompare").IsEnabled=false;
            Btn("LocateRoadConflict").Visibility=Visibility.Collapsed;
            El<Border>("RoadMoveReview").Visibility=Visibility.Visible;
        }
        Reflow(edits,preview:review,roadMove:review);
    }

    void ShowRoadMoveReview(int blocks,IEnumerable<Shape> edits,Exception problem){
        var items=edits.ToArray();
        roadChecking=false;roadBeforeView=false;
        roadMoveConflict=problem==null?(P?)null:(problem as Conflict)?.pos??Mid(items.First());
        Label("RoadMoveSummary").Text=problem?.Message??$"{items.Count(Road)} roads · {blocks} blocks · {items.Count(Lot)} lots updated"
            +(stagedPlan?.bed!=null?" · local cut/fill":"");
        if(problem==null&&stagedPlan?.bed is Site grade){
            double cut=0,fill=0;
            roadCutPreview=new StreamGeometry();roadFillPreview=new StreamGeometry();
            using(var cuts=roadCutPreview.Open())
            using(var fills=roadFillPreview.Open()){
                var half=new Vector(grade.sx/2,grade.sy/2);
                for(int i=0;i<grade.z.Length;i++){
                    if(grade.z[i]==NoWrite)continue;
                    double delta=grade.z[i]-grade.g.z[i];
                    if(delta>0)fill+=delta;else cut-=delta;
                    if(Math.Abs(delta)<2)continue;
                    var target=delta>0?fills:cuts;
                    var start=grade.At(i)-half;
                    target.BeginFigure(start,true,true);
                    target.LineTo(start+new Vector(grade.sx,0),true,false);
                    target.LineTo(start+new Vector(grade.sx,grade.sy),true,false);
                    target.LineTo(start+new Vector(0,grade.sy),true,false);
                }
            }
            roadCutPreview.Freeze();roadFillPreview.Freeze();
            double scale=grade.sx*grade.sy/1e6;
            Label("RoadMoveSummary").Text+=$"\nEstimated cut {cut*scale:0.#} m³ · fill {fill*scale:0.#} m³";
            if(!roadCutPreview.IsEmpty()||!roadFillPreview.IsEmpty())Label("RoadMoveSummary").Text+=" · amber cut / blue fill";
        }
        Btn("AcceptRoadMove").IsEnabled=problem==null;
        Btn("RoadCompare").IsEnabled=problem==null;
        Btn("RoadCompare").Content="Show before";
        Btn("LocateRoadConflict").Visibility=problem==null?Visibility.Collapsed:Visibility.Visible;
        var road=items.FirstOrDefault(Road);
        El<ContentControl>("RoadReviewSection").Content=road==null?null:new SectionDrawing{Compact=true,Height=38,Width=136,Section=SectionOf(road)};
        El<Border>("RoadMoveReview").Visibility=Visibility.Visible;
        board.InvalidateVisual();model?.InvalidateVisual();
    }

    void PaintRoadEarthwork(DrawingContext dc){
        if(roadBeforeView||roadCutPreview==null)return;
        dc.PushTransform(new MatrixTransform(zoom,0,0,zoom,offset.X,offset.Y));
        dc.DrawGeometry(Hue("#55ECA559"),null,roadCutPreview);
        dc.DrawGeometry(Hue("#556ACFEF"),null,roadFillPreview);
        dc.Pop();
    }

    void PaintRoadMove(DrawingContext dc){
        if(ghost!=null)foreach(var road in ghost.Where(Road)){
            var g=DisplayPath(road);
            dc.DrawGeometry(null,new Pen(Hue("#4055E4AC"),Math.Max(8,(2*Corridor(road)+500)*zoom)),g);
            dc.DrawGeometry(null,new Pen(Hue("#8AF2C7"),2.6),g);
        }
        if(stagedPlan?.roadMove==true&&!roadBeforeView){
            var old=new HashSet<string>(stagedPlan.items.Select(f=>f.id));
            var pen=new Pen(Hue("#AAD3A5"),1.6){DashStyle=DashStyles.Dash};
            foreach(var item in doc.items.Where(f=>old.Contains(f.id)))dc.DrawGeometry(null,pen,MapPath(item,false));
            foreach(var item in stagedPlan.items.Where(Lot))
                dc.DrawGeometry(Hue("#3381FFCE"),new Pen(Hue("#81FFCE"),2),DisplayPath(item));
        }
        if(El<Border>("RoadMoveReview").Visibility==Visibility.Visible&&roadMoveConflict.HasValue){
            var p=Screen(roadMoveConflict.Value);
            dc.DrawEllipse(Hue("#452611"),new Pen(Brushes.Orange,2),p,12,12);
            TextAt(dc,"!",p+new Vector(-2,-9),Brushes.Orange,14);
        }
    }

    void MoveRoadFrontages(PlanDoc current,Dictionary<string,Shape> changes,Network old,Network next){
        var roads=changes.Values.Where(Road).ToDictionary(f=>f.id);
        var before=old.links.ToLookup(e=>e.road.id);
        foreach(var lot in current.items.Where(Building)){
            var link=Links(lot);
            var id=link.entranceRoad;
            if(changes.ContainsKey(lot.id)||link.arcSide!=0||id==null||!roads.TryGetValue(id,out var road))continue;
            var from=before[id].OrderBy(e=>e.Distance(Mid(lot))).FirstOrDefault();
            if(from==null||road.Count()!=from.road.Count())continue;
            var center=Mid(lot);
            // Both paths use the same subdivisions to keep the corresponding station stable.
            int segment=-1;double station=0,best=double.MaxValue;
            for(int i=0;i<road.Count()-1;i++)for(int s=0;s<16;s++){
                var a=OnSpan(from.road,i,s/16.0);var b=OnSpan(from.road,i,(s+1)/16.0);
                double part=Project(a,b,center);var dist=(a+(b-a)*part-center).LengthSquared;
                if(dist<best){best=dist;segment=i;station=(s+part)/16;}
            }
            var start=OnSpan(from.road,segment,station);var end=OnSpan(road,segment,station);
            if(lot.locked||link.manual){
                if((end-start).Length>300)throw new Conflict(center,"Road move would disconnect protected frontage");
                continue;
            }
            Vector Direction(Shape f){
                var v=OnSpan(f,segment,Math.Min(1,station+.01))-OnSpan(f,segment,Math.Max(0,station-.01));
                if(v.Length<.001)throw new Conflict(center,"Collapsed road frontage");
                v.Normalize();return v;
            }
            var previous=Direction(from.road);var direction=Direction(road);
            double c=Vector.Multiply(previous,direction),sine=Cross(previous,direction);
            var item=lot.Copy();
            for(int i=0;i<item.Count();i++){
                var d=lot.At(i)-start;
                Put(item,i,end+new Vector(c*d.X-sine*d.Y,sine*d.X+c*d.Y));
            }
            if(!Valid(item)||next.links.Any(e=>Touch(item,e)))throw new Conflict(Mid(item),"Insufficient clearance for frontage "+item.id.Substring(0,5));
            link.frontageAngle+=Math.Atan2(sine,c);
            item.meta=codec.Serialize(link);changes[item.id]=item;
        }
    }

    Site GradeMovedRoads(PlanDoc current,Dictionary<string,Shape> changes,Site local,Dictionary<P,double> constraints,bool autoGrade){
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=16777216};
        var items=changes.Values.Where(f=>Road(f)||Building(f)&&!Links(f,serializer).manual).ToArray();
        if(!items.Any(Road))return null;
        var stationary=current.items.Where(f=>Road(f)&&!changes.ContainsKey(f.id))
            .SelectMany(f=>Enumerable.Range(1,f.Count()-1).Select(i=>new Edge{a=f.At(i-1),b=f.At(i),road=f})).ToArray();
        var solved=Engineer(items,local,stationary,constraints,serializer);
        if(!autoGrade)return null;
        var affected=new bool[solved.z.Length];
        Rect Bounds(P[] points)=>points.Aggregate(Rect.Empty,(r,p)=>{r.Union(p);return r;});
        foreach(var f in current.items.Where(f=>changes.ContainsKey(f.id)&&(Road(f)||Building(f))).Concat(items)){
            var path=Enumerable.Range(0,f.Count()).Select(f.At).ToArray();
            if(f.closed){
                foreach(int i in solved.Area(Bounds(path),0))
                    if(HitTest(path,solved.At(i)))affected[i]=true;
            }else{
                double pad=Corridor(f,Links(f,serializer))+180+Math.Max(solved.sx,solved.sy);
                for(int s=1;s<path.Length;s++){
                    var e=new Edge{a=path[s-1],b=path[s]};
                    foreach(int i in solved.Area(new Rect(e.a,e.b),pad))
                        if(e.Distance(solved.At(i))<=pad)affected[i]=true;
                }
            }
        }
        foreach(var e in stationary){
            double pad=Corridor(e.road,Links(e.road,serializer));
            foreach(int i in solved.Area(new Rect(e.a,e.b),pad))
                if(affected[i]&&e.Distance(solved.At(i))<pad)affected[i]=false;
        }
        foreach(var f in current.items.Where(f=>!changes.ContainsKey(f.id)&&Lot(f))){
            var ring=Enumerable.Range(0,f.Count()).Select(f.At).ToArray();
            foreach(int i in solved.Area(Bounds(ring),0))
                if(affected[i]&&HitTest(ring,solved.At(i)))affected[i]=false;
        }
        for(int i=0;i<affected.Length;i++)if(!affected[i]||solved.mask[i]!=0)solved.z[i]=NoWrite;
        return solved;
    }
}
