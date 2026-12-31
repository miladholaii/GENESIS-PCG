using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;
using V=System.Windows.Vector;

partial class Studio {
    class FrontageTarget {
        public string id;
        public int side;
        public P[] ring;
        public Edge[] edges;
        public Block block;
        public string[] memberIds;
        public string Key=>StableId("development/"+id+"/"+side);
    }

    FrontageTarget developmentTarget;
    FrontageTarget districtHover;
    Network developmentNetwork;
    PlanDoc networkDocument;
    Shape[] developmentPreview=Array.Empty<Shape>();
    string[] developmentRemove=Array.Empty<string>();
    bool drawDevelopment;
    FrontageTarget groupingBlock;
    P? rangeStart;

    void ClearFrontage(){
        developmentTarget=null;districtHover=null;groupingBlock=null;rangeStart=null;drawDevelopment=false;placeDevelopment=null;
        developmentPreview=Array.Empty<Shape>();developmentRemove=Array.Empty<string>();
        board?.InvalidateVisual();
    }

    Network DevelopmentNetwork(){
        if(developmentNetwork==null||networkDocument?.rev!=doc.rev||networkDocument?.map!=doc.map){
            developmentNetwork=new Network(doc.items.Where(f=>!Road(f)||Links(f).development==null));
            networkDocument=doc;
        }
        return developmentNetwork;
    }

    static StreamGeometry AreaOf(P[] ring){
        var geometry=new StreamGeometry();
        using(var path=geometry.Open()){
            path.BeginFigure(ring[0],true,true);
            path.PolyLineTo(ring.Skip(1).ToArray(),true,false);
        }
        geometry.Freeze();return geometry;
    }

    double FrontageOffset(Shape road,int side){
        var section=Links(road).section;
        if(section==null)return Corridor(road);
        double walk=side<0?section.left:section.right;
        bool curb=side<0?section.curbL:section.curbR;
        return road.size/2+walk*100+(curb?15:0);
    }

    P[] StreetStations(Shape road){
        var samples=new List<P>();
        for(int i=0;i<road.Count()-1;i++)
            for(int j=0,n=Math.Min(64,SpanSamples(road,i));j<n;j++)samples.Add(OnSpan(road,i,j/(double)n));
        samples.Add(road.At(road.Count()-1));
        if(road.closed)samples.Add(samples[0]);
        return samples.ToArray();
    }

    FrontageTarget Frontage(string id,int side,P? from=null,P? to=null){
        var road=doc.items.FirstOrDefault(x=>x.id==id&&RoadLayer(x)&&x.Count()>1);
        if(road==null)return null;
        var stations=StreetStations(road);
        string rangeKey="";
        if(from.HasValue&&to.HasValue){
            (int segment,double t) Nearest(P point){
                return Enumerable.Range(0,stations.Length-1)
                    .Select(i=>(segment:i,t:Project(stations[i],stations[i+1],point)))
                    .OrderBy(x=>(stations[x.segment]+(stations[x.segment+1]-stations[x.segment])*x.t-point).LengthSquared).First();
            }
            var start=Nearest(from.Value);var end=Nearest(to.Value);
            if(start.segment+start.t>end.segment+end.t){var swap=start;start=end;end=swap;}
            P At((int segment,double t) x)=>stations[x.segment]+(stations[x.segment+1]-stations[x.segment])*x.t;
            rangeKey="/"+(start.segment+start.t).ToString("F4",System.Globalization.CultureInfo.InvariantCulture)+
                "/"+(end.segment+end.t).ToString("F4",System.Globalization.CultureInfo.InvariantCulture);
            var points=new[]{At(start)}.Concat(stations.Skip(start.segment+1).Take(end.segment-start.segment))
                .Concat(new[]{At(end)}).ToArray();
            stations=points.Where((p,i)=>i==0||(p-points[i-1]).Length>1).ToArray();
            if(stations.Length<2||Enumerable.Range(1,stations.Length-1).Sum(i=>(stations[i]-stations[i-1]).Length)<700)return null;
        }
        double setback=FrontageOffset(road,side);
        P[] Offset(double extra)=>stations.Select((p,i)=>{
            var delta=stations[Math.Min(stations.Length-1,i+1)]-stations[Math.Max(0,i-1)];
            if(delta.Length<1)return p;
            delta.Normalize();
            return p+new V(-delta.Y,delta.X)*(side*(setback+extra));
        }).ToArray();
        return new FrontageTarget{id=id+rangeKey,side=side,ring=Offset(0).Concat(Offset(1800).Reverse()).ToArray(),
            edges=stations.Skip(1).Select((b,i)=>new Edge{a=stations[i],b=b,road=road}).ToArray()};
    }

