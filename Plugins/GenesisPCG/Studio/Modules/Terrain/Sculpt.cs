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
    float[] original;
    Terrain active;
    Stack<float[]> strokes=new Stack<float[]>();
    P previousDab;
    string terrainWrite="";
    double BrushRadius=>double.TryParse(El<TextBox>("RadiusM").Text,out var value)&&value>0?Math.Min(500000,value*100):1500;
    void InitSculpt(){
        void Wire(string name,Action a)=>Btn(name).Click+=(s,e)=>Run(a);
        Wire("BrushOn",()=>Tool("Brush"));Wire("SculptArea",()=>Tool("Sculpt"));Wire("SampleZ",()=>Tool("PickZ"));
        Wire("SculptSection",()=>Tool("Section"));
        Wire("SculptSel",()=>{var f=Picked();if(f.Length!=1||!f[0].closed)throw new Exception("Choose one closed shape.");AreaStroke(Ring(f[0]));});
        Wire("SculptZone",()=>{int i=El<ComboBox>("ZoneList").SelectedIndex;if(i<0)throw new Exception("Choose a zone in Districts.");AreaStroke(Ring(zones[i]));});
        Wire("ResetStroke",()=>{if(original!=null&&active==ground&&ground!=null){ground.z=original.ToArray();strokes.Clear();RedrawTerrain();}});
        Wire("UndoStroke",()=>{if(strokes.Count>0&&active==ground){ground.z=strokes.Pop();RedrawTerrain();}});
        Wire("WriteGrade",ApplySculpt);
        Wire("GaeaOpen",OpenGaea);Wire("GaeaExport",PickHeightmapExport);Wire("GaeaImport",PickHeightmapImport);
        Wire("AdoptBuildable",AdoptBuildableOutline);
        InitTerrainMasks();InitDatum();
        El<CheckBox>("ProtectLowland").Checked+=(s,e)=>{if(!settingDatum)InvalidateTerrainAnalysis();};
        El<CheckBox>("ProtectLowland").Unchecked+=(s,e)=>{if(!settingDatum)InvalidateTerrainAnalysis();};
        El<TextBox>("WaterLevel").TextChanged+=(s,e)=>{if(!settingDatum)InvalidateTerrainAnalysis();};
        El<TextBox>("IsolineM").TextChanged+=(s,e)=>board.InvalidateVisual();
    }
    void CaptureBase(){
        if(profile?.sculpt==true){profile=null;El<Border>("Profile").Visibility=Visibility.Collapsed;}
        original=null;active=null;strokes.Clear();buildableContours=Array.Empty<P[]>();Label("StrokeInfo").Text="Use reference Z in metres · ramp starts at area centre";
    }
    void StartStroke(){
        if(ground==null||terrainId=="")throw new Exception("Capture terrain first.");
        if(pending!="")throw new Exception("Wait for Unreal to finish.");
        if(active!=ground){CaptureBase();active=ground;original=ground.z.ToArray();}
        if(strokes.Count>=40)throw new Exception("Apply or discard the current 40 strokes first.");
        if(site==null||site.g!=ground)Analyze();
        if(ground!=null){ClearCity();Discard();}
        strokes.Push(ground.z.ToArray());
    }
    void RedrawTerrain(){
        if(view=="Prepared"||view=="Buildability"){view="Height";UpdateMapLegend();}
        ClearContours();UpdateElevationInfo();
        var values=ground.z.Where(x=>x>-1e30).ToArray();
        ground.min=values.Min();ground.max=values.Max();RasterMap();
        Label("StrokeInfo").Text=strokes.Count+" strokes   ·   "+LocalZ(ground.min).ToString("0.#")+" – "+LocalZ(ground.max).ToString("0.#")+" m   ·   preview";
        if(original!=null&&strokes.Count>0){
            double cut=0,fill=0;
            double area=ground.dx*ground.dy/((ground.w-1)*(ground.h-1)*1e6);
            for(int i=0;i<ground.z.Length;i++){
                if(original[i]<-1e30||ground.z[i]<-1e30)continue;
                var change=ground.z[i]-original[i];
                if(change<0)cut-=change*area;else fill+=change*area;
            }
            Label("StrokeInfo").Text+=$"   ·   Estimated cut {cut:N1} m³ / fill {fill:N1} m³";
        }
        if(profile?.sculpt==true&&profile.pts.Count>1)
            CompareSculptSection(profile.pts[0].p,profile.pts.Last().p);
        board.InvalidateVisual();model?.InvalidateVisual();
    }
    void Stamp(P center,P[] ring){
        int kind=El<ComboBox>("BrushType").SelectedIndex;
        double level=zeroCm+Setting("LevelM",-100000,100000)*100,slope=Setting("SlopePct",-100,100)/100,angle=Setting("Bearing",-360,360)*Math.PI/180;
        V axis=new V(Math.Cos(angle),Math.Sin(angle));
        double strength=Setting("StrengthM",.01,25)*100;
        double radius=BrushRadius;var old=strokes.Peek();
        double feather=ring!=null?Setting("EdgeBlendM",0,250)*100:0;
        var polygonEdges=ring==null?Array.Empty<Edge>():
            Enumerable.Range(0,ring.Length).Select(i=>new Edge{a=ring[i],b=ring[(i+1)%ring.Length]}).ToArray();
        var area=new Rect(center,center);if(ring!=null)foreach(var p in ring)area.Union(p);
        foreach(int k in site.Area(area,ring==null?radius:feather)){
            if(old[k]<-1e30||site.mask[k]!=0)continue;
            P p=site.At(k);double d=(p-center).Length;
            double w;
            if(ring==null){
                if(d>radius)continue;
                w=Math.Min(1,2*(1-d/radius));
            }else if(HitTest(ring,p)){
                w=1;
            }else{
                double gap=polygonEdges.Min(e=>e.Distance(p));
                if(feather<=0||gap>=feather)continue;
                double t=1-gap/feather;
                w=t*t*(3-2*t);
            }
            double next=level;
            if(kind==1)next+=slope*((p-center)*axis);
            if(kind==2||kind==3)next=old[k]+(kind==2?strength:-strength);
            if(kind==4){
                double sum=0;int count=0,x=k%ground.w,y=k/ground.w;
                for(int j=Math.Max(0,y-1);j<=Math.Min(ground.h-1,y+1);j++)
                    for(int i=Math.Max(0,x-1);i<=Math.Min(ground.w-1,x+1);i++){
                        int t=j*ground.w+i;
                        if(old[t]>-1e30&&site.mask[t]==0){sum+=old[t];count++;}
                    }
                if(count>0)next=sum/count;
            }
            if(kind==5){double step=Setting("StepM",1,30)*100;next=level+Math.Round((old[k]-level)/step)*step;}
            double z=old[k]+(next-old[k])*w;
            if(Math.Abs(z-old[k])>=Math.Abs(ground.z[k]-old[k]))ground.z[k]=(float)z;
        }
    }
    void AreaStroke(P[] points){
        if(!Valid(NewZone("Boundary",points)))throw new Exception("Draw a simple closed area.");
        var bounds=AreaOf(points).Bounds;
        double reach=Setting("EdgeBlendM",0,250)*100+Math.Min(bounds.Width,bounds.Height)*.12;
        StartStroke();Stamp(new P(points.Average(p=>p.X),points.Average(p=>p.Y)),points);
        Tool("Select");RedrawTerrain();
        if(bounds.Width>=bounds.Height)
            CompareSculptSection(new P(Math.Max(ground.x,bounds.Left-reach),bounds.Top+bounds.Height/2),
                new P(Math.Min(ground.x+ground.dx,bounds.Right+reach),bounds.Top+bounds.Height/2));
        else CompareSculptSection(new P(bounds.Left+bounds.Width/2,Math.Max(ground.y,bounds.Top-reach)),
            new P(bounds.Left+bounds.Width/2,Math.Min(ground.y+ground.dy,bounds.Bottom+reach)));
    }

    void CompareSculptSection(P start,P end){
        if(ground==null||(end-start).Length<1)return;
        var section=new Section{sculpt=true};
        for(int i=0;i<=256;i++){
            var p=start+(end-start)*(i/256d);
            double before=ground.Height(p,active==ground&&original!=null?original:ground.baseZ),after=ground.Height(p);
            if(double.IsNaN(before)||double.IsNaN(after))continue;
            section.pts.Add(new Sample{p=p,raw=before,z=after});
        }
        if(section.pts.Count<2)return;
        profile=section;El<Border>("Profile").Visibility=Visibility.Visible;chart.InvalidateVisual();
    }
    void Dab(P p){
        int n=Math.Min(150,1+(int)((p-previousDab).Length/Math.Max(50,BrushRadius*.4)));
        for(int i=1;i<=n;i++)Stamp(previousDab+(p-previousDab)*(i/(double)n),null);
        previousDab=p;RedrawTerrain();
    }
    void ApplyLevel(){
        if(levelBusy||pending!=""){Report("Wait for Unreal to finish.");return;}
        ReadLevel();
        if(!Btn("LevelApply").IsEnabled){Report(Label("LevelSummary").Text);return;}
        SubmitTerrain(levelResult,ground.z);
        if(terrainWrite!=""){
            levelToken=terrainWrite;levelBusy=true;El<Border>("LevelPanel").IsEnabled=false;
        }
    }
    void FinishLevelWrite(string note){
        levelToken="";levelBusy=false;El<Border>("LevelPanel").IsEnabled=true;
        if(levelTerrain==ground&&ground!=null&&note.StartsWith("Grade |")&&!note.EndsWith("| 0 changed")){
            ground.z=(float[])levelResult.Clone();levelBaseline=ground.z;
            RedrawTerrain();
            if(levelOpen)PreviewLevel();
        }
        Label("LevelSummary").Text=note;Report(note);
    }
    void ApplySculpt(){
        if(levelOpen){ApplyLevel();return;}
        if(view=="Prepared"){Report("Choose Settings → Use preview before Apply.");return;}
        if(active!=ground||original==null||strokes.Count==0||pending!=""){Report("Preview a stroke before applying.");return;}
        SubmitTerrain(ground.z,original);
    }
    void SubmitTerrain(float[] heights,float[] baseline){
        var bed=Analyze();int count=0;
        for(int k=0;k<ground.z.Length;k++){
            double z=heights[k];bed.z[k]=NoWrite;
            if(z<-1e30||bed.mask[k]!=0)continue;
            if(z!=baseline[k]){
                count++;
                if(Math.Abs(z-ground.baseZ[k])>2500){Report("Apply stopped: change exceeds ±25 m. Pick Z near the area. Preview retained.");return;}
            }
            bed.z[k]=z;
        }
        if(count==0){Report("No samples changed. Try a larger area or check protected zones.");return;}
        // Preserve the untouched terrain, including any previous edit layer values.
        var dirty=new HashSet<int>();
        for(int k=0;k<ground.z.Length;k++)if(heights[k]!=baseline[k])foreach(int t in bed.Area(new Rect(bed.At(k),bed.At(k)),Math.Max(bed.sx,bed.sy)))dirty.Add(t);
        for(int k=0;k<ground.z.Length;k++)if(!dirty.Contains(k))bed.z[k]=NoWrite;
        bed.cut=bed.fill=2500;
        var payload=bed.Payload(terrainId);payload["sculpt"]=true;Send("plan.grade",payload);terrainWrite=pending;
    }
}
