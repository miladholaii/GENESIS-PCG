using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    async Task TestRoadMove(){
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label+" | "+Label("Status").Text);
            File.AppendAllText("studio.log","PASS "+label+Environment.NewLine);
        }
        async Task Sync(){await Wait(()=>pending=="",30);}
        async Task<float[]> Recapture(){
            string previous=terrainId;
            await Task.Delay(1700);
            SelectPlan(Array.Empty<string>());await Sync();
            Send("plan.capture");
            await Wait(()=>pending==""&&terrainId!=previous,30);
            return ground.z.ToArray();
        }
        try{
            window.ShowInTaskbar=false;window.Left=-5000;
            El<CheckBox>("Watch").IsChecked=false;
            await Wait(()=>connected&&planRev!=""&&planMap.Contains("RoadMoveQA"),60);
            Fire("CityMode");
            Workspace("Roads");
            var raw=await Recapture();
            Shape RoadAt(params P[] points){
                var f=Create(points,false,false);f.layer="Street";f.size=500;ProfileRoad(f);return f;
            }
            Shape HouseAt(double x,double y){
                var f=Create(new[]{new P(x,y),new P(x+800,y),new P(x+800,y+1000),new P(x,y+1000)},true,false);
                f.layer="Housing";f.size=620;return f;
            }
            var top=RoadAt(new P(-9000,-7500),new P(6000,-7500));
            var middle=RoadAt(new P(-9000,0),new P(6000,0));
            var bottom=RoadAt(new P(-9000,7500),new P(6000,7500));
            var left=RoadAt(new P(-9000,-7500),new P(-9000,0),new P(-9000,7500));
            var right=RoadAt(new P(6000,-7500),new P(6000,0),new P(6000,7500));
            var distant=RoadAt(new P(9800,-8500),new P(9800,-1200));
            var north=HouseAt(1500,-4700);
            var south=HouseAt(1300,2500);
            var items=new[]{top,middle,bottom,left,right,distant,north,south};
            Bind(items);
            Commit(items,select:new[]{middle.id});await Sync();FitCityGraph(items);
            Shape Item(Shape f)=>doc.items.Single(x=>x.id==f.id);
            string original=planRev;
            var distantStart=codec.Serialize(Item(distant));
            var oldNorth=Item(north).points.ToArray();
            var oldSouth=Item(south).points.ToArray();
            var destination=new P(6000,1100);
            double previewStarted=0;
            void DragTo(P point){
                Mode("Select");
                var from=Screen(Item(middle).At(1));var to=Screen(point);
                Press(from,MouseButton.Left,false);
                var elapsed=new double[12];
                var drawing=new DrawingVisual();
                for(int i=0;i<elapsed.Length;i++){
                    var meter=Stopwatch.StartNew();
                    Move(from+(to-from)*(i+1)/elapsed.Length);
                    using(var dc=drawing.RenderOpen())Paint(dc);
                    elapsed[i]=meter.Elapsed.TotalMilliseconds;
                }
                Array.Sort(elapsed);
                File.AppendAllText("timing.log",$"Drag update and drawing p50 {elapsed[6]:0.00} ms; p95 {elapsed[11]:0.00} ms\n");
                previewStarted=Stopwatch.GetTimestamp();
                Release(to);
            }
            Check(MapDetail==2,"local zoom shows street detail");
            FitMap();if(ground.dx>=300000)Check(MapDetail==0,"large view shows main network and density");
            if(ground.dx>=300000){
                var bounds=new Rect(ground.x,ground.y,ground.dx,ground.dy);
                Check(MapVisible(bounds,new System.Collections.Generic.HashSet<string>()).All(f=>!Building(f)),
                      "overview aggregates building footprints");
            }
            Fire("MapPresentation");Check(presentationMap,"presentation display");
            Fire("MapDraft");FitCityGraph(items);
            Fire("ToggleModel");Check(El<Border>("ModelView").Visibility==Visibility.Collapsed,"3D preview collapses");
            Fire("ToggleModel");Check(El<Border>("ModelView").Visibility==Visibility.Visible,"3D preview reopens");
            DragTo(destination);
            await Wait(()=>stagedPlan?.roadMove==true||roadMoveConflict.HasValue,20);
            File.AppendAllText("timing.log",$"Mouse release to prepared preview {(Stopwatch.GetTimestamp()-previewStarted)*1000/Stopwatch.Frequency:0.00} ms\n");
            Check(stagedPlan?.blocks==2&&stagedPlan.items.Where(Lot).Count()==2,"preview recomputes two blocks");
            Check(stagedPlan.bed!=null&&stagedPlan.bed.z.Contains(NoWrite),"local grade preview masks unaffected samples");
            Check(planRev==original&&pending==""&&Item(middle).At(1).Y==0,"preview leaves Unreal unchanged");
            Check(stagedPlan.items.All(f=>f.id!=distant.id),"unrelated road excluded from patch");
            Check(Btn("RoadCompare").IsEnabled&&Label("RoadMoveSummary").Text.Contains("Estimated cut"),"review dock shows comparison and earthwork");
            Check(roadCutPreview!=null&&roadFillPreview!=null,"cut and fill overlays are prepared");
            Fire("RoadCompare");Check(roadBeforeView,"show before");
            Fire("RoadCompare");Check(!roadBeforeView,"show after");
            Capture("BeforeApply");
            Fire("RejectRoadMove");
            Check(stagedPlan==null&&planRev==original,"cancel drops preview");
            DragTo(new P(6000,1600));
            Fire("RejectRoadMove");await Task.Delay(300);
            Check(stagedPlan==null&&planRev==original,"superseded preview stays cancelled");
            DragTo(destination);
            await Wait(()=>stagedPlan?.roadMove==true,20);
            Fire("AcceptRoadMove");await Sync();
            Check(planRev!=original&&Item(middle).At(1)==destination,"apply moves street");
            Check(!oldNorth.SequenceEqual(Item(north).points)&&!oldSouth.SequenceEqual(Item(south).points),"both building IDs retained and footprints updated");
            var beforeRoad=codec.Deserialize<Shape>(distantStart);
            Check(!Changed(Item(distant),beforeRoad)&&Item(distant).meta==beforeRoad.meta,"unrelated road geometry and metadata retained");
            var graded=await Recapture();
            Check(!graded.SequenceEqual(raw),"Unreal Landscape height changed");
            double terrainDrift(float[] a,float[] b,Func<int,bool> include){
                return Enumerable.Range(0,a.Length).Where(include).Max(i=>Math.Abs((double)a[i]-b[i]));
            }
            double farDrift=terrainDrift(graded,raw,i=>ground.x+i%ground.w*ground.dx/(ground.w-1)>=9200);
            Check(farDrift<.05,$"distant terrain sample drift {farDrift:F5} cm");
            History(-1);await Sync();
            var undone=await Recapture();
            double undoDrift=terrainDrift(undone,raw,i=>true);
            Check(undoDrift<.05&&Item(middle).At(1).Y==0&&oldNorth.SequenceEqual(Item(north).points)
                  &&oldSouth.SequenceEqual(Item(south).points),$"one Undo restores native terrain and both buildings ({undoDrift:F5} cm sample drift)");
            History(1);await Sync();
            var redone=await Recapture();
            double redoDrift=terrainDrift(redone,graded,i=>true);
            Check(redoDrift<.05&&Item(middle).At(1)==destination,$"Redo restores terrain and street ({redoDrift:F5} cm sample drift)");
            var locked=HouseAt(4750,3000);locked.locked=true;
            Commit(new[]{locked},select:new[]{middle.id});await Sync();FitCityGraph(items.Concat(new[]{locked}).ToArray());
            var beforeConflict=planRev;
            DragTo(new P(6000,4500));
            await Wait(()=>roadMoveConflict.HasValue||stagedPlan!=null,20);
            Check(roadMoveConflict.HasValue&&Label("RoadMoveSummary").Text.Contains("Protected area")&&
                  stagedPlan==null&&planRev==beforeConflict&&Item(locked).locked,"locked footprint blocks conflicting road move");
            Fire("RejectRoadMove");
            if(ground.dx>=300000){
                var previous=doc;
                var lots=Enumerable.Range(0,10000).Select(i=>{
                    double x=-120000+i%100*2200,y=-82000+i/100*1620;
                    return HouseAt(x,y);
                }).ToArray();
                doc=new PlanDoc{items=lots.Concat(items.Where(Road)).ToArray()};
                FitMap();
                var drawing=new DrawingVisual();
                using(var dc=drawing.RenderOpen())Paint(dc);
                var frames=new double[30];
                for(int i=0;i<frames.Length;i++){
                    var watch=Stopwatch.StartNew();
                    using(var dc=drawing.RenderOpen())Paint(dc);
                    frames[i]=watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(frames);
                File.AppendAllText("timing.log",$"10,000 building overview draw p50 {frames[15]:0.00} ms; p95 {frames[28]:0.00} ms\n");
                Check(MapVisible(new Rect(ground.x,ground.y,ground.dx,ground.dy),new System.Collections.Generic.HashSet<string>()).Count()==6,
                      "10,000 buildings rendered as density rather than individual outlines");
                doc=previous;
            }
            File.WriteAllText("studio.done","PASS");
            Application.Current.Shutdown(0);
        }catch(Exception e){
            File.AppendAllText("studio.log",e+Environment.NewLine);
            Application.Current.Shutdown(1);
        }
    }
}