    void SelectFrontage(string id,int side){
        var target=Frontage(id,side);
        if(target!=null)OpenDevelopment(target);
    }

    FrontageTarget DistrictPoint(P point){
        var network=DevelopmentNetwork();
        var block=network.blocks.Where(b=>b.Contains(point)).OrderBy(b=>b.bounds.Width*b.bounds.Height).FirstOrDefault();
        return block==null?null:BlockTarget(network,block);
    }

    FrontageTarget BlockTarget(Network network,Block block){
        var siblings=network.blocks.Where(b=>b.key==block.key)
            .OrderBy(b=>b.bounds.Left).ThenBy(b=>b.bounds.Top)
            .ThenBy(b=>b.bounds.Width).ThenBy(b=>b.bounds.Height).ToArray();
        string id=siblings.Length==1?block.key:block.key+"/"+Array.IndexOf(siblings,block);
        return new FrontageTarget{id=id,ring=block.corners,edges=block.sides,block=block,memberIds=new[]{id}};
    }

    void StartBlockSelection(){
        CloseContext();DevelopmentNetwork();Tool("DetectBlock");
        Status("Click inside a road loop, or Ctrl-click adjoining blocks and then click to finish.");
    }

    FrontageTarget JoinBlocks(FrontageTarget a,FrontageTarget b){
        if(a==null)return b;
        if(b.memberIds.All(a.memberIds.Contains))return a;
        var sides=a.block.sides.Concat(b.block.sides).ToArray();
        var set=new HashSet<Edge>(sides);
        if(!sides.Any(e=>set.Contains(e.twin)))return null;
        var outer=sides.Where(e=>!set.Contains(e.twin)).ToArray();
        var byStart=outer.GroupBy(e=>e.a).ToDictionary(g=>g.Key,g=>g.ToArray());
        var ordered=new List<Edge>();var next=outer.First();
        do{
            ordered.Add(next);
            if(!byStart.TryGetValue(next.b,out var choices)||choices.Length!=1)return null;
            next=choices[0];
        }while(next!=outer[0]&&ordered.Count<outer.Length);
        if(ordered.Count!=outer.Length||next!=outer[0])return null;
        var points=ordered.Select(e=>e.a).ToArray();
        var bounds=AreaOf(points).Bounds;
        var members=a.memberIds.Concat(b.memberIds).Distinct().OrderBy(id=>id).ToArray();
        var key=StableId(String.Join(";",members));
        return new FrontageTarget{id=key,memberIds=members,ring=points,edges=ordered.ToArray(),
            block=new Block{key=key,corners=points,sides=ordered.ToArray(),bounds=bounds}};
    }

    void PaintDevelopment(DrawingContext dc){
        void Band(FrontageTarget target,string color,string border){
            if(target==null)return;
            dc.DrawGeometry(Hue(color),new Pen(Hue(border),1.25),AreaOf(target.ring.Select(Screen).ToArray()));
        }
        var selected=Picked();
        if(ghost==null&&stagedPlan?.roadMove!=true&&MapDetail!=0&&developmentTarget==null&&!Drawing&&mode=="Select"&&(page=="Roads"||page=="City Planning")&&selected.Length==1&&RoadLayer(selected[0])){
            Band(Frontage(selected[0].id,-1),"#2465CFA7","#5670D6AB");
            Band(Frontage(selected[0].id,1),"#2465CFA7","#5670D6AB");
        }
        Band(districtHover,"#2554CC8F","#9575EFB4");
        Band(groupingBlock,"#3454CC8F","#B075EFB4");
        Band(developmentTarget,"#3254CC8F","#B075EFB4");
        if(rangeStart.HasValue)dc.DrawEllipse(Hue("#ABF6CD"),null,Screen(rangeStart.Value),5,5);
        foreach(var f in developmentPreview)
            dc.DrawGeometry(f.closed?Hue("#A86ADAAF"):null,new Pen(Hue("#ABF6CD"),f.closed?1.4:3),Outline(f,true));
    }

