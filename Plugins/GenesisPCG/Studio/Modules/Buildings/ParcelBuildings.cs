using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;
using V=System.Windows.Vector;

partial class Studio {
    Action<P> placeParcelBuilding;
    Shape[] failedParcels=Array.Empty<Shape>();

    static bool EditableParcel(Shape f)=>f.layer=="Parcel"&&f.closed&&!f.locked;

    Shape[] SameParcelBlock(Shape parcel){
        var link=Links(parcel);
        if(String.IsNullOrEmpty(link.cityGraphBlock))return new[]{parcel};
        return doc.items.Where(f=>EditableParcel(f)&&Links(f).city==link.city&&
            Links(f).cityGraphBlock==link.cityGraphBlock).ToArray();
    }

    Edge ParcelRoad(Shape parcel,Network network){
        var link=Links(parcel);
        var names=new HashSet<string>((link.cityGraphFrontage??"").Split(',').Select(s=>s.Trim()));
        var preferred=new HashSet<string>(doc.items.Where(Road).Where(r=>{
            var data=Links(r);return data.city==link.city&&names.Contains(data.cityGraphId);
        }).Select(r=>r.id));
        var points=Ring(parcel);
        var near=network.links.Select(e=>(edge:e,gap:points.Min(e.Distance)))
            .Where(item=>item.gap<Corridor(item.edge.road)+1200).ToArray();
        return near.OrderBy(x=>!preferred.Contains(x.edge.road.id)).ThenBy(x=>x.gap)
            .ThenBy(x=>x.edge.Distance(Mid(parcel))).Select(x=>x.edge).FirstOrDefault();
    }

    Shape FitParcelBuilding(Shape parcel,Edge street,Site terrain,IEnumerable<Geometry> occupied,
        SitePattern[] recipes,P? desired){
        if(street==null)return null;
        var axis=street.b-street.a;axis.Normalize();
        var normal=new V(-axis.Y,axis.X);
        if(V.Multiply(Mid(parcel)-street.a,normal)<0)normal=-normal;
        double U(P p)=>V.Multiply(p-street.a,axis);
        double W(P p)=>V.Multiply(p-street.a,normal);
        P At(double u,double w)=>street.a+axis*u+normal*w;
        var ring=Ring(parcel);
        double minU=ring.Min(U),maxU=ring.Max(U),minW=ring.Min(W),maxW=ring.Max(W);
        double roadClear=Corridor(street.road)+35;
        var area=new FrontageTarget{ring=ring};
        foreach(var recipe in recipes){
            double width=recipe.width*100+30,depth=recipe.depth*100+100;
            double u0=minU+width/2,u1=maxU-width/2,w0=Math.Max(minW+35,roadClear),w1=maxW-depth;
            if(u1<u0||w1<w0)continue;
            var options=new List<(double u,double w)>();
            for(double w=w0;w<=w1&&w<w0+6000;w+=95)
                for(double u=u0;u<=u1&&u<u0+10000;u+=85)options.Add((u,w));
            var aim=desired??At((u0+u1)/2,w0+depth/2);
            options.Add((Math.Max(u0,Math.Min(u1,U(aim))),Math.Max(w0,Math.Min(w1,W(aim)-depth/2))));
            foreach(var pos in options.OrderBy(p=>(At(p.u,p.w+depth/2)-aim).LengthSquared).Take(240)){
                double l=pos.u-width/2,r=pos.u+width/2;
                var quad=new[]{At(l,pos.w),At(r,pos.w),At(r,pos.w+depth),At(l,pos.w+depth)};
                if(!TryFitPattern(recipe,quad,false,out var footprint,out _))continue;
                var shape=Create(footprint,true,false);
                shape.layer=recipe.kind=="mixed"?"Market":"Housing";shape.size=recipe.storeys*310;
                if(!ClearFootprint(shape,area,terrain,occupied)||!HasFootprintSample(Outline(shape,false)))continue;
                var link=Links(shape);
                link.pattern=recipe.id;link.parcelSource=parcel.id;link.entranceRoad=street.road.id;
                link.frontageAngle=Math.Atan2(normal.Y,normal.X);
                shape.meta=codec.Serialize(link);
                return shape;
            }
        }
        return null;
    }

