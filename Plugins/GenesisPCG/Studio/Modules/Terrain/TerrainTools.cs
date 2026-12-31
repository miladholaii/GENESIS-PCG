using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    void InitTerrainTools(){
        var tools=El<StackPanel>("TerrainTools");
        void Add(string name,string path){
            var b=new Button{Style=(Style)window.FindResource("Quick"),ToolTip=name,Tag=name,Width=27,Height=27,
                Content=new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Hue("#DEEBE7"),StrokeThickness=1.4,
                    Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round,Width=16,Height=16}};
            System.Windows.Automation.AutomationProperties.SetName(b,name);
            b.Click+=(sender,e)=>Run(()=>{
                if(name=="Section"){Tool(mode=="Section"?"Select":"Section");return;}
                if(mode=="Section")Tool("Select");
                ViewAs(name=="Suitability"?"Buildability":name);
            });
            tools.Children.Add(b);
        }
        Add("Contours","M1 5Q8 0 14 4T24 3 M1 12Q8 7 14 11T24 10 M1 19Q8 14 14 18T24 17");
        Add("Slope","M1 19L23 3V19Z M5 16L10 19");
        Add("Section","M1 17L8 4 14 12 18 7 24 17Z M1 21H24");
        Add("Suitability","M12 2 A10 10 0 1 0 12.01 2Z M12 7 A5 5 0 1 0 12.01 7Z");
        InitEarthPreview();
        SettingsPopup.Child.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Escape){HidePanel();e.Handled=true;}
        };
        window.Deactivated+=(s,e)=>HidePanel();
        foreach(var name in new[]{"PreviewCity","RandomCity","AnalyzeSite","GradeNow","AcceptCity","AdoptBuildable","ProfileBtn"})
            Btn(name).Click+=(s,e)=>HidePanel();
    }
    void InitEarthPreview(){
        var delay=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(320)};
        void Preview(){
            delay.Stop();
            try{ViewAs("Prepared");}
            catch(Exception ex){Label("EarthEstimate").Text=ex.Message;Report(ex.Message);}
        }
        void SchedulePreview(){
            if(!SettingsPopup.IsOpen||!El<StackPanel>("TerrainAnchor").IsVisible)return;
            delay.Stop();delay.Start();
        }
        delay.Tick+=(s,e)=>Preview();
        SettingsPopup.Closed+=(s,e)=>delay.Stop();
        window.Closed+=(s,e)=>delay.Stop();
        foreach(var n in new[]{"SmoothPct","StepM","MinRun","WaterLevel"})
            El<TextBox>(n).TextChanged+=(s,e)=>SchedulePreview();
        El<ComboBox>("TerrainMode").SelectionChanged+=(s,e)=>SchedulePreview();
        El<CheckBox>("ProtectLowland").Click+=(s,e)=>SchedulePreview();
        Btn("PreparedView").Click+=(s,e)=>Preview();
        Btn("CancelEarth").Click+=(s,e)=>{delay.Stop();ViewAs("Height");HidePanel();Status("Preview closed. Terrain edits retained.");};
        Btn("StageEarth").Click+=(s,e)=>Run(()=>{
            delay.Stop();
            if(proposal.Length!=0||stagedPlan!=null)throw new Exception("Finish the current plan preview first.");
            var prepared=PreparePreview();
            var next=(float[])ground.z.Clone();
            int changed=0;
            for(int i=0;i<next.Length;i++){
                if(prepared.mask[i]!=0||next[i]<-1e30)continue;
                if((float)prepared.z[i]!=next[i]){next[i]=(float)prepared.z[i];changed++;}
            }
            if(changed==0){Report("No elevation change. Check strength, limits and protected areas.");return;}
            StartStroke();ground.z=next;HidePanel();Tool("Select");RedrawTerrain();
            Report("Terrain preview ready. Apply sends it to Unreal. Undo stroke reverts it.");
        });
    }
    Site PreparePreview(){
        var bed=Analyze(true);
        double cut=0,fill=0;
        for(int i=0;i<bed.z.Length;i++){
            if(bed.mask[i]!=0||ground.z[i]<-1e30)continue;
            double delta=bed.z[i]-ground.z[i];
            if(delta<0)cut-=delta;else fill+=delta;
        }
        double unit=bed.sx*bed.sy/1e6;
        Label("EarthEstimate").Text=$"Red · cut {cut*unit:N1} m³\nBlue · fill {fill*unit:N1} m³";
        Status("Preview only   ·   "+Label("EarthEstimate").Text.Replace("\n","   ·   ")+"   ·   Settings → Use preview");
        return bed;
    }
    readonly Brush activeTerrain=Hue("#276553");
    void UpdateTerrainIcons(){
        foreach(Button b in El<StackPanel>("TerrainTools").Children){
            string active=mode=="Section"?"Section":view=="Buildability"?"Suitability":view;
            b.Background=(string)b.Tag==active?activeTerrain:Brushes.Transparent;
        }
    }
    void RefreshAnalysisView(){
        if(ground!=null&&(view=="Buildability"||view=="Prepared"))Run(()=>ViewAs(view));
    }
    void ViewAs(string name){
        if(name=="Prepared")PreparePreview();
        else if(ground!=null&&name=="Buildability")Analyze();
        view=name;
        if(view!="Contours")CancelContours();
        if(ground!=null)RasterMap();
        UpdateMapLegend();board.InvalidateVisual();
    }
    static readonly string[] suitabilityNames={"Low slope <5°","Moderate 5–15°","Steep ≥15°","Mountain","Lowland","Protected"};
    void PaintSuitabilityKey(DrawingContext dc,double left,double width,double height){
        double available=width-left-10;
        if(available<115)return;
        int cols=Math.Min(6,Math.Max(1,(int)(available/116))),rows=(5+cols)/cols;
        double top=height-10-rows*21;
        if(draft.Count>0)top-=60;
        dc.DrawRoundedRectangle(Hue("#EF151D1D"),null,new Rect(left,top-4,cols*116,rows*21+6),4,4);
        for(int i=0;i<6;i++){
            int c=suitabilityColors[i];
            double x=left+7+i%cols*116,y=top+i/cols*21;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c)),null,new Rect(x,y+5,9,9),2,2);
            TextAt(dc,suitabilityNames[i],new P(x+14,y+1),Brushes.White,11);
        }
    }
}