    bool PressDevelopment(P point,bool additive){
        if(mode=="FrontageRange"&&developmentTarget!=null){
            if(!HitTest(developmentTarget.ring,point)){Status("Choose a point in the highlighted frontage.");return true;}
            if(!rangeStart.HasValue){rangeStart=point;Status("Choose the other end of the frontage.");board.InvalidateVisual();return true;}
            var part=Frontage(developmentTarget.edges[0].road.id,developmentTarget.side,rangeStart,point);
            if(part==null){rangeStart=null;Status("Select at least 7 m of frontage.");}
            else OpenDevelopment(part);
            return true;
        }
        if(mode=="DetectBlock"){
            var target=DistrictPoint(point);
            if(target==null)Status("No closed block here. Check that the road ends actually meet.");
            else if(additive){
                var combined=JoinBlocks(groupingBlock,target);
                if(combined==null)Status("Choose a block sharing a boundary with the current selection.");
                else{groupingBlock=combined;Status("Block added. Ctrl-click another or click to finish.");board.InvalidateVisual();}
            }else{
                var combined=JoinBlocks(groupingBlock,target)??groupingBlock??target;
                OpenDevelopment(combined);
            }
            return true;
        }
        if(Drawing||mode!="Select"||developmentTarget!=null||(page!="Roads"&&page!="City Planning"))return false;
        var selected=Picked();
        var road=selected.Length==1?selected[0]:null;
        if(road==null||!RoadLayer(road)||road.Count()<2)return false;
        foreach(int side in new[]{-1,1}){
            var target=Frontage(road.id,side);
            if(HitTest(target.ring,point)&&!doc.items.Any(f=>Lot(f)&&Outline(f,false).FillContains(point))){
                OpenDevelopment(target);return true;
            }
        }
        return false;
    }

    bool InDevelopment(FrontageTarget target,Shape shape){
        var area=AreaOf(target.ring);
        var outline=Outline(shape,false);
        return area.FillContains(outline,.5,ToleranceType.Absolute);
    }

    bool ClearFootprint(Shape shape,FrontageTarget target,Site terrain,IEnumerable<Geometry> occupied){
        if(!Valid(shape)||!InDevelopment(target,shape))return false;
        var outline=Outline(shape,false);
        if(occupied.Any(other=>outline.Bounds.IntersectsWith(other.Bounds)&&
            outline.FillContainsWithDetail(other)!=IntersectionDetail.Empty))return false;
        if(terrain==null)return true;
        bool Usable(P p){int k=terrain.Index(p);return k>=0&&terrain.mask[k]==0&&!double.IsNaN(ground.Height(p));}
        return Enumerable.Range(0,shape.Count()).Select(shape.At).All(Usable)&&
            terrain.Area(outline.Bounds,0).Where(k=>outline.FillContains(terrain.At(k))).All(k=>terrain.mask[k]==0);
    }

    IEnumerable<Edge> FrontageRuns(Edge[] edges){
        foreach(var edge in edges){
            double length=(edge.b-edge.a).Length;
            if(length<1)continue;
            yield return edge;
        }
    }

    // Sample by travelled distance, so short tessellation segments of a spline
    // still provide full-size frontage and a stable orientation.
    IEnumerable<P[]> FrontageQuads(Edge[] edges,int side,double width,double depth,bool district){
        var runs=new List<List<Edge>>();
        foreach(var edge in FrontageRuns(edges)){
            if(runs.Count==0||runs.Last().Last().road.id!=edge.road.id||
                (runs.Last().Last().b-edge.a).Length>1)runs.Add(new List<Edge>());
            runs.Last().Add(edge);
        }
        foreach(var run in runs){
            var cumulative=new double[run.Count+1];
            for(int i=0;i<run.Count;i++)cumulative[i+1]=cumulative[i]+(run[i].b-run[i].a).Length;
            var start=run[0];double setback=FrontageOffset(start.road,side);
            if(district&&V.Multiply(start.b-start.a,start.road.At(1)-start.road.At(0))<0)
                setback=Math.Max(FrontageOffset(start.road,-1),FrontageOffset(start.road,1));
            double step=width+95,margin=district?setback+120:80;
            P At(double s){
                int k=Array.BinarySearch(cumulative,s);
                if(k>=0)return k==run.Count?run.Last().b:run[k].a;
                k=~k-1;
                return run[k].a+(run[k].b-run[k].a)*((s-cumulative[k])/(cumulative[k+1]-cumulative[k]));
            }
            for(double s=margin;s+width<=cumulative.Last()-margin;s+=step){
                P a=At(s),b=At(s+width);
                var axis=b-a;if(axis.Length<width*.82)continue;
                axis.Normalize();var n=new V(-axis.Y,axis.X)*side;
                if(side<0){var swap=a;a=b;b=swap;}
                yield return new[]{a+n*(setback+95),b+n*(setback+95),
                    b+n*(setback+95+depth),a+n*(setback+95+depth)};
            }
        }
    }

