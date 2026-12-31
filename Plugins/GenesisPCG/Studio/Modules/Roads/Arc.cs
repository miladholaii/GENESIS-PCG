using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;
partial class Studio {
    void RoundHouse(){
        try{
            var pick=Picked();
            if(pick.Length!=1||!Building(pick[0])||pick[0].locked||pick[0].curve||pick[0].Count()>32)throw new Exception("Select one unlocked simple building.");
            var old=pick[0];double r=Setting("CornerRadius",.2,5)*100;
            var pts=new List<P>();int n=old.Count();
            double orientation=Math.Sign(Enumerable.Range(0,n).Sum(i=>Cross(old.At(i)-old.At(0),old.At((i+1)%n)-old.At(0))));
            for(int i=0;i<n;i++){
                var p=old.At(i);var u=old.At((i+n-1)%n)-p;var v=old.At((i+1)%n)-p;
                double max=.32*Math.Min(u.Length,v.Length);u.Normalize();v.Normalize();
                if(Cross(u,v)*orientation>=-.001){pts.Add(p);continue;}
                double half=Math.Acos(Math.Min(1,Math.Max(-1,Vector.Multiply(u,v))))/2;
                double d=Math.Min(max,r/Math.Tan(half));if(d<10){pts.Add(p);continue;}
                var bis=u+v;bis.Normalize();var center=p+bis*(d/Math.Cos(half));var start=p+u*d-center;
                for(int j=0;j<=8;j++){
                    double a=orientation*(Math.PI-2*half)*j/8;
                    pts.Add(center+new Vector(start.X*Math.Cos(a)-start.Y*Math.Sin(a),start.X*Math.Sin(a)+start.Y*Math.Cos(a)));
                }
            }
            var f=Create(pts,true,false,old);f.id=old.id;
            double z=Links(old).engineered?old.points[2]:Enumerable.Range(0,n).Average(i=>old.points[i*3+2]);
            for(int i=0;i<f.Count();i++)f.points[i*3+2]=z;
            if(!Valid(f))throw new Exception("Corner too small. Reduce radius.");
            MarkManual(f);var meta=Links(f);meta.engineered=true;meta.padZ=z;f.meta=codec.Serialize(meta);
            CheckConflicts(doc.items,new Dictionary<string,Shape>{{f.id,f}});
            Commit(new[]{f});Report("Rounded building protected as a manual edit. Undo to restore.");
        }catch(Exception ex){Report(ex.Message);}
    }
    void Bend(Shape f,P a,P b,int steps){
        double deg=Setting("ArcAngle",15,180),theta=deg*Math.PI/180;
        int sign=El<CheckBox>("ArcFlip").IsChecked==true?-1:1;
        var axis=b-a;double length=axis.Length;
        if(length<500)throw new Exception("Endpoints too close.");
        var normal=new Vector(-axis.Y,axis.X);normal.Normalize();
        double radius=length/(2*Math.Sin(theta/2));
        var m=Links(f);m.arcAngle=deg;m.walkL=Setting("WalkL",0,8)*100;m.walkR=Setting("WalkR",0,8)*100;
        if(radius<=f.size/2+Math.Max(m.walkL,m.walkR)+150)throw new Exception("Radius too small for this road.");
        var origin=a+axis*.5+normal*(sign*radius*Math.Cos(theta/2));
        var v=a-origin;
        f.points=new double[(steps+1)*3];f.meta=codec.Serialize(m);ProfileRoad(f);
        for(int i=0;i<=steps;i++){
            double t=sign*theta*i/steps;
            var p=origin+new Vector(v.X*Math.Cos(t)-v.Y*Math.Sin(t),v.X*Math.Sin(t)+v.Y*Math.Cos(t));
            Put(f,i,i==0?a:i==steps?b:p);
        }
        if(!Valid(f))throw new Exception("Keep the full arc on captured terrain.");
    }
    Shape ArcLot(Shape r,Shape old,int side,int start,int end){
        var info=Links(r);double walk=side<0?info.walkL:info.walkR;
        double front=r.size/2+walk+((r.size>320||r.layer=="Street")?47:15)+55;
        if(end>=r.Count())throw new Exception("Keep the original arc point count.");
        P Offset(int i,double distance){
            var v=r.At(Math.Min(r.Count()-1,i+1))-r.At(Math.Max(0,i-1));
            v.Normalize();var p=r.At(i)+new Vector(-v.Y,v.X)*(side*distance);
            if(i==start||i==end)p+=(r.At(i==start?i+1:i-1)-r.At(i))*.18;
            return p;
        }
        var ring=new List<P>();
        for(int i=start;i<=end;i++)ring.Add(Offset(i,front));
        for(int i=end;i>=start;i--)ring.Add(Offset(i,front+850));
        var f=Create(ring,true,false,old);
        if(old!=null)f.id=old.id;else{f.layer="Housing";f.size=620;}
        if(!Valid(f)||(ring[0]-ring[end-start]).Length<430||(ring.Last()-ring[end-start+1]).Length<350)
            throw new Exception("Arc homes need a wider radius. Increase the chord or turn houses off.");
        var m=Links(f);m.city=info.city;m.seed=info.seed;m.district=info.district;m.building=f.id;
        m.entranceId=StableId("main/"+f.id);m.entranceRoad=r.id;m.roads=new[]{r.id};
        m.arcSide=side;m.arcStart=start;m.arcEnd=end;m.block=StableId("arc/"+r.id+"/"+side);
        f.meta=codec.Serialize(m);return f;
    }
    void ArcPreview(P a,P b){
        ClearCity();
        try{
            if(ground==null)throw new Exception("Capture terrain first.");
            var road=Create(new[]{a,b},false,false);
            road.layer=ink=="Street"?"Street":"Alley";
            road.size=Setting("Dimension",2,30)*100;
            if(JoinEnabled){JoinEnds(road,doc.items);a=road.At(0);b=road.At(1);}
            var angle=Setting("ArcAngle",15,180);
            int lots=Math.Max((int)Math.Ceiling(angle/Setting("ArcMax",8,30)),(int)Math.Ceiling((b-a).Length*angle*Math.PI/360/Math.Sin(angle*Math.PI/360)/1400));
            int n=Math.Max(4,(int)Math.Ceiling(angle/lots/3));
            if(lots*n>512)throw new Exception("Shorten the arc.");
            Bind(new[]{road});Bend(road,a,b,lots*n);
            var batch=new List<Shape>{road};
            if(El<CheckBox>("ArcHomes").IsChecked==true){
                foreach(int side in new[]{-1,1})for(int j=0;j<lots;j++)batch.Add(ArcLot(road,null,side,j*n,(j+1)*n));
            }
            var bbox=Outline(road,false).Bounds;bbox.Inflate(road.size/2+50,road.size/2+50);
            if(doc.items.Any(x=>!Road(x)&&Outline(x,false).Bounds.IntersectsWith(bbox)))throw new Exception("Choose an open area for the arc.");
            CheckConflicts(doc.items,batch.ToDictionary(f=>f.id));
            var terrain=Analyze();
            var neighbours=doc.items.Where(x=>Road(x)&&Outline(x,false).Bounds.IntersectsWith(bbox)).ToArray();
            if(neighbours.Length>0){
                foreach(var lot in batch.Where(Lot).ToArray())
                    if(neighbours.Any(r=>Enumerable.Range(1,r.Count()-1).Any(i=>Touch(lot,new Edge{a=r.At(i-1),b=r.At(i),road=r}))))batch.Remove(lot);
            }
            proposalBed=Engineer(batch.ToArray(),terrain);
            if(neighbours.Length>0)proposalBed=null; // preserve existing grading until a whole-network solve
            if(doc.items.Length>0){
                var extent=bbox;
                foreach(var f in batch)extent.Union(Outline(f,false).Bounds);
                extent.Inflate(300,300);
                if(doc.items.Any(x=>!Road(x)&&Outline(x,false).Bounds.IntersectsWith(extent)))throw new Exception("Keep arc grading clear of existing features.");
                for(int k=0;k<terrain.z.Length;k++)if(!extent.Contains(terrain.At(k)))terrain.z[k]=NoWrite;
            }
            proposal=batch.ToArray();Btn("AcceptCity").IsEnabled=true;
            foreach(var f in batch)layers[f.layer].IsChecked=true;
            Mode("Select");board.InvalidateVisual();
            Label("CityStats").Text=angle+"° arc · "+(batch.Count-1)+" curved houses";
            Report("Preview ready. Apply city to build the arc.");
        }catch(Exception ex){ClearCity();Report(ex.Message);}
    }
    void UpdateArc(){
        try{
            var picked=Picked();
            if(picked.Length!=1||!Road(picked[0])||Links(picked[0]).arcAngle<=0)throw new Exception("Select one Arc road.");
            var f=picked[0].Copy();
            int sides=doc.items.Count(x=>Links(x).entranceRoad==f.id&&Links(x).arcSide==1);
            if(sides>0&&Setting("ArcAngle",15,180)>sides*Setting("ArcMax",8,30))throw new Exception("Bend exceeds the frontage limit.");
            Bend(f,f.At(0),f.At(f.Count()-1),f.Count()-1);Reflow(new[]{f});
        }catch(Exception ex){Report(ex.Message);}
    }
}
