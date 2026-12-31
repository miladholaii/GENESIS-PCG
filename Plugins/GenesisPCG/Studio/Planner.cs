using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;
using P=System.Windows.Point;

partial class Studio {
    public class Shape {
        public string id{get;set;}=Guid.NewGuid().ToString("N").ToUpperInvariant();
        public string layer{get;set;}
        public string meta{get;set;}="";
        public bool closed{get;set;}
        public bool curve{get;set;}
        public bool locked{get;set;}
        public bool visible{get;set;}=true;
        public double size{get;set;}=400;
        public double[] points{get;set;}
        public int Count()=>points.Length/3;
        public P At(int i)=>new P(points[i*3],points[i*3+1]);
        public Shape Copy(){var x=(Shape)MemberwiseClone();x.points=(double[])points.Clone();return x;}
    }
    public class PlanDoc {
        [ScriptIgnore] public string[] terrainMoves=Array.Empty<string>();
        public string historyLabel="Initial plan";
        public LaneGuide[] laneGuides{get;set;}
        public RoadNode[] junctionNodes{get;set;}
        public Shape[] zones{get;set;}=new Shape[0];
        public int schema{get;set;}=7;
        public string units{get;set;}="cm";
        public string crs{get;set;}="LOCAL";
        public string verticalDatum{get;set;}="UnrealZ";
        public string axes{get;set;}="X-right/Y-down/Z-up";
        public double[] extentCm{get;set;}
        public int[] resolution{get;set;}
        public string noData{get;set;}="float32-min";
        public string rev{get;set;}
        public string session{get;set;}
        public string map{get;set;}
        public string[] selected{get;set;}=new string[0];
        public Shape[] items{get;set;}=new Shape[0];
    }
    class Board:FrameworkElement {
        public Studio app;
        protected override void OnRender(DrawingContext dc){app.Paint(dc);}
    }
    class Terrain {
        public int w,h;
        public double x,y,dx,dy,min,max;
        public float[] z,baseZ;public Site site;
        public ImageSource image;
        public double Height(P p,bool natural=false)=>Height(p,natural?baseZ:z);
        public double Height(P p,float[] z){
            double u=(p.X-x)/dx*(w-1),v=(p.Y-y)/dy*(h-1);
            if(u<0||v<0||u>w-1||v>h-1)return double.NaN;
            int i=Math.Min(w-2,(int)u),j=Math.Min(h-2,(int)v),a=i+w*j;
            u-=i;v-=j;
            if(z[a]<-1e30||z[a+1]<-1e30||z[a+w]<-1e30||z[a+w+1]<-1e30)return double.NaN;
            return (1-v)*(z[a]*(1-u)+z[a+1]*u)+v*(z[a+w]*(1-u)+z[a+w+1]*u);
        }
        public Terrain(string path){
            using(var f=new BinaryReader(File.OpenRead(path))){
                w=f.ReadInt32();h=f.ReadInt32();x=f.ReadDouble();y=f.ReadDouble();dx=f.ReadDouble();dy=f.ReadDouble();
                if(w<2||h<2||w>513||h>513||dx<=0||dy<=0)throw new IOException("Invalid terrain");
                z=Enumerable.Range(0,w*h).Select(i=>f.ReadSingle()).ToArray();
                baseZ=f.BaseStream.Length>=f.BaseStream.Position+w*h*4?Enumerable.Range(0,w*h).Select(i=>f.ReadSingle()).ToArray():z;
                min=z.Where(t=>t>-1e30).Min();max=z.Max();
            }
        }
        public void Raster(string mode){
            var bytes=new byte[w*h*4];
            for(int i=0;i<z.Length;i++){
                double a=z[i];if(a<-1e30)continue;
                double b=i%w==0||z[i-1]<-1e30?a:z[i-1],c=i<w||z[i-w]<-1e30?a:z[i-w];
                double sx=(a-b)*(w-1)/dx,sy=(a-c)*(h-1)/dy;
                double slope=Math.Atan(Math.Sqrt(sx*sx+sy*sy))*180/Math.PI;
                double t=(a-min)/Math.Max(1,max-min),light=Math.Max(.55,Math.Min(1.45,1+(sx+sy)*1.5));
                double r=30+t*145,g=60+t*103,blue=78+t*49;
                if(mode=="Slope"){double h0=Math.Min(1,slope/25);r=27+h0*195;g=145-h0*83;blue=121-h0*66;light=1;}
                if(mode=="Contours"){


                    r=28+69*t;g=58+65*t;blue=47+33*t;
                }
                if(site!=null&&mode=="Buildability"){
                    var col=suitabilityColors[SuitabilityClass(site,i)];
                    r=col>>16;g=(col>>8)&255;blue=col&255;light=.9;
                }
                if(site!=null&&mode=="Prepared"&&site.mask[i]==0){
                    double amount=Math.Min(1,Math.Sqrt(Math.Abs(site.z[i]-a)/100));
                    r=75+(site.z[i]<a?170:-40)*amount;blue=80+(site.z[i]>a?175:-35)*amount;g=85+25*amount;light=1;
                }
                bytes[4*i]=(byte)Math.Min(255,blue*light);bytes[4*i+1]=(byte)Math.Min(255,g*light);
                bytes[4*i+2]=(byte)Math.Min(255,r*light);bytes[4*i+3]=255;
            }
            image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,bytes,w*4);image.Freeze();
        }
    }
    Board board;Terrain ground;
    string planRev="",planMap="",planStamp="",terrainId="",mode="Select",view="Contours",ink="Street";
    PlanDoc doc=new PlanDoc(),before;
    readonly Stack<PlanDoc> back=new Stack<PlanDoc>(),forward=new Stack<PlanDoc>();
    int historyDir;
    readonly Dictionary<string,string> colors=new Dictionary<string,string>{{"Street","#FFCB74"},{"Alley","#FFEAC5"},{"Housing","#6EE6BE"},{"Market","#FF967D"},{"Park","#A7DA6C"},{"Landmark","#CBA6FF"},{"Water","#61B9FF"},{"Exclude","#F67690"},{"Parcel","#8CD1BD"}};
    Dictionary<string,CheckBox> layers=new Dictionary<string,CheckBox>();
    List<P> draft=new List<P>(); P cursor,offset,anchor,down;
    double zoom=.04;
    string drag=""; int vtx=-1;Shape[] ghost;
    readonly JavaScriptSerializer codec=new JavaScriptSerializer{MaxJsonLength=16777216};
    Brush ColorOf(string key,byte alpha=255){
        var c=(Color)ColorConverter.ConvertFromString(colors.ContainsKey(key)?colors[key]:"#92A6BD");c.A=alpha;
        var b=new SolidColorBrush(c);b.Freeze();return b;
    }
    P Screen(P p)=>new P(p.X*zoom+offset.X,p.Y*zoom+offset.Y);
    P World(P p)=>new P((p.X-offset.X)/zoom,(p.Y-offset.Y)/zoom);
    bool Shown(Shape f)=>!layers.ContainsKey(f.layer)||layers[f.layer].IsChecked==true;
    Shape[] Picked()=>doc.items.Where(f=>doc.selected.Contains(f.id)).ToArray();
    void FitMap(){
        if(board.ActualWidth<5)return;
        var r=ground==null?new Rect(-5000,-5000,10000,10000):new Rect(ground.x,ground.y,ground.dx,ground.dy);
        if(ground==null&&doc.items.Any(f=>f.Count()>0)){
            r=Rect.Empty;foreach(var f in doc.items)for(int i=0;i<f.Count();i++)r.Union(f.At(i));r.Inflate(400,400);
        }
        zoom=.91*Math.Min(board.ActualWidth/r.Width,board.ActualHeight/r.Height);
        offset=new P(board.ActualWidth*.5-(r.X+r.Width*.5)*zoom,board.ActualHeight*.5-(r.Y+r.Height*.5)*zoom);
        UpdateMapLegend();
        board.InvalidateVisual();
    }
    void TextAt(DrawingContext dc,string text,P p,Brush b,double size=12){
        dc.DrawText(new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,b,VisualTreeHelper.GetDpi(board).PixelsPerDip),p);
    }
    PathGeometry Outline(Shape f,bool screen){
        Func<int,P> point=i=>screen?Screen(f.At(i)):f.At(i);
        var fig=new PathFigure{StartPoint=point(0),IsClosed=f.closed};
        var handles=f.curve?HandleData(f):null;
        for(int i=1;i<=f.Count()-(f.closed?0:1);i++){
            int n=f.Count(),j=i%n;
            if(f.curve){
                var a=point(i-1);var b=point(j);
                var prev=point(i>1?i-2:f.closed?n-1:0);var next=point(j+1<n?j+1:f.closed?0:n-1);
                var scale=(screen?zoom:1)/3;
                fig.Segments.Add(new BezierSegment(a+Tangent(f,i-1,handles)*scale,b-Tangent(f,j,handles)*scale,b,true));
            }else fig.Segments.Add(new LineSegment(point(j),true));
        }
        return new PathGeometry(new[]{fig});
    }
    void Paint(DrawingContext dc){
        double w=board.ActualWidth,h=board.ActualHeight;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
        if(ground!=null){
            dc.PushOpacity(presentationMap||view=="Buildability"||view=="Prepared"?1:.70);
            dc.DrawImage(ground.image,new Rect(Screen(new P(ground.x,ground.y)),new Size(ground.dx*zoom,ground.dy*zoom)));
            dc.Pop();
        }
        PaintTerrainMask(dc);
        double unit=Math.Pow(10,Math.Ceiling(Math.Log10(45/zoom)));
        if(unit*zoom>240)unit/=5;else if(unit*zoom>120)unit/=2;
        var grid=new Pen(new SolidColorBrush(Color.FromArgb(32,192,218,227)),1);
        if(!presentationMap){
            for(double x=offset.X%(unit*zoom);x<w;x+=unit*zoom)dc.DrawLine(grid,new P(x,0),new P(x,h));
            for(double y=offset.Y%(unit*zoom);y<h;y+=unit*zoom)dc.DrawLine(grid,new P(0,y),new P(w,y));
        }
        Isolines(dc);
        PaintCityPreview(dc);
        var picked=new HashSet<string>(doc.selected);
        var viewport=new Rect(World(new P(-24,-24)),World(new P(w+24,h+24)));
        PaintDensity(dc);
        PaintRoadEarthwork(dc);
        var render=MapVisible(viewport,picked);
        var transient=(ghost??Array.Empty<Shape>()).ToDictionary(f=>f.id);
        var proposed=new HashSet<Shape>(proposal);
        if(stagedPlan!=null){
            var changed=new HashSet<string>(stagedPlan.items.Select(x=>x.id).Concat(stagedPlan.remove));
            if(roadBeforeView)render=render.Concat(doc.items.Where(x=>changed.Contains(x.id))).Distinct();
            else{
                render=render.Where(x=>!changed.Contains(x.id)).Concat(stagedPlan.items);
                foreach(var f in stagedPlan.items)transient[f.id]=f;
            }
        }
        foreach(var f0 in render.Concat(proposal).Where(Shown).OrderBy(f=>!f.closed)){
            bool moving=transient.TryGetValue(f0.id,out var changed);
            var f=moving?changed:f0;
            bool sel=picked.Contains(f.id);
            if(f.Count()<2)continue;
            bool inProposal=proposed.Contains(f);
            var g=MapPath(f,moving||inProposal);
            if(!g.Bounds.IntersectsWith(new Rect(0,0,w,h)))continue;
            bool ghostRoad=Road(f)&&proposalBed!=null&&El<CheckBox>("GhostNetwork").IsChecked==true&&inProposal;
            bool sectionDetail=MapDetail==2&&Road(f)&&!ghostRoad&&!moving&&!inProposal;
            if(sectionDetail)PaintRoadSection(dc,f);
            else if(!f.closed&&!ghostRoad&&MapDetail!=0)dc.DrawGeometry(null,new Pen(Hue("#C98E9994"),Math.Max(2,f.size*zoom)),g);
            var pen=new Pen(sel?Brushes.White:ColorOf(f.layer),sel?2.8:1.9);
            if(f.locked)pen.DashStyle=DashStyles.Dash;
            dc.DrawGeometry(f.closed?(IsVilla(f)?new SolidColorBrush(Color.FromArgb(134,255,190,75)):ColorOf(f.layer,(byte)(f.layer=="Parcel"?45:124))):null,pen,g);
            if(MapDetail==2)PaintPatternGuides(dc,f);
            if(sel)for(int i=0;i<f.Count();i++)dc.DrawEllipse(Brushes.White,new Pen(Brushes.Black,1),Screen(f.At(i)),4.5,4.5);
            if(sel||MapDetail==2&&!presentationMap&&f.closed&&g.Bounds.Width>135&&g.Bounds.Height>60){
                var p=g.Bounds.TopLeft+new Vector(6,7);
                string title=(f.locked?"L  ":"")+(IsVilla(f)?"Luxury":f.layer)+"  "+f.id.Substring(0,5);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(190,16,24,32)),null,new Rect(p,new Size(title.Length*7+10,20)),4,4);
                TextAt(dc,title,p+new Vector(5,1),Brushes.White,11);
            }
        }
        PaintDevelopment(dc);PaintFailedParcels(dc);DrawZones(dc);PaintBuildableArea(dc);PaintSpots(dc);DrawChecks(dc);PaintRoadMove(dc);
        if(doc.selected.Length==1)foreach(var f in (ghost??Picked()).Where(x=>x.curve))DrawHandles(dc,f);
        if(levelOpen)DrawLevel(dc);
        Sketch(dc);Overlay082(dc);
        if(drag=="box")dc.DrawRectangle(ColorOf("Water",40),new Pen(Brushes.LightBlue,1),new Rect(down,Screen(cursor)));
        if(ground==null&&doc.items.Length==0&&draft.Count==0)TextAt(dc,"Capture terrain or draw in world space",new P(24,52),Brushes.LightSteelBlue,17);

        if(view=="Buildability"&&ground!=null&&greenEdges!=null)PaintSuitabilityKey(dc,Math.Max(84,unit*zoom+30),w,h);
        dc.DrawLine(new Pen(Brushes.White,2),new P(16,h-16),new P(16+unit*zoom,h-16));
        TextAt(dc,(unit/100).ToString("0.##")+" m",new P(16,h-38),Brushes.White);
    }
    string AutoFile=>Path.Combine(root,"Plans",(string)state["workspace"],string.Concat(((string)state["project"]+planMap).Select(c=>char.IsLetterOrDigit(c)?c:'_'))+".json");
    void SavePlan(string file){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        RefreshNodes();var data=new PlanDoc{laneGuides=Guides082(),junctionNodes=nodes082.ToArray(),zones=zones,rev=planRev,items=doc.items,map=planMap,selected=doc.selected};
        if(ground!=null){
            data.extentCm=new[]{ground.x,ground.y,ground.dx,ground.dy};
            data.resolution=new[]{ground.w,ground.h};
        }
        File.WriteAllText(tmp,codec.Serialize(data));
        if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
        Label("SavedPlan").Text="Saved  ·  "+DateTime.Now.ToString("HH:mm:ss")+"   /   "+doc.items.Length+" items";
    }
    Shape[] restoreZonesPending; string restoreToken;
    void ResetPlan(){
        ResetLevel();
        if(board==null)return;
        planReview?.Cancel();CloseContext();
        afterNetwork=Array.Empty<Shape>();afterNetworkToken=null;
        Discard();reverseFrom=null;reverseTicket++;gradeSeq++;pins.Clear();profile=null;cached=null;cachedDoc=null;gradeAfter=gradeToken="";El<Border>("Profile").Visibility=Visibility.Collapsed;
        CaptureBase();ClearCity();ground=null;ResetDatum();planRev=planStamp=terrainId=planMap="";
        zones=new Shape[0];zoneBack.Clear();zoneDrag=null;ZoneList();terrainMoves=Array.Empty<string>();pendingTerrainMoves=null;
        ClearChecks();restoreZonesPending=null;restoreToken=null;activeNode=nodeRevision=null;nodes082.Clear();before=null;back.Clear();forward.Clear();historyTitle="Initial plan";nextHistoryTitle=null;doc=new PlanDoc();
        draft.Clear();drag="";ghost=null;Label("TerrainInfo").Text=Label("SavedPlan").Text="";board.InvalidateVisual();
    }
    void PollPlan(bool ack){
        string map=(string)state["map"];
        if(map!=planMap){ResetPlan();planMap=map;Label("PlanMap").Text=map;}
        string tid=(string)state["capture"];bool newCapture=tid!=""&&tid!=terrainId;
        if(tid!=terrainId)Discard();
        if(tid==""&&terrainId!=""){ResetLevel();ClearChecks();ClearCity();terrainId="";ground=null;ResetDatum();Label("TerrainInfo").Text="Recapture terrain";board.InvalidateVisual();}
        if(tid!=""&&tid!=terrainId){
            ResetLevel();
            ClearCity();
            ClearChecks();CaptureBase();ground=new Terrain(FileAt("terrain.bin"));site=null;ground.Raster(view);terrainId=tid;RestoreTerrainMasks();
            ResetDatum();
            FitMap();UpdateInfo();
        }
        var stamp=(string)state["plan"];
        if(stamp==""||stamp==planStamp&&!ack){if(newCapture){AutoDatumOnLoad();RefreshAnalysisView();}return;}
        var next=codec.Deserialize<PlanDoc>(File.ReadAllText(FileAt("plan.json")));
        if(next.session!=session||next.map!=map)return;
        ValidateDocument(next);
        bool first=planRev=="",edited=!first&&next.rev!=planRev;
        if(edited){
            ClearCity();
            if(before!=null&&ack&&((string)state["result"]).StartsWith("Plan synced")){
                AdvanceHistory(historyDir,nextHistoryTitle??"Edit plan");
                if(pendingTerrainMoves!=null)terrainMoves=pendingTerrainMoves;
            }else{back.Clear();forward.Clear();}
            if(drag!=""){drag="";ghost=null;board.ReleaseMouseCapture();}
        }
        if(ack){
            if(afterNetworkToken==(string)state["ack"]){
                if(!((string)state["result"]).StartsWith("Plan synced"))afterNetwork=Array.Empty<Shape>();
                afterNetworkToken=null;
            }else if(edited)afterNetwork=Array.Empty<Shape>();
            if(edited&&restoreZonesPending!=null&&restoreToken==(string)state["ack"]&&((string)state["result"]).StartsWith("Plan synced")){
                SetZones(restoreZonesPending,false);
            }
            restoreZonesPending=null;restoreToken=null;before=null;historyDir=0;nextHistoryTitle=null;pendingTerrainMoves=null;
        }
        if(edited){ClearChecks();if(developmentTarget!=null)CloseContext();}
        var previous=doc;
        if(!first&&!edited)next.items=doc.items;
        planStamp=stamp;planRev=next.rev;doc=next;
        if(!Drawing&&doc.selected.Length==1&&!previous.selected.SequenceEqual(doc.selected)){
            var selected=Picked().SingleOrDefault();
            if(selected!=null&&RoadLayer(selected)&&(page=="City Planning"||page=="Roads"&&roadSettingsOpen))
                OpenRoadDrawer(selected.layer,true);
        }
        if(edited){
            Discard();gradeSeq++;
            if(!ack)FromEditor(previous);
            else {reverseFrom=null;reverseTicket++;}
        }

        if(edited)try{SavePlan(AutoFile);}catch(Exception e){Label("SavedPlan").Text=e.Message;}
        if(first){
            RestoreZones();FitMap();
            if(tid==""&&next.selected.Length==0&&pending==""&&
               (map=="/Game/Genesis/StudioHills"||map=="/Game/Genesis/ZonedCity"||map=="/Game/Genesis/EmptyTerrain"))
                board.Dispatcher.BeginInvoke(new Action(()=>{if(connected&&map==planMap&&pending=="")Send("plan.capture");}));
        }
        if(newCapture)AutoDatumOnLoad();
        if(edited||newCapture)RefreshAnalysisView();
        if(first&&File.Exists(AutoFile))Label("SavedPlan").Text="Local snapshot available  /  Recover";
        UpdateInfo();board.InvalidateVisual();
    }
    System.Threading.CancellationTokenSource planReview;
    async void ReviewPlan(int outside,int steep,int invalid){
        planReview?.Cancel();
        Label("PlanAdvice").Text="";
        if(!Watch||outside+steep+invalid==0||!El<Grid>("Plan").IsVisible)return;
        planReview=new System.Threading.CancellationTokenSource();
        var token=planReview.Token;
        try{
            await System.Threading.Tasks.Task.Delay(1900,token);
            var model=await Advisor.Active(token);
            if(model==null||!Watch||token.IsCancellationRequested)return;
            var options=new List<Advisor.Choice>();
            if(invalid>0)options.Add(new Advisor.Choice("Invalid",invalid,"Inspect road or polygon crossings before building."));
            if(outside>0)options.Add(new Advisor.Choice("Bounds",outside,"Capture the full Landscape to check outlying vertices."));
            if(steep>0)options.Add(new Advisor.Choice("Slope",steep,"Check steep segments against the contour view."));
            var data=new D{{"outside",outside},{"steep",steep},{"invalid",invalid},{"count",doc.items.Length}};
            var pick=await Advisor.Consult(model,data,false,"Terrain",options,"plan geometry",token);
            if(Watch&&!token.IsCancellationRequested)Label("PlanAdvice").Text=pick.Skill+"  /  "+pick.Reason;
        }catch(Exception){if(!token.IsCancellationRequested)Label("PlanAdvice").Text="Local checks only";}
    }
    void UpdateInfo(){
        RefreshNodes();Tree();Details();Bar();
        var sel=Picked();var f=sel.FirstOrDefault();
        Label("PickInfo").Text=f==null?doc.items.Length+" items   /   none selected":sel.Length>1?sel.Length+" items selected":f.layer+"    "+(f.locked?"Locked":"Editable")+"\n"+f.id+"\n"+f.Count()+" vertices   /   "+(f.closed?"Closed":"Open");
        if(sel.Length==1)El<TextBox>("Dimension").Text=(f.size/100).ToString("0.##");
        int steep=0,outside=0;
        if(!double.TryParse(El<TextBox>("Grade").Text,out double target)||!(target>=1&&target<=25))target=15;
        var checkItems=doc.items.Concat(proposal).ToArray();
        foreach(var x in checkItems){
            for(int i=0;i<x.Count();i++){
                if(ground!=null&&double.IsNaN(ground.Height(x.At(i))))outside++;
                if(!x.closed&&i>0){
                    P a=x.At(i-1),b=x.At(i);
                    double length=(b-a).Length;
                    if(ground==null){
                        if(Math.Abs(x.points[3*i+2]-x.points[3*i-1])>target*.01*length)steep++;
                    }else{
                        int steps=Math.Min(128,Math.Max(1,(int)Math.Ceiling(length/150)));
                        double last=ground.Height(a);
                        for(int k=1;k<=steps;k++){
                            double z=ground.Height(a+(b-a)*(k/(double)steps));
                            if(Math.Abs(z-last)>target*.01*length/steps){steep++;break;}
                            last=z;
                        }
                    }
                }
            }
        }
        int invalid=checkItems.Count(x=>x.Count()<=128&&!Valid(x));
        ReviewPlan(outside,steep,invalid);
        Label("Check").Text=(invalid>0?invalid+" invalid outlines\n":"")+(outside+steep==0?(ground==null?"Capture to check coverage.":"Coverage OK   /   no grades over "+target+"%"):outside+" vertices outside capture\n"+steep+(steep==1?" segment":" segments")+" over "+target+"% grade");
    }
    bool Valid(Shape f){
        if(f==null||f.layer==null||f.points==null||f.points.Length%3!=0||f.Count()<(f.closed?3:2)||f.Count()>1024||f.points.Any(n=>double.IsNaN(n)||double.IsInfinity(n))||!Guid.TryParseExact(f.id,"N",out var guid)||!colors.ContainsKey(f.layer)||!(f.size>=1&&f.size<=10000))return false;
        int n=f.Count(),m=f.closed?n:n-1;
        double area=0;
        for(int i=0;i<m;i++){
            P a=f.At(i),b=f.At((i+1)%n);
            if((b-a).Length<1)return false;
            area+=Vector.CrossProduct(a-f.At(0),b-f.At(0));
            for(int j=i+2;j<m;j++){
                if(f.closed&&i==0&&j==m-1)continue;
                P c=f.At(j),d=f.At((j+1)%n);
                if(new Rect(a,b).IntersectsWith(new Rect(c,d))&&
                    Vector.CrossProduct(b-a,c-a)*Vector.CrossProduct(b-a,d-a)<=0&&
                    Vector.CrossProduct(d-c,a-c)*Vector.CrossProduct(d-c,b-c)<=0)return false;
            }
        }
        return !f.closed||Math.Abs(area)>1;
    }
    void SelectPlan(string[] ids){lastVertex=-1;Send("plan.select",new D{{"selected",ids}});}
    void Commit(IEnumerable<Shape> edits,string[] remove=null,string[] select=null,int dir=0,bool automatic=false,Site bed=null,string action=null,bool reset=false,
        string roadTerrain=null,D[] terrainRestore=null,string[] restoreMoves=null){
        if(pending!=""||!connected||planRev=="")return;
        var list=edits.ToArray();remove=remove??new string[0];
        if(list.Any(f=>!Valid(f))){Status("Invalid outline. Check crossings, duplicate points or missing terrain.");return;}
        if(list.Length==0&&remove.Length==0&&terrainRestore==null)return;
        if(ground!=null&&dir==0&&bed==null&&!automatic&&list.Any(f=>Road(f)||Lot(f))){
            try{
                var map=site?.g==ground?site:Analyze();
                foreach(var f in list.Where(f=>Road(f)||Lot(f))){
                    if(doc.items.Any(x=>x.id==f.id&&!Changed(x,f)))continue;
                    var ring=Enumerable.Range(0,f.Count()).Select(f.At).ToArray();
                    double pad=f.closed?0:f.size/2+Math.Max(map.sx,map.sy);
                    foreach(var k in map.Area(Outline(f,false).Bounds,pad)){
                        if(map.mask[k]!=3&&map.mask[k]!=5&&map.mask[k]!=6)continue;
                        var pt=map.At(k);
                        bool hit=f.closed?HitTest(ring,pt):Enumerable.Range(1,f.Count()-1).Any(i=>new Edge{a=f.At(i-1),b=f.At(i)}.Distance(pt)<=pad);
                        if(hit)throw new Exception(map.mask[k]==6?"The outline overlaps a protected Gaea map.":
                            map.mask[k]==5?"Water protected. Move the outline away from the water.":"Mountain protected. Move the outline below the slope.");
                    }
                }
            }catch(Exception ex){Report(ex.Message);return;}
        }
        if(dir==0&&(list.Any(Road)||doc.items.Any(g=>Road(g)&&remove.Contains(g.id)))){
            try{
                var patchSet=list.ToDictionary(f=>f.id);
                var allRoads=doc.items.Where(g=>Road(g)&&!patchSet.ContainsKey(g.id)&&!remove.Contains(g.id)).Concat(list.Where(Road)).Select(g=>g.Copy()).ToArray();
                var graph=new Network(allRoads);
                BindJunctions(graph,allRoads);
                var original=doc.items.ToDictionary(g=>g.id);
                foreach(var g in allRoads)if(!g.locked&&(patchSet.ContainsKey(g.id)||bed==null&&!Enumerable.SequenceEqual(Links(original[g.id]).junctions??new string[0],Links(g).junctions??new string[0])))patchSet[g.id]=g;
                if(select==null)select=list.Select(g=>g.id).ToArray();
                list=patchSet.Values.ToArray();
            }catch(Exception ex){Report(ex.Message);return;}
        }
        before=HistorySnapshot();historyDir=dir;
        nextHistoryTitle=action??(bed!=null?"Apply city":remove.Length>0?"Delete "+remove.Length+" items":
            list.Length==1&&!doc.items.Any(f=>f.id==list[0].id)?"Draw "+list[0].layer:"Edit plan");
        var patch=new D{{"schema",7},{"automatic",automatic},{"items",list},{"remove",remove},{"selected",select??list.Select(f=>f.id).ToArray()}};
        if(reset)patch["reset"]=true;
        if(bed!=null)patch["terrain"]=bed.Payload(terrainId);
        if(roadTerrain!=null)patch["terrainRecord"]=roadTerrain;
        if(terrainRestore!=null)patch["terrainRestore"]=terrainRestore;
        if(codec.Serialize(patch).Length>6500000){before=null;Status("Batch too large. Edit smaller groups.");return;}
        Send("plan.patch",patch);
        if(pending!="")pendingTerrainMoves=roadTerrain!=null?terrainMoves.Concat(new[]{roadTerrain}).ToArray():restoreMoves;
    }
    void Restore(PlanDoc target,int dir,string action=null,bool reset=false){
        if(target==null||target.map!=planMap||target.items==null||target.items.Any(f=>!Valid(f))){Status("Invalid plan or different map.");return;}
        var all=target.items.ToDictionary(f=>f.id);var old=doc.items.ToDictionary(f=>f.id);
        var edits=target.items.Where(f=>!old.TryGetValue(f.id,out var item)||
            Changed(item,f)||item.meta!=f.meta||item.visible!=f.visible||item.closed!=f.closed||item.locked!=f.locked).ToArray();
        var remove=old.Keys.Where(id=>!all.ContainsKey(id)).ToArray();
        if(!reset&&old.Values.Any(f=>f.locked&&(remove.Contains(f.id)||edits.Any(x=>x.id==f.id)))){Status("Unlock affected items first.");return;}
        if(pending!=""||!connected||planRev==""){Status("Wait for Unreal before restoring.");return;}
        var targetTerrain=dir==0?terrainMoves:target.terrainMoves;
        var terrainRestore=TerrainHistory(targetTerrain);
        if(edits.Length==0&&remove.Length==0&&terrainRestore==null){
            before=HistorySnapshot();
            SetZones(target.zones,false);
            AdvanceHistory(dir,action??target.historyLabel);
            before=null;return;
        }
        Commit(edits,remove,target.selected??new string[0],dir,action:action??target.historyLabel,reset:reset,
            terrainRestore:terrainRestore,restoreMoves:targetTerrain);
        if(pending!=""){restoreZonesPending=target.zones;restoreToken=pending;}
    }
    void History(int d){
        if(d==0)return;
        if(levelOpen){LevelHistory(d);return;}
        if(stagedPlan?.roadMove==true){Discard();return;}
        var h=d<0?back:forward;int count=Math.Abs(d);
        if(h.Count>=count)Restore(h.ElementAt(count-1),d);else Status("Plan history is empty.");
    }
    void LoadPlan(string path){
        if(!File.Exists(path)){Status("No snapshot for this level.");return;}
        PlanDoc loaded;
        try{loaded=codec.Deserialize<PlanDoc>(File.ReadAllText(path));ValidateDocument(loaded);ValidateZones(loaded.zones,true);}
        catch(Exception ex){Report("Cannot load: "+ex.Message);return;}
        var old=planRev;
        if(MessageBox.Show(window,"Replace planner items in this level with the saved snapshot?","Load city plan",MessageBoxButton.OKCancel)==MessageBoxResult.OK&&planRev==old&&loaded.map==planMap){try{Restore(loaded,0);}catch(Exception ex){Report(ex.Message);}}
    }
    Shape Create(IEnumerable<P> pts,bool closed,bool curve,Shape source=null){
        var f=source?.Copy()??new Shape{layer=ink,visible=El<CheckBox>("Preview3D").IsChecked==true};
        if(source==null&&double.TryParse(El<TextBox>("Dimension").Text,out double width))f.size=width*100;
        f.id=Guid.NewGuid().ToString("N").ToUpperInvariant();f.closed=closed;f.curve=curve;
        f.points=pts.SelectMany(p=>new[]{p.X,p.Y,ground==null?0:ground.Height(p)}).ToArray();
        return f;
    }
    void Mode(string m){
        if(levelOpen&&m!="Pan"&&!m.StartsWith("Level"))LeaveLevel();
        detach082=false;zoneDrag=null;mode=m;board.Cursor=(m=="Line"||m=="Curve"||m=="Polygon"||m=="LevelPen")?Cursors.Pen:Cursors.Arrow;draft.Clear();ghost=null;drag="";board.ReleaseMouseCapture();Bar();
        foreach(Button b in El<WrapPanel>("Tools").Children)b.Background=(string)b.Content==mode?ColorOf("Street",120):new SolidColorBrush(Color.FromRgb(44,53,64));
        Label("Hint").Text=m=="Select"?"Drag a vertex or feature  ·  Ctrl-click to add  ·  drag empty space for box selection  ·  wheel zoom  ·  middle pan":
            m=="Pan"?"Drag to pan  ·  wheel to zoom":m=="Split"?"Select one polygon first, then draw a cutting line with two clicks. For a line, click a segment.":
            m=="Paint"?"Click an outline to assign the active layer.":"Click to add points  ·  right-click or Enter to finish  ·  Backspace removes last point  ·  Esc cancels";
        board.InvalidateVisual();
    }
    void Finish(){
        if(mode=="Arc"||mode=="Section"||draft.Count==0)return;
        if(mode=="LevelPen"){Run(FinishLevelPen);return;}
        if(mode=="Measure"){Tool("Select");return;}
        if(mode=="Sculpt"){Run(()=>AreaStroke(draft.ToArray()));return;}
        if(mode=="Zone"){FinishZone();return;}
        var f=Create(draft,mode=="Polygon",mode=="Curve");
        if(!Valid(f)){Status("Check terrain coverage, point count and intersections.");return;}
        if(Road(f))try{ProfileRoad(f);ApplyDraftRoad(f);if(JoinEnabled)JoinEnds(f,doc.items);}catch(Exception ex){Report(ex.Message);return;}
        if(Lot(f)&&!ValidateDevelopmentDraw(f))return;
        if(Lot(f))MarkManual(f);
        if(Building(f))Place(f);else Commit(new[]{f});Mode("Select");
    }
    void Change(Action<Shape> action,bool unlock=false){
        var sel=Picked().Select(f=>f.Copy()).ToArray();
        if(sel.Length==0||sel.Any(f=>f.locked)&&(!unlock||sel.Length!=1)){Status("Select editable items or unlock one item.");return;}
        foreach(var f in sel)action(f);
        if(!unlock)foreach(var lot in sel.Where(Lot))MarkManual(lot);
        if(!unlock&&sel.Any(f=>Road(f)&&doc.items.Any(t=>t.id==f.id&&t.size!=f.size)))Reflow(sel);
        else Commit(sel);
    }
    static List<P> Polygon(Geometry g){
        var result=g.GetFlattenedPathGeometry(.05,ToleranceType.Absolute);
        if(result.Figures.Count!=1)return null;
        var fig=result.Figures[0];var pts=new List<P>{fig.StartPoint};
        foreach(var seg in fig.Segments){
            if(seg is PolyLineSegment line)pts.AddRange(line.Points);
            if(seg is LineSegment part)pts.Add(part.Point);
        }
        for(int i=pts.Count-1;i>=1;i--)if((pts[i]-pts[i-1]).Length<1)pts.RemoveAt(i);
        if((pts.Last()-pts.First()).Length<1)pts.RemoveAt(pts.Count-1);
        return pts.Count<3?null:pts;
    }
    void Merge(){
        var a=Picked();
        if(ground==null){Status("Capture terrain before merging.");return;}
        if(a.Length<2||a.Any(f=>!f.closed||f.locked||f.curve)){Status("Select adjoining unlocked straight polygons.");return;}
        Geometry g=Outline(a[0],false);
        foreach(var f in a.Skip(1))g=Geometry.Combine(g,Outline(f,false),GeometryCombineMode.Union,null);
        var pts=Polygon(g);
        if(pts==null){Status("Union must yield one polygon without holes.");return;}
        var merged=Create(pts,true,false,a[0]);merged.id=a[0].id;
        RecordParents(merged,a);
        Commit(new[]{merged},a.Skip(1).Select(f=>f.id).ToArray());
    }
    void Split(P p){
        var a=Picked();
        if(ground==null){Status("Capture terrain before splitting.");return;}
        if(a.Length!=1||a[0].locked||a[0].curve){Status("Select one unlocked straight line or polygon.");return;}
        var f=a[0];Shape left,right;
        if(!f.closed){
            int best=0;double dist=double.MaxValue;P cut=p;
            for(int i=1;i<f.Count();i++){
                Vector v=f.At(i)-f.At(i-1);
                var q=f.At(i-1)+v*Math.Min(1,Math.Max(0,Vector.Multiply(p-f.At(i-1),v)/v.LengthSquared));
                if((q-p).Length<dist){best=i;dist=(q-p).Length;cut=q;}
            }
            if(dist*zoom>16||best==0){Status("Click closer to a segment.");return;}
            var pts=Enumerable.Range(0,f.Count()).Select(f.At).ToList();
            int k=best;
            if((cut-pts[best-1]).Length<1)k--;else if((cut-pts[best]).Length>=1)pts.Insert(k,cut);
            left=Create(pts.Take(k+1),false,false,f);right=Create(pts.Skip(k),false,false,f);
        }else{
            if(draft.Count==0){draft.Add(p);return;}
            P q=draft[0];Vector v=p-q;if(v.Length<1)return;v.Normalize();
            var g=Outline(f,false);v*=4*((g.Bounds.TopLeft-q).Length+g.Bounds.Width+g.Bounds.Height+1);
            Vector d=new Vector(-v.Y,v.X);
            var side=new PathGeometry(new[]{new PathFigure(q-v,new[]{new PolyLineSegment(new[]{q+v,q+v+d,q-v+d},true)},true)});
            var l=Polygon(Geometry.Combine(g,side,GeometryCombineMode.Intersect,null));var r=Polygon(Geometry.Combine(g,side,GeometryCombineMode.Exclude,null));
            draft.Clear();
            if(l==null||r==null){Status("The cut must produce two simple polygons.");return;}
            left=Create(l,true,false,f);right=Create(r,true,false,f);
        }
        left.id=f.id;RecordParents(left,a);RecordParents(right,a);Commit(new[]{left,right});Mode("Select");
    }
    P Snapped(P p){
        if(levelOpen||mode=="ZeroArea"||mode=="ZeroPoint"||mode=="Zone"||mode=="Adjust"||mode=="Brush"||mode=="PickZ"||mode=="Sculpt")return p;
        if(detach082||El<CheckBox>("Snap").IsChecked!=true||Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return p;
        double best=9/zoom;P hit=new P(Math.Round(p.X/100)*100,Math.Round(p.Y/100)*100);
        var nearby=new Rect(new P(p.X-best,p.Y-best),new P(p.X+best,p.Y+best));
        foreach(var f in MapNear(nearby).Where(Shown)){
            if((mode=="Line"||mode=="Curve"||mode=="Arc")&&(ink=="Street"||ink=="Alley")&&(!Road(f)||!JoinEnabled))continue;
            if(ghost!=null&&ghost.Any(g=>g.id==f.id))continue;
            if(ghost!=null&&ghost.Length==1&&Building(ghost[0])&&vtx<0)continue;
            if(ghost!=null&&ghost.Any(Road)&&(!Road(f)||El<CheckBox>("Junctions").IsChecked!=true))continue;
            for(int i=0;i<f.Count();i++){double d=(f.At(i)-p).Length;if(d<best){best=d;hit=f.At(i);}}
        }return hit;
    }
    bool OnPart(Shape f,P q){NearestSpan(f,part,World(q),out var h);return (Screen(h)-q).Length<=Math.Max(9,f.size*.5*zoom);}
    Shape Hit(P screen){
        var selected=Picked();
        if(selected.Length==1&&Road(selected[0])&&Enumerable.Range(0,selected[0].Count()).Any(i=>(Screen(selected[0].At(i))-screen).Length<9))return selected[0];
        Shape nearest=null;double bestRoad=double.MaxValue;
        var p=World(screen);double pad=15/zoom+3000;
        var near=MapNear(new Rect(new P(p.X-pad,p.Y-pad),new P(p.X+pad,p.Y+pad))).Where(Shown).ToArray();
        foreach(var r in near.Where(Road))for(int j=0;j<r.Count()-1;j++){
            NearestSpan(r,j,World(screen),out var hit);double dist=(Screen(hit)-screen).Length;
            if(dist<bestRoad&&dist<=Math.Max(7.5,r.size*.5*zoom)){nearest=r;bestRoad=dist;}
        }
        foreach(var r in near.Where(x=>rounded082.ContainsKey(x.id))){
            if(DisplayPath(r).StrokeContains(new Pen(Brushes.White,Math.Max(12,r.size*zoom)),screen))return r;
        }
        if(nearest!=null)return nearest;
        foreach(var f in near.OrderBy(f=>f.closed)){
            if(f.Count()<2)continue;
            var g=Outline(f,true);
            if(g.StrokeContains(new Pen(Brushes.White,15),screen)||f.closed&&g.FillContains(screen))return f;
        }return null;
    }
    void Press(P q,MouseButton button,bool ctrl,bool twice=false){
        detach082=Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);board.Focus();down=q;anchor=World(q);cursor=Snapped(anchor);
        if(button==MouseButton.Middle||mode=="Pan"){drag="pan";board.CaptureMouse();return;}
        if(levelOpen){Run(()=>LevelPress(button));return;}
        if(mode=="ZeroArea"||mode=="ZeroPoint"){
            if(button==MouseButton.Right)Tool("Select");else Run(()=>PickDatum(cursor));
            return;
        }
        if(button==MouseButton.Right){if(Drawing)Finish();else if(stagedPlan!=null)Fire("ApplyEdit");else SaveSelectedRoadSection();return;}
        if(mode=="CityGraphPlace"){cityGraphMove?.Invoke(anchor);return;}
        if(mode=="CityNode"){Run(()=>EditNetworkNode(anchor));return;}
        if(mode=="ParcelBuilding"){placeParcelBuilding?.Invoke(anchor);return;}
        if(mode=="PlaceAlong"){Run(()=>placeDevelopment?.Invoke(anchor));return;}
        if(mode=="DetectBlock"||mode=="FrontageRange"||!ctrl&&mode=="Select"){
            bool handled=false;Run(()=>handled=PressDevelopment(anchor,ctrl));if(handled)return;
        }
        if(mode=="Template"){Run(()=>Stamp082(cursor));return;}
        if(mode=="Select"&&!ctrl&&PickCheck(q))return;
        if(!ctrl&&RoadPress(q,twice))return;
        if(mode=="Select"&&GrabHandle(q))return;
        if(AtStart(q)){ClosePath();return;}
        if(mode=="Measure"){
            if(draft.Count==0)draft.Add(cursor);else{Report("Distance  "+((cursor-draft[0]).Length/100).ToString("N2")+" m");Tool("Select");}
            board.InvalidateVisual();return;
        }
        if(mode=="PickZ"){
            double elevation=ground?.Height(cursor)??double.NaN;
            if(double.IsNaN(elevation)){Report("Capture terrain and choose a valid point.");return;}
            El<TextBox>("LevelM").Text=LocalZ(elevation).ToString("0.##");Tool("Select");return;
        }
        if(mode=="Brush"){
            Run(()=>{StartStroke();previousDab=cursor;Dab(cursor);drag="brush";board.CaptureMouse();});return;
        }
        if(mode=="Adjust"){BeginZoneMove(q);return;}
        if(mode=="Zone"||mode=="Sculpt"){
            if(draft.Count==0||(draft.Last()-cursor).Length>=1)draft.Add(cursor);
            board.InvalidateVisual();return;
        }
        if(mode=="Arc"){
            if(draft.Count==0){draft.Add(cursor);Report("Choose end point. For 180° the chord is the diameter.");return;}
            var start=draft[0];draft.Clear();ArcPreview(start,cursor);return;
        }
        if(mode=="Section"){
            if(ground==null){Report("Capture terrain first.");return;}
            if(draft.Count==0){draft.Add(cursor);Report("Choose the other end of the section.");return;}
            var a=draft[0];draft.Clear();var sec=new Section();
            if(page=="Earthworks"&&view!="Prepared"){
                CompareSculptSection(a,cursor);
                Tool("Select");return;
            }
            try{
                var bed=proposalBed??Analyze();
                for(int j=0;j<=256;j++){
                    var pt=a+(cursor-a)*(j/256.0);int k=bed.Index(pt);
                    if(k<0||ground.baseZ[k]<-1e30)throw new Exception("Keep the section inside captured terrain.");
                    sec.pts.Add(new Sample{p=pt,raw=ground.baseZ[k],z=bed.mask[k]!=0?ground.baseZ[k]:bed.z[k]});
                }
                profile=sec;El<Border>("Profile").Visibility=Visibility.Visible;chart.InvalidateVisual();
                Report("Section preview · red original / blue prepared");
            }catch(Exception ex){Report(ex.Message);}
            return;
        }
        if(mode=="Split"){Split(cursor);return;}
        if(mode=="Line"||mode=="Curve"||mode=="Polygon"){
            if(draft.Count==0||(draft.Last()-cursor).Length>=1)draft.Add(cursor);
            board.InvalidateVisual();return;
        }
        if(stagedPlan!=null){Report("Apply or cancel the current preview.");return;}
        var f=Hit(q);
        if(part>=0&&(f==null||f.id!=partId||part+1>=f.Count()||!OnPart(f,q)))part=-1;
        if(mode=="Paint"){if(f!=null&&!f.locked){var x=f.Copy();x.layer=ink;if(x.closed)MarkManual(x);Commit(new[]{x});}return;}
        if(f==null){drag="box";board.CaptureMouse();return;}
        var set=doc.selected.ToList();
        if(ctrl){
            if(!set.Remove(f.id))set.Add(f.id);SelectPlan(set.ToArray());return;
        }
        if(!set.Contains(f.id)||set.Count>1&&RoadPage&&CurrentNode!=null){SelectPlan(new[]{f.id});return;}
        if(f.locked)return;
        if(roadChecking&&Road(f))Discard();
        vtx=-1;
        if(set.Count==1&&mode!="Move")for(int i=0;i<f.Count();i++)if((q-Screen(f.At(i))).Length<9)vtx=i;
        lastVertex=vtx;
        ghost=Picked().Where(t=>!t.locked).Select(t=>t.Copy()).ToArray();
        drag="move";board.CaptureMouse();
    }
    void Move(P q){
        if(drag=="pan"){offset+=q-down;down=q;}
        if(mode=="DetectBlock"&&drag==""){
            try{districtHover=DistrictPoint(World(q));}catch(Exception){districtHover=null;}
            board.InvalidateVisual();
        }
        cursor=Snapped(World(q));double z=ground==null?double.NaN:ground.Height(cursor);
        Label("Coordinates").Text=String.Format("X {0,8:0.00}   Y {1,8:0.00}   Z {2} m    |    {3}",cursor.X/100,cursor.Y/100,double.IsNaN(z)?"   —":LocalZ(z).ToString("0.00"),mode);
        guide=null;
        if(drag=="rotate"&&ghost!=null)TurnMove(q);
        if(drag=="handle"&&ghost!=null)MoveHandle(World(q));
        if(AtStart(q))cursor=draft[0];
        if(drag=="level")LevelDab(cursor);
        if(drag=="brush")Run(()=>Dab(cursor));
        if(drag=="zone"&&zoneDrag!=null){zoneDrag.points[3*zonePoint]=cursor.X;zoneDrag.points[3*zonePoint+1]=cursor.Y;}
        if(drag=="move"&&ghost!=null){
            foreach(var x in ghost){
                var original=doc.items.First(f=>f.id==x.id);
                Vector delta=Snapped(original.At(0)+(World(q)-anchor))-original.At(0);
                for(int i=0;i<x.Count();i++){
                    if(vtx>=0&&i!=vtx)continue;
                    if(vtx<0&&x.id==partId&&part>=0&&i!=part&&i!=part+1)continue;
                    var p=vtx>=0?cursor:original.At(i)+delta;
                    if(vtx>=0&&Road(x)&&ghost.Length==1){p=Slide(original,i,p,out bool attached);if(attached)guide=p;}
                    x.points[3*i]=p.X;x.points[3*i+1]=p.Y;
                    x.points[3*i+2]=ground==null?original.points[3*i+2]:ground.Height(p);
                }
            }
        }
        if(drag=="move"&&ghost?.Length==1&&Building(ghost[0])&&vtx<0)FaceSnap(ghost[0]);
        if(drag!=""||draft.Count>0||mode=="Brush"||levelOpen){
            board.InvalidateVisual();
            if(ghost==null||!ghost.Any(Road))model?.InvalidateVisual();
        }
    }
    void Release(P q){
        if(drag=="level"){Run(()=>{LevelDab(World(q));EndLevelBrush();});return;}
        if(drag=="rotate"&&ghost!=null){TurnMove(q);if(Math.Abs(turnDegrees)>.001)ReviewOrReflow(ghost);}
        
        if(drag=="handle"&&ghost!=null){
            MoveHandle(World(q));if(ghost[0].closed)MarkManual(ghost[0]);if(ghost.Any(Road))ReviewOrReflow(ghost);else Commit(ghost);
        }
        if(drag=="zone"&&zoneDrag!=null){Move(q);EndZoneMove();}
        if(drag=="move"&&ghost!=null&&(q-down).Length>2){Move(q);if(ghost.Length==1&&Building(ghost[0]))Place(ghost[0]);else ReviewOrReflow(ghost);}
        if(drag=="box"){
            var box=new Rect(down,q);
            SelectPlan(doc.items.Where(f=>Shown(f)&&box.Contains(Outline(f,true).Bounds)).Select(f=>f.id).ToArray());
        }
        detach082=false;guide=null;drag="";ghost=null;board.ReleaseMouseCapture();board.InvalidateVisual();
    }
    void DeleteSelected(){
        var a=Picked();if(a.Any(f=>f.locked)){Status("Selection contains a locked feature.");return;}
        Commit(new Shape[0],doc.selected);
    }
    void InitPlanner(){
        board=new Board{app=this,Focusable=true,ClipToBounds=true};
        El<Border>("Sheet").Child=board;InitRoads();InitCity();
        Action<bool> show=city=>{
            El<Grid>("Surfaces").Visibility=city?Visibility.Collapsed:Visibility.Visible;
            El<Grid>("Plan").Visibility=city?Visibility.Visible:Visibility.Collapsed;
            if(city)Cancel();else{planReview?.Cancel();Schedule();}
            if(city)board.Dispatcher.BeginInvoke(new Action(()=>{FitMap();board.Focus();UpdateInfo();}));
        };
        Btn("CityMode").Click+=(s,e)=>show(true);Btn("SurfaceMode").Click+=(s,e)=>show(false);
        board.SizeChanged+=(s,e)=>{if(e.PreviousSize.Width==0)FitMap();};
        Btn("Fit").Click+=(s,e)=>FitMap();Btn("Finish").Click+=(s,e)=>Finish();
        Btn("CancelDraw").Click+=(s,e)=>Mode("Select");
        Btn("SetSize").Click+=(s,e)=>{
            if(double.TryParse(El<TextBox>("Dimension").Text,out double d)&&d>=.01&&d<=100)Change(f=>f.size=d*100);
            else Status("Use 0.01 to 100 metres.");
        };
        foreach(string name in colors.Keys){
            var row=new DockPanel();
            var b=layers[name]=new CheckBox{IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
            b.Click+=(s,e)=>board.InvalidateVisual();row.Children.Add(b);
            var pick=new Button{Content=name,Background=ColorOf(name,55),Foreground=ColorOf(name),Padding=new Thickness(5,5,5,5)};
            pick.Click+=(s,e)=>{ink=name;b.IsChecked=true;Label("Ink").Text=ink;Label("Ink").Foreground=ColorOf(ink);board.InvalidateVisual();};
            row.Children.Add(pick);El<StackPanel>("Layers").Children.Add(row);
        }
        Label("Ink").Text=ink;Label("Ink").Foreground=ColorOf(ink);
        Action<string,string,Action> add=(panel,title,fn)=>{
            var b=new Button{Content=title,Padding=new Thickness(10,8,10,8)};
            b.Click+=(s,e)=>{try{fn();}catch(Exception ex){Status(ex.Message);}};
            El<WrapPanel>(panel).Children.Add(b);
        };
        foreach(string name in new[]{"Select","Pan","Line","Curve","Polygon","Paint","Split","Section","Arc"})add("Tools",name,()=>Mode(name));
        add("Ops","Merge",Merge);add("Ops","Lock / unlock",()=>Change(f=>f.locked=!f.locked,true));
        add("Ops","3D on/off",()=>Change(f=>{if(f.layer!="Parcel")f.visible=!f.visible;}));add("Ops","Delete",DeleteSelected);
        add("Ops","Undo",()=>History(-1));add("Ops","Redo",()=>History(1));
        add("Storage","Save",()=>{
            var d=new Microsoft.Win32.SaveFileDialog{Filter="Genesis plan|*.json",FileName="CityPlan.json"};
            if(d.ShowDialog(window)==true)SavePlan(d.FileName);
        });
        add("Storage","Load",()=>{
            var d=new Microsoft.Win32.OpenFileDialog{Filter="Genesis plan|*.json"};
            if(d.ShowDialog(window)==true)LoadPlan(d.FileName);
        });
        add("Storage","Recover",()=>LoadPlan(AutoFile));
        board.MouseWheel+=(s,e)=>{
            P q=e.GetPosition(board),p=World(q);zoom=Math.Max(.000001,Math.Min(10,zoom*(e.Delta>0?1.2:1/1.2)));
            offset=new P(q.X-p.X*zoom,q.Y-p.Y*zoom);UpdateMapLegend();board.InvalidateVisual();
        };
        board.MouseDown+=(s,e)=>Press(e.GetPosition(board),e.ChangedButton,Keyboard.Modifiers.HasFlag(ModifierKeys.Control),e.ClickCount==2);
        board.MouseDown+=(s,e)=>Bar();
        board.MouseMove+=(s,e)=>Move(e.GetPosition(board));
        board.MouseUp+=(s,e)=>Release(e.GetPosition(board));
        Btn("AcceptRoadMove").Click+=(s,e)=>{ApplyStage();board.Focus();};
        Btn("RejectRoadMove").Click+=(s,e)=>{Discard();board.Focus();};
        Btn("RoadCompare").Click+=(s,e)=>{
            roadBeforeView=!roadBeforeView;
            Btn("RoadCompare").Content=roadBeforeView?"Show after":"Show before";
            board.InvalidateVisual();model?.InvalidateVisual();board.Focus();
        };
        Btn("LocateRoadConflict").Click+=(s,e)=>{
            if(!roadMoveConflict.HasValue)return;
            offset+=new P(board.ActualWidth/2,board.ActualHeight/2)-Screen(roadMoveConflict.Value);
            board.InvalidateVisual();board.Focus();
        };
        board.KeyDown+=(s,e)=>{
            KeyTool(e);
            if(e.Key==Key.Escape){
                if(El<Border>("RoadMoveReview").Visibility==Visibility.Visible){Discard();e.Handled=true;return;}
                if(mode=="DetectBlock"||mode=="FrontageRange"||mode=="PlaceAlong"||mode=="CityGraphPlace"||mode=="ParcelBuilding"||mode=="CityNode"||drawDevelopment)CloseContext();
                else Mode("Select");
            }
            if(e.Key==Key.Enter){if(stagedPlan?.roadMove==true)ApplyStage();else Finish();}
            if(e.Key==Key.Back&&draft.Count>0){draft.RemoveAt(draft.Count-1);Bar();board.InvalidateVisual();}
            if(e.Key==Key.Delete&&!levelOpen&&mode!="Adjust"&&!Drawing)DeleteSelected();
            if(Keyboard.Modifiers==ModifierKeys.Control&&(e.Key==Key.Z||e.Key==Key.Y))History(e.Key==Key.Z?-1:1);
        };
        BindZones();
        Btn("Reconnect").Click+=(s,e)=>RepairEnds();
        Btn("ApplyProfile").Click+=(s,e)=>UpdateProfile();
        Btn("RoundHouse").Click+=(s,e)=>RoundHouse();
        Btn("UpdateArc").Click+=(s,e)=>UpdateArc();
        Mode("Select");show(false);InitDesktop();
    }
}