    Shape InteriorAlley(FrontageTarget target,RoadSection section,int alternate,Site terrain,IEnumerable<Geometry> occupied,Edge[] roads){
        var bounds=target.block.bounds;
        var candidates=target.edges.Where(e=>(e.b-e.a).Length>15).ToArray();
        if(candidates.Length==0)return null;
        var mid=new P(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);
        var area=AreaOf(target.ring);
        foreach(var a in candidates.OrderBy(e=>e.Distance(mid)).Take(20)){
            P start=a.a+(a.b-a.a)*.5;
            foreach(var b in candidates.Where(e=>e!=a).OrderByDescending(e=>e.Distance(start)).Take(20)){
                P end=b.a+(b.b-b.a)*.5;
                double length=(end-start).Length;
                if(length<2500||(alternate>0&&length>Math.Max(bounds.Width,bounds.Height)*.8))continue;
                var axis=(end-start)/length;var normal=new V(-axis.Y,axis.X);
                bool CrossesRoad(Edge edge){
                    if(edge.road.id==a.road.id||edge.road.id==b.road.id)return false;
                    var direction=edge.b-edge.a;double denominator=Cross(end-start,direction);
                    if(Math.Abs(denominator)<.001)return false;
                    double along=Cross(edge.a-start,direction)/denominator,other=Cross(edge.a-start,end-start)/denominator;
                    return along>.001&&along<.999&&other>=0&&other<=1;
                }
                if(roads.Any(CrossesRoad))continue;
                double pad=section.width*50+Math.Max(section.left,section.right)*100+30;
                bool clear=true;
                double grade=terrain?.grade??.15,last=ground?.Height(start)??0;
                int steps=Math.Max(12,(int)Math.Ceiling(length/150));
                for(int i=1;i<steps;i++){
                    var p=start+(end-start)*(i/(double)steps);
                    var z=ground?.Height(p)??0;
                    int k=terrain?.Index(p)??0;
                    if(!area.FillContains(p)||double.IsNaN(z)||Math.Abs(z-last)/(length/steps)>grade||
                       terrain!=null&&(k<0||terrain.mask[k]!=0)||
                       roads.Any(e=>e.road.id!=a.road.id&&e.road.id!=b.road.id&&
                           e.Distance(p)<pad+Math.Max(FrontageOffset(e.road,-1),FrontageOffset(e.road,1)))||
                       i>1&&i<steps-1&&occupied.Any(g=>g.FillContains(p)||g.FillContains(p+normal*pad)||g.FillContains(p-normal*pad))){
                        clear=false;break;
                    }
                    last=z;
                }
                if(!clear||Math.Abs((ground?.Height(end)??0)-last)/(length/steps)>grade)continue;
                var road=Create(new[]{start,end},false,false);road.layer="Alley";
                ApplyRoadSection(road,section,Links(road));
                return road;
            }
        }
        return null;
    }

