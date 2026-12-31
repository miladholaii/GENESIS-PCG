using System;
using System.IO;
using P=System.Windows.Point;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class Studio {
    async Task Wait(Func<bool> ok,int seconds=15){
        var end=Now.AddSeconds(seconds);
        while(!ok()){if(Now>end)throw new Exception("Timeout: "+Label("Status").Text+" "+Label("Model").Text);await Task.Delay(150);}
    }
    void Capture(string name){
        window.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(window);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using(var f=File.Create(name+".png"))enc.Save(f);
    }

    async Task TestTerrainWork(){
        string report=Environment.GetCommandLineArgs().Last();
        void Log(string value)=>File.AppendAllText(report,value+Environment.NewLine);
        try{
            window.ShowInTaskbar=false;window.Left=-5000;
            El<CheckBox>("Watch").IsChecked=false;
            await Wait(()=>connected&&ground!=null&&planMap.Contains("TerrainWorkQA"),75);
            if(ground.dx!=300000||ground.dy!=200000||ground.w!=513||ground.h!=342)throw new Exception("Crop coordinates or resolution were changed.");
            Log("3 × 2 km captured; 513 × 342 working samples");
            RefreshBuildableArea();
            if(buildableContours.Length==0)throw new Exception("No buildable preview from the cropped terrain.");
            var file=Path.Combine(Path.GetDirectoryName(report),"gaea-roundtrip.png");
            var reference=ExportHeightmap(file);
            var initial=ground.z.ToArray();
            ImportHeightmap(file,reference);
            if(initial.Where((z,i)=>z>-1e30&&Math.Abs(z-ground.z[i])>50).Any())
                throw new Exception("The 16-bit exchange changed elevation by more than 50 cm.");
            Fire("UndoStroke");
            if(!initial.SequenceEqual(ground.z))throw new Exception("Undo failed after heightmap preview.");
            Log("Gray16 heightmap roundtrip and preview undo passed");
            var center=new Point(ground.x+ground.dx/2,ground.y+ground.dy/2);
            double z=ground.Height(center);
            if(Environment.GetEnvironmentVariable("GENESIS_TEST_SCULPT_MASKS")=="1"){
                void MakeMap(string kind,Func<double,ushort> value){
                    const int size=128;
                    var pixels=Enumerable.Range(0,size*size).Select(i=>value((i%size)/(size-1d))).ToArray();
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size,size,96,96,PixelFormats.Gray16,null,pixels,size*2)));
                    var path=Path.Combine(Path.GetDirectoryName(report),kind+".png");
                    using(var output=File.Create(path))encoder.Save(output);
                    ImportTerrainMask(kind,path,reference);
                }
                MakeMap("Flow",x=>x>.62&&x<.66?(ushort)65535:(ushort)0);
                MakeMap("Wear",x=>(ushort)(x*65535));
                MakeMap("Deposits",x=>(ushort)((1-x)*65535));
                MakeMap("Protection",x=>x>.35&&x<.40?(ushort)65535:(ushort)0);
                El<CheckBox>("ProtectFlow").IsChecked=true;
                var test=Analyze();
                int flow=test.Index(center+new Vector(42000,0)),protection=test.Index(center+new Vector(-37500,0));
                int taper=test.Index(center+new Vector(63500,0)),outside=test.Index(center+new Vector(69500,0));
                int core=test.Index(center);
                if(test.mask[flow]!=6||test.mask[protection]!=6||test.mask[core]!=0||terrainMasks.Count!=4)
                    throw new Exception("Imported masks are misplaced or not enforced.");
                Fire("CityMode");Workspace("Earthworks");
                El<TextBox>("LevelM").Text=(LocalZ(z)+1).ToString("F4");
                El<TextBox>("EdgeBlendM").Text="70";
                var ring=new[]{center+new Vector(-60000,-30000),center+new Vector(60000,-30000),
                    center+new Vector(60000,30000),center+new Vector(-60000,30000)};
                AreaStroke(ring);
                double blended=ground.z[taper]-initial[taper];
                if(Math.Abs(ground.z[core]-(z+100))>2||blended<=5||blended>=95||
                    ground.z[flow]!=initial[flow]||ground.z[protection]!=initial[protection]||ground.z[outside]!=initial[outside]||
                    profile?.sculpt!=true||!profile.pts.Any(p=>p.z-p.raw>90))
                    throw new Exception("Soft edge, protected cells or live section did not match the preview.");
                FlyToSculptTest(ring);
                El<ComboBox>("GaeaMaskKind").SelectedIndex=0;
                Capture(report+".masks");
                Fire("UndoStroke");
                if(!ground.z.SequenceEqual(initial))throw new Exception("Undo didn't restore the soft transition.");
                AreaStroke(ring);ApplySculpt();
                await Wait(()=>pending==""&&Label("StrokeInfo").Text.StartsWith("Grade |"),90);
                var previous=terrainId;
                Send("plan.capture");
                await Wait(()=>terrainId!=previous&&pending=="",60);
                if(terrainMasks.Count!=4||El<CheckBox>("ProtectFlow").IsChecked!=true||
                   Math.Abs(ground.z[flow]-initial[flow])>3||Math.Abs(ground.z[protection]-initial[protection])>3||
                   ground.z[core]-initial[core]<50)
                    throw new Exception($"Unreal mask recapture mismatch. Maps {terrainMasks.Count}, Flow lock {El<CheckBox>("ProtectFlow").IsChecked}, " +
                        $"flow delta {ground.z[flow]-initial[flow]:F2}, protection delta {ground.z[protection]-initial[protection]:F2}, core delta {ground.z[core]-initial[core]:F2} cm.");
                Log("Flow, Wear, Deposits and Protection masks retained after recapture; soft edge, profile, undo and protected Unreal samples verified.");
                terrainMasks.Clear();El<CheckBox>("ProtectFlow").IsChecked=false;MasksChanged();
                z=ground.Height(center);
                Fire("CityMode");
            }
            El<TextBox>("LevelM").Text=(LocalZ(z)+1).ToString("F4");
            AreaStroke(new[]{center+new Vector(-30000,-30000),center+new Vector(30000,-30000),
                center+new Vector(30000,30000),center+new Vector(-30000,30000)});
            ApplySculpt();
            await Wait(()=>pending==""&&Label("StrokeInfo").Text.StartsWith("Grade |"),90);
            var priorCapture=terrainId;
            Send("plan.capture");
            await Wait(()=>terrainId!=priorCapture&&pending=="",60);
            if(ground.dx!=300000||ground.dy!=200000||Math.Abs(ground.Height(center)-z)<20)
                throw new Exception("Scoped recapture lost its bounds or the applied sculpt.");
            Log("Unreal sculpt edit layer applied and recaptured within the same working bounds");
            AdoptBuildableOutline();
            if(LimitZone==null)throw new Exception("Adopting the white outline failed.");
            El<TextBox>("BlockSize").Text="145";
            El<TextBox>("Depth").Text="25";El<TextBox>("Fill").Text="25";
            El<CheckBox>("GrowthByPopulation").IsChecked=true;
            El<TextBox>("PopulationGoal").Text="2600";
            El<TextBox>("TargetDensity").Text="100";
            El<TextBox>("MainAxes").Text="3";El<TextBox>("Curvature").Text="35";
            El<CheckBox>("ShowSun").IsChecked=true;
            El<CheckBox>("ShowDensity").IsChecked=true;
            OpenCityPreview();Generate();
            if(proposalBed==null||!proposal.Any(Road)||!proposal.Any(Building)||PreviewPopulation(proposal)<=0)
                throw new Exception("City preview failed: "+Label("Status").Text);
            if(SolarShadow(35,172,12,0).Length<=.01||SolarShadow(35,172,0,0).Length!=0)
                throw new Exception("Sun position is invalid.");
            var draftRoads=proposal.Count(Road);var draftBuildings=proposal.Count(Building);
            FitCityGraph(proposal);Capture(report+".preview");
            Log($"Network preview: {draftRoads} routes, {draftBuildings} buildings, planned population {PreviewPopulation(proposal):N0}");
            AcceptNetwork();
            await Wait(()=>doc.items.Count(Road)==draftRoads&&pending=="",60);
            if(doc.items.Any(Building)||afterNetwork.Length==0)throw new Exception("Network and building stages overlap.");
            BuildAfterNetwork();
            await Wait(()=>doc.items.Any(Building)&&pending=="",90);
            Log("Separate network and building commits passed");
            Application.Current.Shutdown(0);
        }catch(Exception error){Log(error.ToString());Application.Current.Shutdown(1);}
    }

    void FlyToSculptTest(Point[] ring){
        FitCityGraph(new[]{NewZone("Boundary",ring)});
    }

 async Task TestLevelTools(){
    var report=Environment.GetCommandLineArgs().Last();
    try{
        await Wait(()=>connected&&ground!=null&&planMap.Contains("TerrainWorkQA"),60);
        var c=new Point(ground.x+ground.dx/2,ground.y+ground.dy/2);
        double initial=ground.Height(c);
        OpenLevel();
        var ring=new[]{new Vector(-40000,-40000),new Vector(40000,-40000),new Vector(40000,40000),new Vector(-40000,40000)};
        foreach(var delta in ring){cursor=c+delta;LevelPress(MouseButton.Left);}
        FinishLevelPen();Fire("LevelFull");Fire("LevelSharp");
        El<TextBox>("LevelTarget").Text=LocalZ(initial+150).ToString("F5");ReadLevel();
        int last=levelIndex;
        History(-1);History(1);
        if(levelIndex!=last||Math.Abs(ground.Height(c,levelResult)-initial-150)>1)throw new Exception("Preview mismatch.");
        ApplyLevel();await Wait(()=>pending==""&&!levelBusy,60);
        File.AppendAllText(report,Label("LevelSummary").Text+Environment.NewLine);
        if(!Label("LevelSummary").Text.StartsWith("Grade |"))throw new Exception("Level was not applied.");
        await Task.Delay(2200);
        History(-levelIndex);
        if(Math.Abs(ground.Height(c,levelResult)-initial)>1)throw new Exception("Undo after apply failed");
        ApplyLevel();await Wait(()=>pending==""&&!levelBusy,60);
        File.AppendAllText(report,"Undo + apply: "+Label("LevelSummary").Text+Environment.NewLine);
        if(!Label("LevelSummary").Text.StartsWith("Grade |"))throw new Exception("Undo write failed");
        await Task.Delay(2200);
        History(last);ApplyLevel();await Wait(()=>pending==""&&!levelBusy,60);
        File.AppendAllText(report,"Redo + apply: "+Label("LevelSummary").Text+Environment.NewLine);
        await Task.Delay(2600);
        string tid=terrainId;Send("plan.capture");await Wait(()=>pending==""&&terrainId!=tid,45);
        var change=ground.Height(c)-initial;
        if(Math.Abs(change-150)>6)throw new Exception("Actual delta "+change);
        File.AppendAllText(report,"PASS recaptured delta cm "+change);
        Application.Current.Shutdown(0);
    }catch(Exception e){File.AppendAllText(report,e.ToString());Application.Current.Shutdown(1);}
 }
 async void Verify(){
  if(Environment.GetCommandLineArgs().Contains("--level-tools")){await TestLevelTools();return;}
  if(Environment.GetCommandLineArgs().Contains("--road-move")){await TestRoadMove();return;}
  if(Environment.GetCommandLineArgs().Contains("--terrain-work")){await TestTerrainWork();return;}
  if(Environment.GetCommandLineArgs().Contains("--houdini-large")){await TestHoudiniLarge();return;}
  if(Environment.GetCommandLineArgs().Contains("--contours")){await TestContours();return;}
  if(Environment.GetCommandLineArgs().Contains("--roads")){await RoadTest();return;}
  if(Environment.GetCommandLineArgs().Contains("--integration")){await Integration();return;}
  timer.Stop();
  try {
   if(Environment.GetCommandLineArgs().Contains("--guards")){Guards081();Application.Current.Shutdown(0);return;}
   Bench081();
   doc=codec.Deserialize<PlanDoc>(File.ReadAllText("Generated06.json"));
   connected=true;pending="";planRev="fixture";
   using(var w=new BinaryWriter(File.Create("mountain.bin"))){
    w.Write(101);w.Write(101);w.Write(0d);w.Write(0d);w.Write(10000d);w.Write(10000d);
    for(int y=0;y<=100;y++)for(int x=0;x<=100;x++)w.Write((float)(Math.Max(0,Math.Min(15,x-50))*300+(x==18?700:0)));
   }
   var hill=new Site{g=new Terrain("mountain.bin")};hill.Analyze(600);
   if(hill.mask[5050+90]!=3||hill.mask[5050+50]!=3||hill.mask[5050+18]!=0||hill.mask[5050+40]!=0)throw new Exception("Mountain test");
   hill.Prepare("Automatic",.85,400);
   if(hill.z[5050+90]!=NoWrite)throw new Exception("Peak changed");
   // Legacy fixture predates sidewalks. Its edit should be rejected without mutating the plan.
   var legacy=doc.items.Where(Road).OrderBy(f=>f.At(1).X*f.At(1).X+f.At(1).Y*f.At(1).Y).First().Copy();
   Put(legacy,1,legacy.At(1)+new Vector(120,60));Reflow(new[]{legacy},preview:true);
   for(int i=0;i<100&&stagedPlan==null&&Label("RoadInfo").Text.IndexOf("clearance")<0;i++)await Task.Delay(30);
   if(stagedPlan!=null||!Label("RoadInfo").Text.Contains("clearance"))throw new Exception("Legacy clearance guard");
   Discard();
   var layout=new System.Collections.Generic.List<Shape>();
   for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++){
      double x=i*6000,y=j*6000;
      if(i<1)layout.Add(new Shape{layer="Alley",size=500,points=new[]{x,y,0,x+6000,y,0}});
      if(j<1)layout.Add(new Shape{layer="Alley",size=500,points=new[]{x,y,0,x,y+6000,0}});
      if(i<1&&j<1)for(int u=0;u<2;u++)for(int v=0;v<2;v++){
          double l=x+1000+2100*u,t=y+1000+2100*v;
          layout.Add(new Shape{layer="Housing",closed=true,points=new[]{l,t,0,l+1800,t,0,l+1800,t+1800,0,l,t+1800,0}});
      }
   }
   doc=new PlanDoc{items=layout.ToArray()};
   var original=new Network(doc.items);
   File.WriteAllText("Plan07.log","PASS legacy clearance guard, 65 degree mountain, plateau, short bump and toe. Original blocks "+original.blocks.Count+Environment.NewLine);
   var road=doc.items.Where(Road).OrderBy(f=>f.At(1).X*f.At(1).X+f.At(1).Y*f.At(1).Y).First().Copy();
   Put(road,1,road.At(1)+new Vector(120,60));
   Reflow(new[]{road},preview:true);
   for(int i=0;i<100&&stagedPlan==null;i++)await Task.Delay(30);
   if(stagedPlan==null)throw new Exception(Label("RoadInfo").Text);
   var edits=stagedPlan.items;
   int moved=edits.Count(t=>Lot(t)&&doc.items.Any(s=>s.id==t.id&&Changed(s,t)));
   File.AppendAllText("Plan07.log","Affected blocks "+stagedPlan.blocks+" roads "+edits.Count(Road)+" reshaped lots with original IDs "+moved+" removed "+stagedPlan.remove.Length+Environment.NewLine);
   if(stagedPlan.remove.Length>0||moved<2||edits.Count(Road)<2||edits.Any(f=>!Valid(f)))throw new Exception("Junction rebuild");
   File.AppendAllText("Plan07.log","PASS Studio preview\n");
   void Assert(bool test,string name){if(!test)throw new Exception(name);File.AppendAllText("Plan07.log","PASS "+name+"\n");}
   bool Bad(PlanDoc d){try{ValidateDocument(d);return false;}catch{return true;}}
   Assert(Bad(new PlanDoc{schema=8}),"future schema");
   Assert(Bad(new PlanDoc{items=new[]{road,road.Copy()}}),"duplicate id");
   var invalid=road.Copy();invalid.points[0]=double.NaN;
   Assert(!Valid(invalid),"nan");
   Assert(!Valid(new Shape{closed=true,layer="Housing",points=new double[]{0,0,0,400,400,0,400,0,0,0,400,0}}),"crossing");
   var manual=edits.First(Lot).Copy();MarkManual(manual);
   Assert(Links(manual).manual&&Links(manual).building==manual.id,"manual marker");
   var roads=new[]{new Shape{layer="Alley",points=new double[]{0,5000,0,10000,5000,0}},new Shape{layer="Street",points=new double[]{5000,0,0,5000,10000,0}}};
   for(int t=0;t<4;t++){
    using(var w=new BinaryWriter(File.Create("scenario.bin"))){
     w.Write(101);w.Write(101);w.Write(0d);w.Write(0d);w.Write(10000d);w.Write(10000d);
     for(int y=0;y<=100;y++)for(int x=0;x<=100;x++)w.Write((float)(t==0?0:t==3?12*x:(t==1?1:-1)*250*Math.Exp(-Math.Pow((x-50)/6d,2))));
    }
    var g=new Terrain("scenario.bin");var pins0=new System.Collections.Generic.Dictionary<P,double>();
    var solve=Solve(roads,g,pins0,.09,500,500,"Hybrid");var line=solve.roads[0].pts;
    Assert(line.First().raw==line.First().z&&line.Last().raw==line.Last().z&&line.Intersect(solve.roads[1].pts).Count()==1,"junction endpoints "+t);
    Assert(t==0?line.All(a=>a.z==0):t==3?solve.failures>0:line.Any(a=>Math.Abs(a.z-a.raw)>5),"profile "+t);
    pins0[new P(5000,5000)]=50;var pinned=Solve(roads,g,pins0,.09,1000,1000,"Hybrid");
    Assert(pinned.roads.All(a=>a.pts.Any(b=>b.p==new P(5000,5000)&&b.z==50)),"manual elevation "+t);
   }
   Discard();
   var source=doc.items;
   int copies=(999+source.Length)/source.Length;
   doc=new PlanDoc{items=Enumerable.Range(0,copies).SelectMany(j=>source.Select(x=>{
      var f=x.Copy();if(j>0){f.id=Identity();for(int k=0;k<f.Count();k++)f.points[k*3]+=j*30000;}return f;
   })).ToArray()};
   foreach(bool full in new[]{false,true}){
    for(int j=0;j<(full?10:100);j++){
     Discard();var sw=System.Diagnostics.Stopwatch.StartNew();
     var variant=road.Copy();Put(variant,1,variant.At(1)+new Vector(j%10,j/10));Reflow(new[]{variant},full,full,true);
     for(int i=0;i<2000&&stagedPlan==null;i++)await Task.Delay(1);
     if(stagedPlan==null)throw new Exception(Label("RoadInfo").Text);
     File.AppendAllText("Plan07.log",string.Format("features {0} full {1} items {2} ms {3}\n",doc.items.Length,full,stagedPlan.items.Length,sw.ElapsedMilliseconds));
    }
   }
   File.AppendAllText("Plan07.log","PASS repeated previews\n");Application.Current.Shutdown(0);
  }catch(Exception e){File.AppendAllText("Plan07.log",e.ToString());Application.Current.Shutdown(1);}
 }

 async Task Bench(string id,int k){
   var original=doc.items;
   foreach(bool large in new[]{false,true}){
    if(large){
     ground=null;
     var more=new System.Collections.Generic.List<Shape>();
     for(int c=1;more.Count<1000-original.Length;c++){
      var batch=original.Select(o=>{var f=o.Copy();f.locked=false;f.id=Identity();f.meta="";for(int j=0;j<f.Count();j++)f.points[j*3]+=c*30000;return f;}).ToArray();
      var room=1000-original.Length-more.Count;
      if(room<batch.Length)batch=batch.Where(Lot).Take(room).ToArray();
      else Bind(batch);
      more.AddRange(batch);
     }
     Commit(more,null,new[]{id});await Wait(()=>pending=="",60);
     if(doc.items.Length!=1000)throw new Exception("Scale "+Label("Status").Text);
    }
    El<CheckBox>("ReviewRoadMoves").IsChecked=false;
    SelectPlan(new[]{id});await Wait(()=>pending=="");
    var saved=ground;ground=null;zoom=.04;
    foreach(bool full in new[]{false,true}){
     for(int i=0;i<10;i++){
      var road=doc.items.First(f=>f.id==id).Copy();
      var old=planRev;
      var start=Screen(road.At(k));var end=Screen(road.At(k)+new Vector(i%2==0?105:-105,0));
      if(!full){Press(start,MouseButton.Left,false);Move(end);}
      var sw=System.Diagnostics.Stopwatch.StartNew();
      if(full){Put(road,k,World(end));Reflow(new[]{road},true,true);}
      else Release(end);
      for(int n=0;n<1500&&planRev==old;n++)await Task.Delay(5);
      if(planRev==old)throw new Exception("Bench "+Label("RoadInfo").Text+" "+Label("Status").Text);
      File.AppendAllText("Timing.log",string.Format("{0} {1} {2} {3}\n",doc.items.Length,full,sw.ElapsedMilliseconds,Label("RoadInfo").Text));
     }
    }
    ground=saved;
   }
 }
 async Task Integration(){
  void Log(string msg)=>File.AppendAllText("Integration.log",msg+Environment.NewLine);
  try{
   El<CheckBox>("Watch").IsChecked=false;window.ShowInTaskbar=false;window.Left=-5000;window.Top=0;
   await Wait(()=>connected&&planRev!=""&&File.Exists("Ready.flag"),90);
   void Click(string n)=>Btn(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   async Task Sync(){await Wait(()=>pending=="",40);Log(Label("Status").Text);await Task.Delay(320);}
   Click("CityMode");await Task.Delay(450);
   Log("Connected "+planMap);
   Send("plan.capture");await Sync();
   if(ground==null)throw new Exception("Capture");
   Click("PreviewCity");await Task.Delay(350);
   Log("preview "+proposal.Length+" "+Label("Status").Text);Capture("City08");if(proposal.Length==0)throw new Exception("City preview");
   Log("Triangle count "+proposal.Count(x=>x.closed&&x.Count()==3));
   FloatDock("InsDock","Details");FloatDock("InsDock","Details");FloatDock("OutDock","Outliner");FloatDock("OutDock","Outliner");
   Click("CancelCity");SetZones(new Shape[0]);
   async Task Box(double x){
      DrawLayer("Housing","Line");
      foreach(var p in new[]{new P(x,-6000),new P(x+1600,-6000),new P(x+1600,-4200),new P(x,-4200)})Press(Screen(p),MouseButton.Left,false);
      Bar();Move(Screen(draft[0]));Capture("Close08");
      Press(Screen(draft[0]),MouseButton.Left,false);await Sync();
   }
   await Box(-4800);await Box(-3200);
   if(doc.items.Length!=2||doc.items.Any(f=>!Building(f)))throw new Exception("Two footprints");
   File.WriteAllText("touch","");await Wait(()=>File.Exists("touch.ok"));
   var second=doc.items.OrderBy(f=>Mid(f).X).Last();
   var shifted=second.Copy();for(int i=0;i<shifted.Count();i++)Put(shifted,i,shifted.At(i)-new Vector(600,0));
   Place(shifted);await Sync();if(doc.items.Length!=1)throw new Exception("Union");
   Log("PASS join "+Outline(doc.items[0],false).GetArea());
   History(-1);await Sync();if(doc.items.Length!=2)throw new Exception("Undo merge");
   History(1);await Sync();if(doc.items.Length!=1)throw new Exception("Redo merge");
   History(-1);await Sync();if(doc.items.Length!=2)throw new Exception("Undo redo");Log("PASS redo");
   SelectPlan(new[]{second.id});await Sync();ToggleCurve();await Sync();
   if(!Picked().Single().curve)throw new Exception("Curve");
   var cf=Picked().Single();var hh=Screen(cf.At(0)+Tangent(cf,0,null)/3);
   Press(hh,MouseButton.Left,false);Move(hh+new Vector(8,4));Release(hh+new Vector(8,4));await Sync();
   if(HandleData(Picked().Single())==null)throw new Exception("Handle");
   Log("PASS tangent edit");ToggleCurve();await Sync();
   Log("PASS undo + curve");
   ExpandPreview();await Task.Delay(200);ExpandPreview();
   Workspace("Earthworks");El<TextBox>("LevelM").Text=LocalZ(700).ToString("F6");
   var polygon=new[]{new P(-4000,-1000),new P(4000,-1000),new P(4000,3000),new P(-4000,3000)};
   AreaStroke(polygon);Click("UndoStroke");
   if(!ground.z.SequenceEqual(original))throw new Exception("Undo stroke");
   El<ComboBox>("BrushType").SelectedIndex=1;AreaStroke(polygon);
   if(Math.Abs(ground.Height(new P(0,1000))-700)>2||Math.Abs(ground.Height(new P(2000,1000))-800)>3)throw new Exception("Ramp");
   Capture("Sculpt08");ApplySculpt();await Sync();
   Log("Sculpt "+Label("StrokeInfo").Text);await Task.Delay(2800);
   SelectPlan(new string[0]);await Sync();Send("plan.capture");await Sync();
   Log("Centre Z "+ground.Height(new P(0,1000)));
   if(ground==null||ground.dx<24000||double.IsNaN(ground.Height(new P(0,1000)))||Math.Abs(ground.Height(new P(0,1000))-700)>10)throw new Exception("UE height");
   if(Math.Abs(ground.Height(new P(0,1000),true)-700)>10)throw new Exception("Sculpt not preserved in grade baseline");
   Log("PASS terrain write and capture + sculpt baseline");
   El<ComboBox>("BrushType").SelectedIndex=2;Tool("Brush");
   var beforeBrush=ground.Height(new P(2000,1000));var qp=Screen(new P(2000,1000));Press(qp,MouseButton.Left,false);Release(qp);
   if(ground.Height(new P(2000,1000))<beforeBrush+95)throw new Exception("Brush");
   Click("ResetStroke");Log("PASS brush");
   if(File.Exists("cityReady"))File.Delete("cityReady");
   SelectPlan(new string[0]);await Sync();
   File.WriteAllText("openCity","");
   await Wait(()=>planMap.Contains("ZonedCity")&&doc.items.Length==468,60);
   Send("plan.capture");await Sync();Fire("CityMode");await Task.Delay(700);Capture("Final08");
   if(ground.w!=513)throw new Exception("Adaptive samples "+ground.w);
   InspectPlan();Log("PASS checks "+findings.Count);Capture("Audit081");ClearChecks();
   Log("PASS saved city "+doc.items.Length+" zones "+zones.Length);
   File.WriteAllText("hills","");
   await Wait(()=>planMap.Contains("StudioHillsQA")&&pending=="",60);Send("plan.capture");await Sync();
   if(ground.dx<24000||ground.dx>25000)throw new Exception("Hills");
   Click("PreviewCity");var proposed=proposal.Length;
   if(proposed<10)throw new Exception(Label("Status").Text);
   Click("AcceptCity");await Sync();
   if(doc.items.Length!=proposed)throw new Exception("Not generated");
   await Task.Delay(1500);FitMap();Capture("Studio08");
   Log("PASS live hills "+proposed);File.WriteAllText("saveHills","");
   await Wait(()=>File.Exists("hillsSaved")&&File.Exists("shotOK"),80);Log("PASS saved + reopened");
   File.WriteAllText("mass","");
   await Wait(()=>planMap.Contains("Mass081")&&pending==""&&doc.items.Length==0,60);
   var sample=Enumerable.Range(0,1000).Select(i=>{
       double x=(i%40-20)*1400,y=(i/40-12)*2000;
       return new Shape{id=StableId("mass"+i),layer="Housing",size=600,closed=true,points=new[]{x,y,0,x+900,y,0,x+900,y+1500,0,x,y+1500,0}};
   }).ToArray();
   var clock=System.Diagnostics.Stopwatch.StartNew();
   Commit(sample,null,new string[0]);await Sync();
   if(doc.items.Length!=1000)throw new Exception("Mass "+Label("Status").Text);
   Log("PASS 1000 UE houses including sync delay ms "+clock.ElapsedMilliseconds);
   var one=doc.items.First().Copy();one.size=750;
   clock.Restart();Commit(new[]{one});await Sync();
   if(doc.items.Single(f=>f.id==one.id).size!=750)throw new Exception("Edit");
   Log("PASS single edit ms "+clock.ElapsedMilliseconds);
   File.WriteAllText("countMass","");await Wait(()=>File.Exists("massOK"),60);
   File.WriteAllText("done","");Application.Current.Shutdown();return;}catch(Exception e){Log(e.ToString());}Application.Current.Shutdown();}}
