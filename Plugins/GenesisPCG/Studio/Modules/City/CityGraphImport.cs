using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;

partial class Studio {
    sealed class CityGraphCollection {
        public string type {get;set;}
        public CityGraphFeature[] features {get;set;}
    }

    sealed class CityGraphFeature {
        public string type {get;set;}
        public CityGraphGeometry geometry {get;set;}
        public CityGraphProperties properties {get;set;}
    }

    sealed class CityGraphGeometry {
        public string type {get;set;}
        public object[] coordinates {get;set;}
    }

    sealed class CityGraphProperties {
        public string layer {get;set;}
        public string id {get;set;}
        public string level {get;set;}
        public double? roadbed_width {get;set;}
        public double? sidewalk_left_width {get;set;}
        public double? sidewalk_right_width {get;set;}
        public string fronting_roads {get;set;}
        public string block_id {get;set;}
        public string district_id {get;set;}
    }

    P CityGraphPoint(object coordinate){
        if(!(coordinate is IList xy)||xy.Count<2||
           !(xy[0] is int||xy[0] is long||xy[0] is double||xy[0] is decimal)||
           !(xy[1] is int||xy[1] is long||xy[1] is double||xy[1] is decimal))
            throw new InvalidDataException("CityGraph coordinates must be numeric local metres.");
        double x=Convert.ToDouble(xy[0]),y=Convert.ToDouble(xy[1]);
        if(!(Math.Abs(x)<=1000000&&Math.Abs(y)<=1000000))throw new InvalidDataException("CityGraph coordinates are out of range.");
        // Match CityGraph's SVG orientation when converting its north-up Y to plan Y-down.
        return new P(x*100,-y*100);
    }

    Shape[] ReadCityGraph(string path,P center){
        // CityGraph's GeoJSON uses a local XY plane in metres, not WGS84 longitude/latitude.
        if(new FileInfo(path).Length>8000000)throw new InvalidDataException("Choose a CityGraph export under 8 MB.");
        var source=File.ReadAllText(path);
        var collection=codec.Deserialize<CityGraphCollection>(source);
        if(collection?.type!="FeatureCollection"||collection.features==null)
            throw new InvalidDataException("Choose the combined citygraph.geojson export.");
        var rows=collection.features.Where(f=>f?.properties?.layer=="roads"||f?.properties?.layer=="parcels").ToArray();
        if(rows.Length==0||rows.Length>2000)throw new InvalidDataException("The combined export must contain 1–2,000 roads and parcels.");
        var sourceId=StableId(source);
        var items=new List<(CityGraphProperties properties,P[] points,bool parcel)>();
        var bounds=Rect.Empty;
        foreach(var feature in rows){
            var properties=feature.properties;
            bool parcel=properties.layer=="parcels";
            var geometry=feature.geometry;
            if(feature.type!="Feature"||geometry?.coordinates==null||String.IsNullOrWhiteSpace(properties.id)||properties.id.Length>128)
                throw new InvalidDataException("A CityGraph road or parcel has no valid identifier or geometry.");
            object[] vertices=geometry.coordinates;
            if(parcel){
                if(geometry.type!="Polygon"||vertices.Length!=1||!(vertices[0] is IList ring))
                    throw new InvalidDataException($"Parcel {properties.id} must be a single polygon without holes.");
                vertices=ring.Cast<object>().ToArray();
            }else if(geometry.type!="LineString")
                throw new InvalidDataException($"Road {properties.id} must be a LineString.");
            var clean=new List<P>();
            foreach(var value in vertices){
                var p=CityGraphPoint(value);
                if(clean.Count==0||(p-clean.Last()).Length>=1)clean.Add(p);
            }
            if(parcel&&clean.Count>1&&(clean[0]-clean.Last()).Length<1)clean.RemoveAt(clean.Count-1);
            if(clean.Count<(parcel?3:2)||clean.Count>1024)
                throw new InvalidDataException($"Check the vertex count for CityGraph feature {properties.id}.");
            foreach(var point in clean)bounds.Union(point);
            items.Add((properties,clean.ToArray(),parcel));
        }
        var delta=center-(bounds.TopLeft+(bounds.BottomRight-bounds.TopLeft)/2);
        var result=new List<Shape>();
        var ids=new HashSet<string>();
        foreach(var row in items){
            var props=row.properties;
            var points=row.points.Select(p=>p+delta).ToArray();
            var shape=Create(points,row.parcel,false);
            shape.id=StableId($"CityGraph/{sourceId}/{props.layer}/{props.id}");
            shape.visible=!row.parcel;
            var data=new LinkData{source="Imported",rules="CityGraph",manual=true,city=sourceId,
                cityGraphId=props.id,cityGraphBlock=props.block_id,cityGraphDistrict=props.district_id,
                cityGraphFrontage=props.fronting_roads,cityGraphLevel=props.level};
            if(row.parcel){
                shape.layer="Parcel";shape.size=1;
                shape.meta=codec.Serialize(data);
            }else{
                bool primary=props.level=="primary",local=props.level=="local";
                shape.layer=local?"Alley":"Street";
                var section=Preset(primary?1:local?3:2);
                section.width=props.roadbed_width??section.width;
                section.left=props.sidewalk_left_width??section.left;
                section.right=props.sidewalk_right_width??section.right;
                section.curbL=section.left>0;section.curbR=section.right>0;section.drain="None";
                if(!(section.width>=2&&section.width<=40&&section.left>=0&&section.left<=8&&section.right>=0&&section.right<=8))
                    throw new InvalidDataException($"Unsupported road or sidewalk width on {props.id}.");
                ApplyRoadSection(shape,section,data);
            }
            if(!ids.Add(shape.id)||!Valid(shape))throw new InvalidDataException($"Invalid CityGraph outline {props.id}. Check the captured terrain and the polygon geometry.");
            result.Add(shape);
        }
        return result.ToArray();
    }