    Shape[] GenerateDevelopment(FrontageTarget target,string name,string use,string pattern,double width,
        int seed,RoadSection alley,RoadSection secondary,out int rejected,out bool alleyFailed){
        var existing=doc.items.Where(f=>!developmentRemove.Contains(f.id)).ToArray();
        var terrain=ground==null?null:site?.g==ground?site:Analyze();
        var occupied=existing.Where(f=>Lot(f)||f.closed&&(f.layer=="Water"||f.layer=="Exclude"))
            .Select(f=>(Geometry)Outline(f,false)).ToList();
        var bounds=AreaOf(target.ring).Bounds;
        var nearbyRoads=DevelopmentNetwork().links.Where(edge=>bounds.IntersectsWith(new Rect(edge.a,edge.b))).ToArray();
        var result=new List<Shape>();
        void Record(Shape item){
            var link=Links(item);link.development=target.Key;link.district=target.block==null?null:target.Key;
            link.neighborhoodName=name;link.seed=seed;link.zoneUse=use;item.meta=codec.Serialize(link);
            result.Add(item);
        }
        Shape interior=alley==null?null:InteriorAlley(target,alley,0,terrain,occupied,nearbyRoads);
        bool primaryFits=interior!=null;
        if(interior==null&&secondary!=null)interior=InteriorAlley(target,secondary,1,terrain,occupied,nearbyRoads);
        alleyFailed=alley!=null&&interior==null;
        var quads=FrontageQuads(target.edges,target.side==0?1:target.side,width,1450,target.block!=null);
        var streetEdges=new List<Edge>(nearbyRoads);
        void AddInternalStreet(Shape street){
            Record(street);
            var e=new Edge{a=street.At(0),b=street.At(1),road=street};
            streetEdges.Add(e);
            quads=quads.Concat(FrontageQuads(new[]{e},1,width,1450,true))
                .Concat(FrontageQuads(new[]{e},-1,width,1450,true));
        }
        if(interior!=null){
            AddInternalStreet(interior);
            if(secondary!=null&&primaryFits){
                var additional=InteriorAlley(target,secondary,0,terrain,occupied,streetEdges.ToArray());
                if(additional!=null)AddInternalStreet(additional);
            }
        }
        var options=Patterns().Where(p=>p.kind==(use=="Market"?"mixed":"home")||use!="Market"&&p.kind=="apartment").ToArray();
        var chosen=Patterns().FirstOrDefault(p=>p.id==pattern);
        var random=new Random(seed);
        rejected=0;
        foreach(var quad in quads.Take(450)){
            var ordered=chosen==null?options.OrderBy(p=>random.Next()).ToArray():new[]{chosen};
            Shape match=null;
            foreach(var recipe in ordered){
                if(!TryFitPattern(recipe,quad,false,out var footprint,out _))continue;
                var item=Create(footprint,true,false);
                item.layer=use=="Market"?"Market":"Housing";item.size=recipe.storeys*310;
                var data=Links(item);data.pattern=recipe.id;item.meta=codec.Serialize(data);
                if(!ClearFootprint(item,target,terrain,occupied))continue;
                if(streetEdges.Any(e=>footprint.Any(p=>e.Distance(p)<Math.Min(FrontageOffset(e.road,-1),FrontageOffset(e.road,1))+28)))continue;
                match=item;break;
            }
            if(match==null){rejected++;continue;}
            var entrance=streetEdges.OrderBy(e=>e.Distance(Mid(match))).First();
            var access=Links(match);
            access.entranceRoad=entrance.road.id;access.entranceId=StableId("main/"+match.id);
            access.roads=new[]{entrance.road.id};
            match.meta=codec.Serialize(access);
            Record(match);occupied.Add(Outline(match,false));
        }
        return result.ToArray();
    }

