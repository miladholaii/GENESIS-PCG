using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    sealed class MapFeature {
        public Shape item;
        public Rect bounds;
        public int order;
    }

    Shape[] indexedItems;
    Tiles<MapFeature> mapIndex;
    MapFeature[] overviewRoads;
    Dictionary<string,Dictionary<P,int>> density;
    string densityLayers;
    StreamGeometry[] densityBands;
    readonly Brush[] densityShades={Hue("#2468C5A5"),Hue("#4268C5A5"),Hue("#6468C5A5"),Hue("#8868C5A5")};
    readonly Dictionary<string,DrawingGroup> roadBands=new Dictionary<string,DrawingGroup>();
    Dictionary<string,Geometry> screenPaths=new Dictionary<string,Geometry>();
    P pathOffset;
    double pathZoom;
    bool presentationMap,fullMapDetail;
    int MapDetail=>fullMapDetail?2:zoom<.004?0:zoom<.018?1:2;

    void IndexMap(){
        if(ReferenceEquals(indexedItems,doc.items))return;
        indexedItems=doc.items;
        mapIndex=new Tiles<MapFeature>();
        density=new Dictionary<string,Dictionary<P,int>>();
        var roads=new List<MapFeature>();
        for(int i=0;i<indexedItems.Length;i++){
            var f=indexedItems[i];
            if(f.Count()<2)continue;
            var bounds=Outline(f,false).Bounds;
            if(Road(f))bounds.Inflate(400+f.size/2,400+f.size/2);
            var entry=new MapFeature{item=f,bounds=bounds,order=i};
            mapIndex.Add(bounds,entry);
            if(Road(f)&&f.layer!="Alley")roads.Add(entry);
            if(!Building(f))continue;
            var center=Mid(f);
            var cell=new P(Math.Floor(center.X/6400)*6400,Math.Floor(center.Y/6400)*6400);
            if(!density.TryGetValue(f.layer,out var counts))density[f.layer]=counts=new Dictionary<P,int>();
            counts.TryGetValue(cell,out int count);counts[cell]=count+1;
        }
        overviewRoads=roads.ToArray();
        screenPaths.Clear();roadBands.Clear();densityBands=null;
    }

    IEnumerable<Shape> MapNear(Rect bounds){
        IndexMap();
        return mapIndex.Query(bounds).Where(f=>f.bounds.IntersectsWith(bounds)).OrderBy(f=>f.order).Select(f=>f.item);
    }
    IEnumerable<Shape> MapVisible(Rect bounds,HashSet<string> picked){
        IndexMap();
        if(MapDetail!=0)return MapNear(bounds);
        return overviewRoads.Where(f=>f.bounds.IntersectsWith(bounds)).Select(f=>f.item)
            .Concat(picked.Count==0?Array.Empty<Shape>():Picked()).Distinct();
    }
    Geometry MapPath(Shape f,bool transient){
        if(transient)return DisplayPath(f);
        if(pathZoom!=zoom||pathOffset!=offset){screenPaths.Clear();roadBands.Clear();pathZoom=zoom;pathOffset=offset;}
        if(!screenPaths.TryGetValue(f.id,out var geometry)){
            geometry=DisplayPath(f);
            if(geometry.CanFreeze)geometry.Freeze();
            screenPaths[f.id]=geometry;
        }
        return geometry;
    }
    void PaintDensity(DrawingContext dc){
        if(MapDetail!=0)return;
        IndexMap();
        var visible=density.Keys.Where(k=>!layers.TryGetValue(k,out var check)||check.IsChecked==true).ToArray();
        var signature=string.Join("|",visible);
        if(densityBands==null||signature!=densityLayers){
            var counts=new Dictionary<P,int>();
            foreach(var layer in visible)foreach(var pair in density[layer]){
                counts.TryGetValue(pair.Key,out int count);counts[pair.Key]=count+pair.Value;
            }
            int Band(int n)=>n>=18?3:n>=9?2:n>=4?1:0;
            densityBands=Enumerable.Range(0,4).Select(band=>{
                var geometry=new StreamGeometry();
                using(var path=geometry.Open())foreach(var cell in counts.Where(pair=>Band(pair.Value)==band)){
                    var p=cell.Key;
                    path.BeginFigure(p,true,true);
                    path.LineTo(p+new Vector(6150,0),true,false);
                    path.LineTo(p+new Vector(6150,6150),true,false);
                    path.LineTo(p+new Vector(0,6150),true,false);
                }
                geometry.Freeze();return geometry;
            }).ToArray();
            densityLayers=signature;
        }
        dc.PushTransform(new MatrixTransform(zoom,0,0,zoom,offset.X,offset.Y));
        for(int i=0;i<densityBands.Length;i++)dc.DrawGeometry(densityShades[i],null,densityBands[i]);
        dc.Pop();
    }
    void PaintRoadSection(DrawingContext dc,Shape road){
        if(!roadBands.TryGetValue(road.id,out var drawing)){
            var points=rounded082.TryGetValue(road.id,out var rounded)?rounded:StreetStations(road);
            var section=SectionOf(road);
            var normals=points.Select((p,i)=>{
                var direction=points[Math.Min(i+1,points.Length-1)]-points[Math.Max(0,i-1)];
                if(direction.LengthSquared<.001)return new Vector();
                direction.Normalize();return new Vector(-direction.Y,direction.X);
            }).ToArray();
            drawing=new DrawingGroup();
            using(var target=drawing.Open()){
                void Strip(double start,double end,string color){
                    if(end-start<.01)return;
                    var polygon=points.Select((p,i)=>Screen(p+normals[i]*(start*100)))
                        .Concat(points.Select((p,i)=>Screen(p+normals[i]*(end*100))).Reverse()).ToArray();
                    target.DrawGeometry(Hue(color),null,AreaOf(polygon));
                }
                double half=section.width/2,l=half+(section.curbL?.15:0),r=half+(section.curbR?.15:0);
                Strip(-half,half,section.surface=="Gravel"?"#766A54":section.surface=="Paving"?"#64635B":"#49585F");
                Strip(-l-section.left,-l,"#7F8F89");Strip(r,r+section.right,"#7F8F89");
                Strip(-l,-half,"#C5CCB8");Strip(half,r,"#C5CCB8");
                if(section.median>0)Strip(-section.median/2,section.median/2,"#718064");
            }
            drawing.Freeze();roadBands[road.id]=drawing;
        }
        dc.DrawDrawing(drawing);
    }
    void SetMapDisplay(bool presentation){
        presentationMap=presentation;
        Btn("MapDraft").Background=presentation?Brushes.Transparent:Hue("#285F4E");
        Btn("MapPresentation").Background=presentation?Hue("#285F4E"):Brushes.Transparent;
        UpdateMapLegend();board.InvalidateVisual();
    }
    void UpdateMapLegend(){
        var detail=MapDetail==0?"Network & density":MapDetail==1?"Blocks & footprints":"Street detail";
        UpdateTerrainIcons();
        Label("MapLegend").Text=$"{(view=="Buildability"?"Suitability":view)}  ·  {detail}";
    }
}
