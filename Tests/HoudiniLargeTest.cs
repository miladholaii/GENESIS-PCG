using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using P=System.Windows.Point;

partial class Studio {
    async Task TestHoudiniLarge() {
        string output = Environment.GetCommandLineArgs().Last();
        void Log(string message) => File.AppendAllText(output, message + Environment.NewLine);
        try {
            window.ShowInTaskbar=false;
            window.Left=-5000;
            El<CheckBox>("Watch").IsChecked=false;
            await Wait(()=>connected && planRev!="" && planMap.Contains("HoudiniLargeMapQA"),90);
            Fire("CityMode");
            Send("plan.capture");
            await Wait(()=>ground!=null && pending=="",60);
            if(Math.Abs(ground.dx/100-2016)>10 || Math.Abs(ground.dy/100-2016)>10)
                throw new Exception("Unexpected terrain dimensions.");
            Log($"Captured {ground.dx/100:0.#} × {ground.dy/100:0.#} m");
            ViewAs("Height");
            string cityGraph=Environment.GetEnvironmentVariable("GENESIS_TEST_CITYGRAPH");
            if(!String.IsNullOrEmpty(cityGraph)){
                var imported=ReadCityGraph(cityGraph,CityGraphCenter());
                if(imported.Length!=300||imported.Count(Road)!=174||imported.Count(f=>f.layer=="Parcel"&&!f.visible)!=126)
                    throw new Exception("CityGraph sample feature counts do not match.");
                var bounds=imported.SelectMany(Ring).Aggregate(Rect.Empty,(r,p)=>{r.Union(p);return r;});
                if(Math.Abs(bounds.Width/100-500)>1||Math.Abs(bounds.Height/100-500)>1)
                    throw new Exception("CityGraph metre-to-centimetre conversion failed.");
                Fire("SurfaceMode");
                var button=OpenCityGraphPreview(cityGraph);
                if(button==null||proposal.Length!=300||mode!="CityGraphPlace"||!El<Grid>("Plan").IsVisible)
                    throw new Exception("CityGraph preview did not open.");
                cityGraphMove(CityGraphCenter()+new Vector(100,50));
                if(Math.Abs(proposal[0].points[0]-imported[0].points[0]-100)>.01)
                    throw new Exception("CityGraph preview did not move to the requested point.");
                cityGraphMove(CityGraphCenter());
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Wait(()=>doc.items.Length==300&&pending=="",60);
                var roadItem=doc.items.First(f=>Road(f)&&Links(f).cityGraphId=="r0001");
                var section=Links(roadItem).section;
                if(section.width!=8||section.left!=2||section.right!=2||Math.Abs(roadItem.points[4]-roadItem.points[1]-14.2)>.1)
                    throw new Exception("CityGraph widths or source orientation changed on Unreal roundtrip.");
                if(!doc.items.Where(f=>f.layer=="Parcel").All(f=>f.closed&&!f.visible&&!String.IsNullOrEmpty(Links(f).cityGraphId)))
                    throw new Exception("CityGraph parcel metadata or visibility changed.");
                Log("CITYGRAPH IMPORT PASS 174 road splines, 126 parcel splines, 500 × 500 m");
                await Wait(()=>File.Exists(output+".citygraph-cooked"),120);
                if(Environment.GetEnvironmentVariable("GENESIS_TEST_PARCEL_BUILD")=="1"){
                    var parcels=doc.items.Where(EditableParcel).ToArray();
                    var predicted=PlanParcelBuildings(parcels,"Automatic",null,out var initialRejected);
                    if(predicted.Length<5||initialRejected.Length==0)throw new Exception("Test requires both fitting and rejected parcels.");
                    var sites=predicted.ToDictionary(item=>Links(item).parcelSource);
                    var firstBlock=parcels.Where(p=>sites.ContainsKey(p.id)).GroupBy(p=>Links(p).cityGraphBlock)
                        .OrderByDescending(group=>group.Count()).First().ToArray();
                    if(firstBlock.Length<2)throw new Exception("No test block with two fitting parcels.");
                    var first=firstBlock[0];
                    var manual=OpenParcelBuilding(new[]{first});
                    Action<string> firePanel=title=>{
                        var body=(StackPanel)((ContentControl)RoadSettingsDock.Child).Content;
                        var option=body.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
                            .Single(b=>(string)b.Content==title);
                        option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    firePanel("Place one by click");
                    placeParcelBuilding(Mid(sites[first.id]));
                    if(proposal.Length!=1||!Links(proposal[0]).manual)throw new Exception("Manual parcel preview failed.");
                    manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Wait(()=>doc.items.Count(Building)==1&&pending=="",60);
                    var hand=doc.items.Single(Building).Copy();
                    var batch=OpenParcelBuilding(new[]{first});
                    firePanel("Preview block");
                    int count=proposal.Length;
                    if(count<1||!failedParcels.Any(p=>p.id==first.id))throw new Exception("Block preview missed a fit or overwrote manual placement.");
                    batch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Wait(()=>doc.items.Count(Building)==count+1&&pending=="",90);
                    var all=doc.items.Where(Building).ToArray();
                    if(!doc.items.Single(f=>f.id==hand.id).points.SequenceEqual(hand.points))
                        throw new Exception("Manual house changed in the batch.");
                    foreach(var parcelHouse in all){
                        var meta=Links(parcelHouse);
                        var parcel=doc.items.Single(f=>f.id==meta.parcelSource);
                        var frontageRoad=doc.items.Single(f=>f.id==meta.entranceRoad);
                        var recipe=Patterns().Single(p=>p.id==meta.pattern);
                        if(!Outline(parcel,false).FillContains(Outline(parcelHouse,false))||recipe.width<6||recipe.width>8||
                           (Mid(parcelHouse)-Mid(frontageRoad)).X*Math.Cos(meta.frontageAngle)+(Mid(parcelHouse)-Mid(frontageRoad)).Y*Math.Sin(meta.frontageAngle)<=0)
                            throw new Exception("Parcel footprint or street-facing orientation failed: "+parcelHouse.id);
                    }
                    File.WriteAllText(output+".parcel-build",all.Length.ToString());
                    await Wait(()=>File.Exists(output+".parcel-cooked"),150);
                    FitCityGraph(SameParcelBlock(first));Capture(output+".parcel-build");
                    Log($"CITYGRAPH PARCEL BUILD PASS 1 manual, {count} automatic, {initialRejected.Length} initially unavailable.");
                    Application.Current.Shutdown(0);return;
                }
                var plot=doc.items.First(f=>f.layer=="Parcel");
                var edit=plot.Copy();
                for(int i=0;i<edit.Count();i++)edit.points[i*3]+=25;
                Commit(new[]{edit},action:"Move CityGraph parcel");
                await Wait(()=>pending==""&&doc.items.Single(f=>f.id==plot.id).points.SequenceEqual(edit.points),60);
                History(-1);await Wait(()=>pending==""&&doc.items.Single(f=>f.id==plot.id).points.SequenceEqual(plot.points),60);
                History(-1);await Wait(()=>pending==""&&doc.items.Length==0,60);
                History(1);await Wait(()=>pending==""&&doc.items.Length==300,60);
                FitCityGraph(doc.items);Capture(output+".citygraph");
                Log("CITYGRAPH EDIT AND HISTORY PASS");
                Application.Current.Shutdown(0);return;
            }

            // The very same Commit path used by manually finishing a road and a footprint.
            Shape Make(string layer, double size, bool closed, bool curve, params P[] vertices) {
                return new Shape { layer=layer,size=size,closed=closed,curve=curve,
                    points=vertices.SelectMany(p=>new[]{p.X,p.Y,ground.Height(p)}).ToArray() };
            }
            var road=Make("Street",800,false,true,new P(-6200,1300),new P(-2400,1700),new P(3800,1800));
            var house=Make("Housing",620,true,false,new P(-2300,3000),new P(-1200,3000),
                new P(-1200,4000),new P(-2300,4000));
            DrawLayer("Street","Curve");
            if(RoadSettingsDock.Visibility!=Visibility.Visible||board.Cursor!=System.Windows.Input.Cursors.Pen)
                throw new Exception("Street drawer and pen cursor did not activate.");

            var boulevard=Preset(0);boulevard.plantL=true;boulevard.plantR=true;boulevard.bedL="Continuous";boulevard.bedR="Tapered";
            StoreSection("Street",boulevard);
            var vertices=Enumerable.Range(0,road.Count()).Select(road.At).ToArray();
            foreach(var vertex in vertices)Press(Screen(vertex),System.Windows.Input.MouseButton.Left,false);
            Press(Screen(vertices.Last()),System.Windows.Input.MouseButton.Right,false);
            await Wait(()=>pending=="" && doc.items.Length==1,60);
            road=doc.items.Single();
            if(!road.curve||road.Count()!=3||!Links(road).section.plantL||RoadSettingsDock.Visibility!=Visibility.Visible)
                throw new Exception("Right-click did not commit the curve with planting while the dock stayed open.");
            var cross=Make("Street",800,false,false,new P(-2400,-2300),new P(-2400,1700),new P(-2400,5600));
            var main=Preset(1);main.left=2;main.right=0;main.plantL=true;main.plantR=false;
            if(Environment.GetEnvironmentVariable("GENESIS_TEST_DEVELOPMENT")=="1")
                main.curbMaterial="/Engine/EngineMaterials/DefaultMaterial.DefaultMaterial";
            StoreSection("Street",main);ApplyDraftRoad(cross);
            Commit(new[]{house,cross});
            await Wait(()=>pending=="" && doc.items.Length==3,60);

            var savedRoad=doc.items.Single(f=>f.id==road.id).Copy();
            Log("MANUAL_APPLIED drawer, pen, boulevard");
            await Wait(()=>File.Exists(output+".manual"),120);
            if(Environment.GetEnvironmentVariable("GENESIS_TEST_DEVELOPMENT")=="1"){
                var packPath=output+".patterns.json";
                File.WriteAllText(packPath,codec.Serialize(new PatternCatalog{schema=1,items=new[]{
                    new SitePattern{id="qa-house",label="QA House",kind="home",style="Yazd",
                        width=6,depth=11,storeys=2,ring=new[]{0d,0d,1d,0d,1d,1d,0d,1d}}
                }}));
                if(ReadPatternPack(packPath).Single().style!="Yazd")throw new Exception("Pattern pack validation failed.");
                var testRoads=new[]{
                    Make("Street",450,false,false,new P(0,0),new P(9000,0)),
                    Make("Street",450,false,false,new P(9000,0),new P(3800,7600)),
                    Make("Alley",450,false,true,new P(3800,7600),new P(1800,4100),new P(0,0)),
                    Make("Alley",450,false,false,new P(4000,0),new P(4000,1500))
                };
                var network=new Network(testRoads);
                if(network.blocks.Count!=1||!network.blocks.Single().Contains(new P(4100,2500))||
                    new Network(testRoads.Where((item,i)=>i!=2)).blocks.Count!=0)
                    throw new Exception("Closed curved block or open gap detection failed.");
                var block=network.blocks.Single();
                var area=new FrontageTarget{id=block.key,ring=block.corners,edges=block.sides,block=block};
                var lots=GenerateDevelopment(area,"Triangle QA","Housing","ir-row",800,826,Preset(4),null,out _,out _);
                if(lots.Count(Lot)<2||lots.Where(Lot).Any(f=>!InDevelopment(area,f))||!lots.Any(Road))
                    throw new Exception("Triangle development or internal alley failed.");
                var adjoining=new Network(new[]{Make("Street",450,true,false,new P(0,0),new P(9000,0),new P(9000,7600),new P(0,7600)),
                    Make("Alley",450,false,false,new P(4200,0),new P(4200,7600))});
                if(adjoining.blocks.Count!=2||JoinBlocks(BlockTarget(adjoining,adjoining.blocks[0]),BlockTarget(adjoining,adjoining.blocks[1]))?.block.bounds.Width!=9000)
                    throw new Exception("Adjoining block selection failed.");
                var target=Frontage(road.id,-1);
                var range=Frontage(road.id,-1,road.At(0),road.At(1));
                if(range==null||range.Key==target.Key||range.edges.Length>=target.edges.Length)
                    throw new Exception("Partial frontage selection failed.");
                var buildings=GenerateDevelopment(target,"Frontage QA","Housing","ir-row",800,826,null,null,out _,out _);
                if(buildings.Length<2||buildings.Any(f=>!InDevelopment(target,f)||Links(f).pattern!="ir-row"))
                    throw new Exception("Curved one-sided development failed.");
                OpenDevelopment(target);
                if(RoadSettingsDock.Visibility!=Visibility.Visible||!(RoadSettingsDock.Child is ContentControl))
                    throw new Exception("Fixed building dock did not open.");
                Commit(buildings.Take(4),action:"Test curved frontage");
                await Wait(()=>pending==""&&doc.items.Count(f=>Links(f).development==target.Key)>=2,60);
                File.WriteAllText(output+".development",doc.items.Count(f=>Links(f).development==target.Key).ToString());
                await Wait(()=>File.Exists(output+".development-cooked"),120);
                Commit(Array.Empty<Shape>(),doc.items.Where(f=>Links(f).development==target.Key).Select(f=>f.id).ToArray());
                await Wait(()=>pending==""&&doc.items.Length==3,60);
                Log("DEVELOPMENT PASS closed curved block, open-gap rejection and curved one-sided frontage cooked");
            }

            SetZones(new[]{NewZone("Boundary",new[]{new P(-45000,-45000),new P(45000,-45000),new P(45000,45000),new P(-45000,45000)})},false);
            El<TextBox>("CitySeed").Text="628";
            El<TextBox>("BlockSize").Text="145";
            El<TextBox>("Depth").Text="10";
            El<TextBox>("Fill").Text="20";
            El<TextBox>("Grade").Text="9";
            bool checkPatterns=Environment.GetEnvironmentVariable("GENESIS_TEST_PATTERNS")=="1";
            if(checkPatterns){
                El<CheckBox>("IranianPatterns").IsChecked=true;
                var catalog=Patterns();
                if(catalog.Length!=13||catalog.Count(p=>p.kind=="park")!=3||
                   catalog.Count(p=>p.kind=="apartment")!=3||catalog.Count(p=>p.kind=="mixed")!=3)
                    throw new Exception("Incorrect pattern catalogue.");
                var q=new[]{new P(0,0),new P(5000,0),new P(5000,6500),new P(0,6500)};
                foreach(var template in catalog){
                    if(!TryFitPattern(template,q,false,out var ring,out var guides)||ring.Length<4||
                       ring.Any(p=>p.X<0||p.X>5000||p.Y<0||p.Y>6500))
                        throw new Exception("Catalogue fit failed: "+template.id);
                    if(template.kind=="park"&&(guides==null||guides.Length==0))
                        throw new Exception("Missing park guides: "+template.id);
                }
            }
            GenerateSite();
            if(checkPatterns){
                var ids=proposal.Select(f=>Links(f).pattern).Where(id=>id!=null).GroupBy(id=>id).ToArray();
                if(ids.Length<4||!proposal.Any(f=>f.layer=="Park"&&Links(f).patternPaths?.Length>0))
                    throw new Exception("Missing catalogue variety or open-space paths.");
                Log("PATTERNS "+String.Join(", ",ids.Select(group=>group.Key+"="+group.Count())));
            }
            if(proposal.Length<10)throw new Exception("City preview failed: "+Label("Status").Text);
            Log("Proposal "+proposal.Length);
            Fire("AcceptCity");
            await Wait(()=>pending=="",90);
            await Task.Delay(350);
            if(doc.items.Length<=10)throw new Exception("City apply failed: "+Label("Status").Text);
            var preserved=doc.items.Single(f=>f.id==savedRoad.id);
            if(!preserved.points.SequenceEqual(savedRoad.points)||preserved.size!=savedRoad.size||preserved.meta!=savedRoad.meta)
                throw new Exception("Manual road changed during completion.");
            if(checkPatterns&&!doc.items.Any(f=>Links(f).pattern!=null))throw new Exception("Patterns did not survive Unreal sync.");
            Log("GENERATED_APPLIED "+doc.items.Length+" manual road exact");
            await Wait(()=>File.Exists(output+".generated"),150);
            async Task Ack(int count){
                await Wait(()=>pending=="",60);await Task.Delay(350);
                if(doc.items.Length!=count)throw new Exception("Expected "+count+" items, got "+doc.items.Length+" "+Label("Status").Text);
            }
            ResetCity(false);await Ack(0);
            for(int i=0;i<13;i++){
                double x=-18000+i*1800;
                var shape=i<10?Make("Alley",450,false,false,new P(x,-5000),new P(x,-2000)):
                               Make("Housing",620,true,false,new P(x,9000),new P(x+600,9000),
                                    new P(x+600,10200),new P(x,10200));
                if(i<10){
                    var section=Preset(3);section.right=0;section.curbR=false;section.drain="Left";
                    StoreSection("Alley",section);ApplyDraftRoad(shape);
                }
                Commit(new[]{shape});await Ack(i+1);
            }
            var completedIds=doc.items.Select(f=>f.id).OrderBy(x=>x).ToArray();
            History(-9);await Ack(4);
            if(doc.items.Any(f=>f.layer!="Alley")||zones.Length!=0)
                throw new Exception("Fourth-alley history jump mismatch.");
            History(9);await Ack(13);
            if(!doc.items.Select(f=>f.id).OrderBy(x=>x).SequenceEqual(completedIds))
                throw new Exception("Redo changed IDs.");
            ResetCity(false);await Ack(0);
            if(ground==null||zones.Length!=0)throw new Exception("Reset changed captured terrain.");
            History(-1);await Ack(13);
            if(!doc.items.Select(f=>f.id).OrderBy(x=>x).SequenceEqual(completedIds))
                throw new Exception("Reset Undo changed IDs.");
            Log("PASS 10 alleys, 3 buildings, jump to 4, redo 13, reset and undo reset.");
            Application.Current.Shutdown(0);
        } catch(Exception error) {
            Log(error + Environment.NewLine + Label("Status").Text);
            Application.Current.Shutdown(1);
        }
    }
}
