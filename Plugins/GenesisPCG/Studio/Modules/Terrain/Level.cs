using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using P=System.Windows.Point;

partial class Studio {
    // Each selection stores signed distances in cm. Parameter history shares
    // immutable fields, so slider changes never compound elevation changes.
    sealed class LevelEdit {
        public string title="Start Level";
        public float[] field;
        public P[] corners=Array.Empty<P>();
        public double target,power=75,hard=55,radius=35,feather=12,offset;
        public bool smooth,yellow,orange;
        public bool[] painted;
        public LevelEdit Copy()=>(LevelEdit)MemberwiseClone();
    }
    readonly List<LevelEdit> levels=new List<LevelEdit>();
    int levelIndex;
    bool levelOpen,levelSync,levelBusy;
    LevelEdit LevelState=>levels[levelIndex];
    Terrain levelTerrain;
    Site levelSite;
    float[] levelSource,levelResult,levelPaint;
    string levelToken="";
    P lastPaint;
    bool[] brushCells;
    readonly List<P> brushTrail=new List<P>();
    StreamGeometry levelOutline;
    BitmapSource levelTint;
    readonly DispatcherTimer levelTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};
    void InitLevel(){
        foreach(string name in new[]{"LevelPen","LevelBrush","LevelErase"})
            Btn(name).Click+=(s,e)=>Run(()=>LevelMode(name));
        void Wire(string n,Action a)=>Btn(n).Click+=(s,e)=>Run(a);
        Wire("LevelBack",()=>LevelHistory(-1));Wire("LevelForward",()=>LevelHistory(1));
        Wire("LevelApply",ApplyLevel);
        Wire("LevelZero",()=>SetTarget(0));Wire("LevelMinus",()=>SetTarget(Setting("LevelTarget",-100000,100000)-1));
        Wire("LevelPlus",()=>SetTarget(Setting("LevelTarget",-100000,100000)+1));
        Wire("LevelFull",()=>{El<CheckBox>("LevelSmooth").IsChecked=false;El<Slider>("LevelPower").Value=100;ReadLevel();});
        Wire("LevelGentle",()=>{El<CheckBox>("LevelSmooth").IsChecked=false;El<Slider>("LevelPower").Value=55;ReadLevel();});
        Wire("LevelSharp",()=>{El<TextBox>("LevelFeather").Text="0";El<Slider>("LevelHard").Value=100;ReadLevel();});
        Wire("LevelSoft",()=>{El<TextBox>("LevelFeather").Text="15";El<Slider>("LevelHard").Value=55;ReadLevel();});
        Wire("LevelExpand",()=>GrowLevel(1));Wire("LevelShrink",()=>GrowLevel(-1));
        Wire("LevelClear",()=>{var next=LevelState.Copy();next.field=null;next.offset=0;next.corners=Array.Empty<P>();SaveLevel(next,"Clear selection");});
        void SetTarget(double value){El<TextBox>("LevelTarget").Text=value.ToString("0.###");ReadLevel();}
        void Changed(){if(levelSync||!levelOpen)return;levelTimer.Stop();levelTimer.Start();}
        foreach(var n in new[]{"LevelTarget","LevelRadius","LevelFeather"})El<TextBox>(n).TextChanged+=(s,e)=>Changed();
        foreach(var n in new[]{"LevelHard","LevelPower"})El<Slider>(n).ValueChanged+=(s,e)=>{
            Label(n+"Text").Text=((Slider)s).Value.ToString("0")+"%";Changed();
        };
        foreach(var n in new[]{"LevelYellow","LevelOrange","LevelSmooth"})El<CheckBox>(n).Click+=(s,e)=>Run(ReadLevel);
        levelTimer.Tick+=(s,e)=>{levelTimer.Stop();if(levelOpen)Run(ReadLevel);};
        window.Closed+=(s,e)=>levelTimer.Stop();
        window.PreviewKeyDown+=(s,e)=>{
            if(!levelOpen||Keyboard.FocusedElement is TextBox)return;
            if(Keyboard.Modifiers==ModifierKeys.Control&&(e.Key==Key.Z||e.Key==Key.Y)){
                LevelHistory(e.Key==Key.Z?-1:1);e.Handled=true;
            }else if(e.Key==Key.Back){LevelHistory(-1);e.Handled=true;}
            else if(e.Key==Key.Escape){Tool("Select");e.Handled=true;}
        };
    }
    void ResetLevel(){
        if(levelOpen)Tool("Select");
        levelBusy=false;levelBaseline=null;El<Border>("LevelPanel").IsEnabled=true;levels.Clear();levelIndex=0;levelTerrain=null;levelSource=levelResult=levelPaint=null;
        levelToken="";levelSite=null;levelTint=null;levelOutline=null;
    }
    void LevelRail(bool show){
        El<Border>("LevelPanel").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        foreach(var p in rail)p.Value.Visibility=(p.Key=="Pan"||p.Key=="Select"||p.Key.StartsWith("Level")==show)?Visibility.Visible:Visibility.Collapsed;
    }
    void OpenLevel(){
        if(ground==null){Report("Capture terrain first.");return;}
        if(pending!=""||stagedPlan!=null||proposal.Length>0){Report("Finish the current edit first.");return;}
        if(strokes.Count>0){Report("Apply or discard earlier terrain strokes before Level.");return;}
        if(levelOpen){LevelMode("LevelPen");return;}
        if(levelTerrain!=ground||levelSource==null||!ReferenceEquals(ground.z,levelBaseline)||levels.Count==0){
            double target=zeroCm+Setting("LevelM",-100000,100000)*100;
            ResetLevel();levelTerrain=ground;levelBaseline=ground.z;
            levelSource=(float[])ground.z.Clone();
            levels.Add(new LevelEdit{target=target});
        }
        levelSite=Analyze(false,true);
        if(view=="Prepared")ViewAs("Height");
        levelOpen=true;LevelRail(true);SyncLevel();LevelMode("LevelPen");PreviewLevel();
    }
    float[] levelBaseline;
    void LeaveLevel(){
        levelTimer.Stop();levelOpen=false;levelPaint=null;brushCells=null;brushTrail.Clear();LevelRail(false);
        if(profile?.sculpt==true){profile=null;El<Border>("Profile").Visibility=Visibility.Collapsed;}
    }
    void LevelMode(string tool){
        if(!levelOpen||levelBusy)return;
        if(levelTimer.IsEnabled)ReadLevel();
        if(LevelState.corners.Length>0&&tool!="LevelPen"){Report("Close the pen outline or undo its points first.");return;}
        Tool(tool);draft.AddRange(LevelState.corners);Bar();
        Label("LevelTool").Text=tool.Substring(5);
        foreach(var name in new[]{"LevelPen","LevelBrush","LevelErase"})
            Btn(name).Background=Hue(name==tool?"#276553":"#303A3A");
        Label("Hint").Text=Label("LevelHelp").Text=tool=="LevelPen"?"Click corners. Right-click or click the first point to close. Select exits Level.":
            tool=="LevelBrush"?"Paint green terrain. Enable yellow or orange to include more slopes.":"Paint to remove part of the selection.";
        board.Cursor=tool=="LevelPen"?Cursors.Pen:Cursors.Cross;
    }
    void SyncLevel(){
        var v=LevelState;levelSync=true;
        try{
            El<TextBox>("LevelTarget").Text=LocalZ(v.target).ToString("0.####");
            El<TextBox>("LevelRadius").Text=v.radius.ToString("0.###");
            El<TextBox>("LevelFeather").Text=v.feather.ToString("0.###");
            El<Slider>("LevelPower").Value=v.power;El<Slider>("LevelHard").Value=v.hard;
            Label("LevelPowerText").Text=v.power.ToString("0")+"%";Label("LevelHardText").Text=v.hard.ToString("0")+"%";
            El<CheckBox>("LevelSmooth").IsChecked=v.smooth;El<CheckBox>("LevelYellow").IsChecked=v.yellow;El<CheckBox>("LevelOrange").IsChecked=v.orange;
        }finally{levelSync=false;}
    }
    void ReadLevel(){
        levelTimer.Stop();if(!levelOpen||levelSync||levelBusy)return;
        var a=LevelState;var v=a.Copy();
        v.target=zeroCm+Setting("LevelTarget",-100000,100000)*100;
        v.radius=Setting("LevelRadius",.1,5000);v.feather=Setting("LevelFeather",0,500);
        v.power=El<Slider>("LevelPower").Value;v.hard=El<Slider>("LevelHard").Value;
        v.smooth=El<CheckBox>("LevelSmooth").IsChecked==true;
        v.yellow=El<CheckBox>("LevelYellow").IsChecked==true;v.orange=El<CheckBox>("LevelOrange").IsChecked==true;
        if(Math.Abs(a.target-v.target)<.006&&a.radius==v.radius&&a.feather==v.feather&&a.power==v.power&&a.hard==v.hard&&a.smooth==v.smooth&&a.yellow==v.yellow&&a.orange==v.orange)return;
        SaveLevel(v,v.smooth?"Smooth terrain":$"Level {LocalZ(v.target):0.##} m · {v.power:0}%");
    }
    void SaveLevel(LevelEdit v,string title){
        if(levelBusy)return;
        levels.RemoveRange(levelIndex+1,levels.Count-levelIndex-1);
        v.title=title;levels.Add(v);
        if(levels.Count>60)levels.RemoveAt(0);
        levelIndex=levels.Count-1;
        draft.Clear();draft.AddRange(v.corners);Bar();
        PreviewLevel();
    }
    void LevelHistory(int d){
        if(levelBusy||!levelOpen||drag=="level")return;
        if(levelTimer.IsEnabled)Run(ReadLevel);
        int target=levelIndex+d;
        if(target<0||target>=levels.Count)return;
        levelIndex=target;SyncLevel();
        if(LevelState.corners.Length>0&&mode!="LevelPen")LevelMode("LevelPen");
        draft.Clear();draft.AddRange(LevelState.corners);Bar();PreviewLevel();
        Report("Level history · "+LevelState.title+" · preview only");
    }
    void GrowLevel(int sign){
        ReadLevel();var v=LevelState.Copy();
        if(v.field==null){Report("Select an area first.");return;}
        v.offset+=sign*Setting("LevelDistance",.01,500)*100;
        SaveLevel(v,(sign>0?"Expand":"Contract")+" · "+(v.offset/100).ToString("+0.##;-0.##;0")+" m");
    }
    void LevelPress(MouseButton button){
        if(levelBusy)return;
        ReadLevel();
        if(button==MouseButton.Right){if(mode=="LevelPen")FinishLevelPen();return;}
        if(mode=="LevelPen"){
            if(AtStart(Screen(cursor))){FinishLevelPen();return;}
            if(draft.Count>0&&(draft.Last()-cursor).Length<1)return;
            var v=LevelState.Copy();v.corners=draft.Concat(new[]{cursor}).ToArray();
            SaveLevel(v,"Pen point "+v.corners.Length);return;
        }
        if(mode!="LevelBrush"&&mode!="LevelErase")return;
        drag="level";lastPaint=cursor;brushTrail.Clear();
        brushCells=LevelState.painted==null?new bool[ground.z.Length]:(bool[])LevelState.painted.Clone();
        levelPaint=LevelState.field==null?Enumerable.Repeat(float.NegativeInfinity,ground.z.Length).ToArray():(float[])LevelState.field.Clone();
        LevelDab(cursor);if(Mouse.LeftButton==MouseButtonState.Pressed)board.CaptureMouse();
    }
    void FinishLevelPen(){
        if(!levelOpen||levelBusy)return;
        var ring=draft.ToArray();
        if(!Valid(NewZone("Boundary",ring))){Report("Choose at least three corners without crossings.");return;}
        var v=LevelState.Copy();v.corners=Array.Empty<P>();v.field=new float[ground.z.Length];
        var edges=ring.Select((p,i)=>new Edge{a=p,b=ring[(i+1)%ring.Length]}).ToArray();
        for(int i=0;i<v.field.Length;i++){
            P p=levelSite.At(i);double gap=double.PositiveInfinity;
            foreach(var edge in edges)gap=Math.Min(gap,edge.Distance(p));
            v.field[i]=(float)(HitTest(ring,p)?gap:-gap);
        }
        v.offset=0;v.painted=null;SaveLevel(v,"Pen selection");
    }
    void LevelDab(P p){
        if(levelPaint==null)return;
        var v=LevelState;double radius=v.radius*100;
        var segment=new Edge{a=lastPaint,b=p};
        foreach(int k in levelSite.Area(new Rect(lastPaint,p),radius+Math.Max(levelSite.sx,levelSite.sy))){
            if(levelSite.mask[k]!=0)continue;
            int type=SuitabilityClass(levelSite,k);
            if(mode!="LevelErase"&&((type==1&&!v.yellow)||(type==2&&!v.orange)))continue;
            P sample=levelSite.At(k);
            double distance=lastPaint==p?(sample-p).Length:segment.Distance(sample);
            float signed=(float)(radius-distance);
            float candidate=(mode=="LevelErase"?-signed:signed)-(float)v.offset;
            if(mode=="LevelErase"?candidate<levelPaint[k]:candidate>levelPaint[k]){
                levelPaint[k]=candidate;brushCells[k]=true;
            }
        }
        if(brushTrail.Count==0||(brushTrail.Last()-p).Length*zoom>=1)brushTrail.Add(p);
        lastPaint=p;board.InvalidateVisual();
    }
    void EndLevelBrush(){
        drag="";board.ReleaseMouseCapture();
        if(levelPaint==null)return;
        var v=LevelState.Copy();
        // Continue the distance field away from the stroke for metric expansion.
        int w=ground.w;
        for(int pass=0;pass<2;pass++){
            int step=pass==0?1:-1;
            for(int i=pass==0?0:levelPaint.Length-1;i>=0&&i<levelPaint.Length;i+=step){
                if(levelPaint[i]+v.offset>=0||levelSite.mask[i]!=0)continue;
                int type=SuitabilityClass(levelSite,i);
                if(type==1&&!v.yellow||type==2&&!v.orange)continue;
                if((step==1?i%w>0:i%w<w-1))levelPaint[i]=Math.Max(levelPaint[i],Math.Min(0,levelPaint[i-step]+(float)v.offset)-(float)(levelSite.sx+v.offset));
                int j=i-step*w;
                if(j>=0&&j<levelPaint.Length)levelPaint[i]=Math.Max(levelPaint[i],Math.Min(0,levelPaint[j]+(float)v.offset)-(float)(levelSite.sy+v.offset));
            }
        }
        brushTrail.Clear();
        v.field=levelPaint;levelPaint=null;v.painted=brushCells;brushCells=null;
        SaveLevel(v,mode=="LevelErase"?"Erase selection":"Brush selection");
    }
    void PreviewLevel(){
        var v=LevelState;
        Btn("LevelBack").IsEnabled=levelIndex>0;Btn("LevelForward").IsEnabled=levelIndex+1<levels.Count;
        var z=levelSource;levelResult=(float[])z.Clone();
        int w=ground.w,h=ground.h;
        var bytes=new byte[z.Length*4];
        int count=0,x0=w,x1=-1,y0=h,y1=-1;
        double maxDelta=0;
        var boundary=new StreamGeometry();
        double brushEdge=v.radius*(100-v.hard);
        bool Inside(int k)=>v.field!=null&&v.field[k]+v.offset>=0&&levelSite.mask[k]==0&&z[k]>-1e30;
        using(var path=boundary.Open()){
            if(v.field!=null)foreach(var loop in TraceCells(ground,Inside,true)){
                path.BeginFigure(loop[0],false,true);
                for(int j=1;j<loop.Length;j++)path.LineTo(loop[j],true,false);
            }
            if(v.field!=null)for(int k=0;k<z.Length;k++){
                if(!Inside(k))continue;
                int x=k%w,y=k/w;
                x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
                double edge=v.painted!=null&&v.painted[k]?brushEdge:v.feather*100;
                double t=edge<=0?1:Math.Min(1,(v.field[k]+v.offset)/edge);
                double weight=t*t*(3-2*t);
                double target=v.target;
                if(v.smooth){
                    double sum=0;int samples=0;
                    for(int j=Math.Max(0,y-3);j<=Math.Min(h-1,y+3);j++)
                        for(int i=Math.Max(0,x-3);i<=Math.Min(w-1,x+3);i++){
                            int n=j*w+i;if(levelSite.mask[n]==0&&z[n]>-1e30){sum+=z[n];samples++;}
                        }
                    target=sum/samples;
                }
                levelResult[k]=(float)(z[k]+(target-z[k])*weight*v.power/100);
                count++;
                int b=k*4;
                bytes[b]=170;bytes[b+1]=226;bytes[b+2]=74;bytes[b+3]=(byte)(22+110*weight);
            }
        }
        boundary.Freeze();levelOutline=boundary;
        levelTint=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,bytes,w*4);levelTint.Freeze();
        bool changed=false;
        for(int k=0;k<z.Length;k++)if(levelResult[k]!=ground.z[k]&&levelSite.mask[k]==0){
            changed=true;maxDelta=Math.Max(maxDelta,Math.Abs(levelResult[k]-ground.baseZ[k])/100);
        }
        Btn("LevelApply").IsEnabled=changed&&maxDelta<=25&&v.corners.Length==0&&!levelBusy;
        Label("LevelSummary").Text=(count==0?"No selection":$"{count*levelSite.sx*levelSite.sy/10000:N0} m²   ·   Edge {v.offset/100:+0.##;-0.##;0} m")+
            (maxDelta>25?$"   ·   {maxDelta:0.0} m exceeds ±25 m. Reduce strength or change target.":changed?"   ·   Preview":"");
        if(count>0){
            int best=0,row=y0;
            for(int y=y0;y<=y1;y++){
                int length=0;for(int x=x0;x<=x1;x++)if(Inside(y*w+x))length++;
                if(length>best){best=length;row=y;}
            }
            var section=new Section{sculpt=true};
            for(int x=Math.Max(0,x0-6);x<=Math.Min(w-1,x1+6);x++){
                int k=row*w+x;if(z[k]>-1e30)section.pts.Add(new Sample{p=levelSite.At(k),raw=z[k],z=levelResult[k]});
            }
            profile=section;El<Border>("Profile").Visibility=Visibility.Visible;chart.InvalidateVisual();
        }else if(profile?.sculpt==true){profile=null;El<Border>("Profile").Visibility=Visibility.Collapsed;}
        board.InvalidateVisual();
    }
    void DrawLevel(DrawingContext dc){
        if(levelTint!=null){
            dc.DrawImage(levelTint,new Rect(Screen(new P(ground.x-levelSite.sx/2,ground.y-levelSite.sy/2)),new Size(ground.w*levelSite.sx*zoom,ground.h*levelSite.sy*zoom)));
            dc.PushTransform(new MatrixTransform(zoom,0,0,zoom,offset.X,offset.Y));
            dc.DrawGeometry(null,new Pen(Brushes.White,1.3/zoom){DashStyle=DashStyles.Dash},levelOutline);
            dc.Pop();
        }
        if(mode=="LevelBrush"||mode=="LevelErase"){
            var c=Screen(cursor);double r=LevelState.radius*100*zoom,inner=r*LevelState.hard/100;
            var fill=mode=="LevelErase"?"#F58668":"#72F7BC";
            if(brushTrail.Count>1){
                var path=new StreamGeometry();
                using(var ctx=path.Open()){
                    ctx.BeginFigure(Screen(brushTrail[0]),false,false);
                    for(int i=1;i<brushTrail.Count;i++)ctx.LineTo(Screen(brushTrail[i]),true,true);
                }
                dc.DrawGeometry(null,new Pen(Hue("#55"+fill.Substring(1)),2*r){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round},path);
            }
            dc.DrawEllipse(Hue("#22"+fill.Substring(1)),new Pen(Hue(fill),1.5),c,r,r);
            dc.DrawEllipse(Hue("#36"+fill.Substring(1)),new Pen(Brushes.White,1){DashStyle=DashStyles.Dash},c,inner,inner);
        }
    }
}