    Shape[] PlanParcelBuildings(IEnumerable<Shape> parcels,string pattern,P? desired,out Shape[] rejected){
        var selected=parcels.Where(EditableParcel).ToArray();
        if(selected.Length>128)throw new InvalidOperationException("Select at most 128 parcels at a time.");
        var terrain=ground==null?null:site?.g==ground?site:Analyze();
        var network=new Network(doc.items.Where(Road));
        var occupied=doc.items.Where(f=>Lot(f)||f.closed&&(f.layer=="Water"||f.layer=="Exclude"))
            .Select(f=>(Geometry)Outline(f,false)).ToList();
        var options=Patterns().Where(p=>p.kind!="park"&&(pattern=="Automatic"?p.kind!="mixed"&&p.width>=6&&p.width<=8:p.id==pattern)).ToArray();
        var built=new List<Shape>();
        var skipped=new List<Shape>();
        foreach(var parcel in selected){
            var area=Outline(parcel,false);
            if(doc.items.Any(f=>Lot(f)&&Links(f).parcelSource==parcel.id)||
               occupied.Any(g=>area.Bounds.IntersectsWith(g.Bounds)&&area.FillContainsWithDetail(g)!=IntersectionDetail.Empty)){
                skipped.Add(parcel);continue;
            }
            int offset=options.Length==0?0:Convert.ToInt32(parcel.id.Substring(0,6),16)%options.Length;
            var ordered=options.Skip(offset).Concat(options.Take(offset)).ToArray();
            var house=FitParcelBuilding(parcel,ParcelRoad(parcel,network),terrain,occupied,ordered,desired);
            if(house==null){skipped.Add(parcel);continue;}
            if(desired.HasValue)MarkManual(house);
            built.Add(house);occupied.Add(Outline(house,false));
        }
        rejected=skipped.ToArray();
        return built.ToArray();
    }

    Button OpenParcelBuilding(Shape[] parcels){
        if(parcels.Length==0||parcels.Any(f=>!EditableParcel(f)))throw new InvalidOperationException("Select unlocked Parcel items first.");
        CloseContext();ClearCity();Mode("Select");
        var revision=planRev;
        var body=ContextBody($"Build on selected parcels · {parcels.Length}");
        var tools=new WrapPanel();body.Children.Add(tools);
        var patterns=new ComboBox{ItemsSource=new[]{"Automatic"}.Concat(Patterns().Where(p=>p.kind!="park").Select(p=>p.id)).ToArray(),
            SelectedIndex=0,Width=180,Margin=new Thickness(3)};
        tools.Children.Add(patterns);
        Button Option(string title,Action action){
            var button=new Button{Content=title};
            button.Click+=(s,e)=>Run(action);tools.Children.Add(button);return button;
        }
        bool active=true;
        var planned=Array.Empty<Shape>();
        void Preview(Shape[] sites,P? desired){
            if(!active||revision!=planRev)throw new InvalidOperationException("The city plan changed. Select the parcels again.");
            proposal=planned=PlanParcelBuildings(sites,(string)patterns.SelectedItem,desired,out failedParcels);
            board.InvalidateVisual();
            Status($"{planned.Length} buildings fit · {failedParcels.Length} unavailable parcels highlighted.");
        }
        Option("Preview selected",()=>Preview(parcels,null));
        if(parcels.Length==1)Option("Preview block",()=>Preview(SameParcelBlock(parcels[0]),null));
        if(parcels.Length==1)Option("Place one by click",()=>{
            Mode("ParcelBuilding");
            placeParcelBuilding=point=>Run(()=>{
                if(!Outline(parcels[0],false).FillContains(point)){Status("Click inside the selected parcel.");return;}
                Preview(parcels,point);
            });
            board.Focus();Status("Click within the selected parcel to position the plan.");
        });
        var apply=Option("Apply buildings",()=>{
            if(!active||revision!=planRev||planned.Length==0||planned!=proposal)
                throw new InvalidOperationException("Preview a fitting layout first.");
            Commit(planned,select:Array.Empty<string>(),action:"Build on selected parcels");
            if(pending!=""){active=false;CloseContext();ClearCity();}
        });
        Option("Cancel",()=>{active=false;CloseContext();ClearCity();});
        RoadSettingsDock.Tag="ParcelBuildings";
        ShowContext();
        return apply;
    }

    void ClearParcelBuild(){
        if(!Equals(RoadSettingsDock.Tag,"ParcelBuildings"))return;
        RoadSettingsDock.Tag=null;
        failedParcels=Array.Empty<Shape>();placeParcelBuilding=null;
        if(mode=="ParcelBuilding")Mode("Select");
        ClearCity();
    }

    void PaintFailedParcels(DrawingContext dc){
        foreach(var parcel in failedParcels)
            dc.DrawGeometry(Hue("#64E06B65"),new Pen(Hue("#F29B91"),1.4),Outline(parcel,true));
    }
}