    P CityGraphCenter()=>ground==null?new P():new P(ground.x+ground.dx/2,ground.y+ground.dy/2);

    void ImportCityGraph(){
        if(!connected||planRev==""||pending!="")throw new InvalidOperationException("Wait until Genesis is connected to its Unreal level.");
        var picker=new Microsoft.Win32.OpenFileDialog{Title="Import CityGraph streets and parcels",
            Filter="CityGraph GeoJSON (*.geojson)|*.geojson"};
        if(picker.ShowDialog(window)!=true)return;
        OpenCityGraphPreview(picker.FileName);
    }

    Button OpenCityGraphPreview(string path){
        var center=CityGraphCenter();
        var shapes=ReadCityGraph(path,center);
        if(shapes.Any(f=>doc.items.Any(item=>item.id==f.id)))
            throw new InvalidOperationException("This CityGraph export already exists in the level.");
        if(doc.items.Length>0&&MessageBox.Show(window,
            "The preview adds separate editable features. Check the placement against your existing plan before importing.",
            "Append CityGraph layout",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return null;
        Fire("CityMode");ClearCity();Discard();
        proposal=shapes;
        var body=ContextBody("CityGraph import");
        var label=new TextBlock{Text=$"{shapes.Count(Road)} road segments · {shapes.Count(f=>f.layer=="Parcel")} parcels  |  Click the map to reposition the preview."};
        body.Children.Add(label);
        var controls=new WrapPanel();body.Children.Add(controls);
        var commit=new Button{Content="Import layout"};
        var cancel=new Button{Content="Cancel"};
        controls.Children.Add(commit);controls.Children.Add(cancel);
        var revision=planRev;var map=planMap;
        cityGraphMove=point=>Run(()=>{
            if(proposal!=shapes){CloseContext();return;}
            var next=ReadCityGraph(path,point);
            proposal=shapes=next;
            board.InvalidateVisual();
        });
        cancel.Click+=(s,e)=>CloseContext();
        commit.Click+=(s,e)=>Run(()=>{
            if(revision!=planRev||map!=planMap||proposal!=shapes){
                CloseContext();throw new InvalidOperationException("The plan changed. Open the CityGraph file again.");
            }
            if(pending!="")throw new InvalidOperationException("Wait for the current Unreal operation.");
            Commit(shapes,select:Array.Empty<string>(),action:"Import CityGraph layout");
            if(pending!="")CloseContext();
        });
        Mode("CityGraphPlace");ShowContext();FitCityGraph(shapes);board.Focus();
        return commit;
    }

    Action<P> cityGraphMove;

    void FitCityGraph(Shape[] features){
        var bounds=Rect.Empty;
        foreach(var item in features)foreach(var p in Ring(item))bounds.Union(p);
        if(bounds.IsEmpty)return;
        window.UpdateLayout();
        zoom=Math.Max(.000001,Math.Min(6,Math.Min(Math.Max(100,board.ActualWidth-72)/Math.Max(bounds.Width,1),
            Math.Max(100,board.ActualHeight-72)/Math.Max(bounds.Height,1))));
        offset=new P(board.ActualWidth/2-(bounds.X+bounds.Width/2)*zoom,
            board.ActualHeight/2-(bounds.Y+bounds.Height/2)*zoom);
        UpdateMapLegend();
        board.InvalidateVisual();
    }

    void CloseCityGraphPreview(){
        if(cityGraphMove==null)return;
        cityGraphMove=null;
        ClearCity();
        if(mode=="CityGraphPlace")Mode("Select");
    }
}