    void OpenDevelopment(FrontageTarget target){
        ClearFrontage();Mode("Select");board.Focus();developmentTarget=target;
        roadSettingsOpen=false;drawerRoadId=null;inspectedSection=null;
        var body=ContextBody(target.block==null?(target.side<0?"Building · left frontage":"Building · right frontage"):"Building · enclosed block");
        var inputs=new WrapPanel();body.Children.Add(inputs);
        void Field(string title,FrameworkElement control){
            var p=new StackPanel{Margin=new Thickness(4,0,12,3)};
            p.Children.Add(new TextBlock{Text=title});p.Children.Add(control);inputs.Children.Add(p);
        }
        var prior=doc.items.Select(Links).FirstOrDefault(item=>item.development==target.Key);
        var name=new TextBox{Text=prior?.neighborhoodName??"",Width=135};
        if(target.block!=null)Field("Neighborhood",name);
        var use=new ComboBox{ItemsSource=new[]{"Housing","Market","Luxury"},SelectedItem=prior?.zoneUse??"Housing",Width=108};
        Field("Use",use);
        var width=new TextBox{Text="8",Width=57};Field("Frontage m",width);
        var choices=new[]{"Automatic"}.Concat(Patterns().Where(p=>p.kind!="park").Select(p=>p.id)).ToArray();
        var pattern=new ComboBox{ItemsSource=choices,SelectedIndex=0,Width=153};
        Field("Building pattern",pattern);
        var primary=new ComboBox{ItemsSource=new[]{"No internal alley"}.Concat(RoadPresets.Skip(2).Take(4)).ToArray(),SelectedIndex=0,Width=145};
        var secondary=new ComboBox{ItemsSource=new[]{"None","Residential alley","Narrow alley"},SelectedIndex=0,Width=135};
        if(target.block!=null){Field("Internal connection",primary);Field("Second / fallback",secondary);}
        var ops=new WrapPanel();body.Children.Add(ops);
        void Action(string title,Action handler){
            var button=new Button{Content=title,Padding=new Thickness(9,4,9,4)};
            button.Click+=(s,e)=>Run(handler);ops.Children.Add(button);
        }
        string Use()=>use.SelectedItem as string??"Housing";
        string Pattern()=>pattern.SelectedItem as string??"Automatic";
        double Width(){
            if(!double.TryParse(width.Text,out double m)||m<6||m>25)throw new Exception("Frontage must be 6–25 m. Use 6–8 m for compact homes.");
            return m*100;
        }
        void Preview(bool randomize){
            int seed=randomize?new Random().Next(1000000):ActiveSeed;
            var alley=primary.SelectedIndex>0?Preset(primary.SelectedIndex+1):null;
            var fallback=alley!=null&&secondary.SelectedIndex>0?Preset(secondary.SelectedIndex+2):null;
            developmentRemove=doc.items.Where(f=>!f.locked&&!Links(f).manual&&Links(f).development==target.Key).Select(f=>f.id).ToArray();
            developmentPreview=GenerateDevelopment(target,name.Text.Trim(),Use(),Pattern(),Width(),seed,alley,fallback,out int skipped,out bool failed);
            Status($"{developmentPreview.Count(Lot)} building previews · {developmentPreview.Count(Road)} internal alleys · {skipped} frontages skipped"+
                (failed?" · no internal alley fits the terrain/clearance rules":""));
            board.InvalidateVisual();
        }
        Action("Draw footprint",()=>{
            ink=Use()=="Market"?"Market":"Housing";
            El<TextBox>("Dimension").Text="6.2";
            drawDevelopment=true;Mode("Polygon");Status("Draw inside the highlighted area. Right-click to finish.");
        });
        if(target.block==null)Action("Select range",()=>{
            rangeStart=null;Mode("FrontageRange");Status("Click the two ends of the frontage you want to use.");
        });
        Action("Place pattern",()=>{
            Mode("PlaceAlong");Status("Click a suitable frontage near the desired building location.");
            placeDevelopment=point=>{
                var current=developmentRemove;developmentRemove=Array.Empty<string>();
                try{
                    var items=GenerateDevelopment(target,name.Text.Trim(),Use(),Pattern(),Width(),ActiveSeed,null,null,out _,out _).Where(Lot);
                    var item=items.OrderBy(f=>(Mid(f)-point).LengthSquared).FirstOrDefault();
                    if(item==null||(Mid(item)-point).Length>1800){Status("No fitting footprint near that point.");return;}
                    MarkManual(item);Commit(new[]{item},action:"Place frontage pattern");
                }finally{developmentRemove=current;}
            };
        });
        Action("Preview",()=>Preview(false));
        Action("Random preview",()=>Preview(true));
        Action("Apply preview",()=>{
            if(developmentPreview.Length==0){Status("Preview a fitting layout first.");return;}
            Commit(developmentPreview,developmentRemove,Array.Empty<string>(),action:"Develop selected streets");
        });
        Action("Discard preview",()=>{developmentPreview=Array.Empty<Shape>();developmentRemove=Array.Empty<string>();board.InvalidateVisual();});
        ShowContext();board.InvalidateVisual();
    }
    Action<P> placeDevelopment;

    bool ValidateDevelopmentDraw(Shape shape){
        if(!drawDevelopment||developmentTarget==null)return true;
        var terrain=ground==null?null:site?.g==ground?site:Analyze();
        if(!ClearFootprint(shape,developmentTarget,terrain,doc.items.Where(Lot).Select(f=>(Geometry)Outline(f,false)))){
            Status("Keep the footprint inside the highlighted area and clear of buildings and protected terrain.");return false;
        }
        var meta=Links(shape);meta.development=developmentTarget.Key;shape.meta=codec.Serialize(meta);
        drawDevelopment=false;return true;
    }
}
