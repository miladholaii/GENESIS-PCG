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
    static Brush Hue(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    string page="City Planning";
    bool worldPage,treeBusy;
    string lastTree="";
    Dictionary<string,Button> rail=new Dictionary<string,Button>();
    void Run(Action a){try{a();}catch(Exception ex){Report(ex.Message);}}
    void Fire(string n)=>Btn(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    void ActionIn(string container,string title)=>El<WrapPanel>(container).Children.OfType<Button>().First(b=>(string)b.Content==title).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    System.Windows.Controls.Primitives.Popup SettingsPopup=>El<System.Windows.Controls.Primitives.Popup>("SettingsPopup");
    void PanelAt(string name,Button anchor=null){
        var popup=SettingsPopup;
        anchor=anchor??El<StackPanel>("Shelf").Children.OfType<Button>().FirstOrDefault(b=>
            (string)b.ToolTip==(name=="ZeroAnchor"?"Zero":name=="CityAnchor"?"Generator":name=="ZoneAnchor"?"District":name=="TerrainAnchor"?"Settings":name=="EngineeringAnchor"?"Engineering":"Layers"));
        if(anchor==null&&name=="LayerAnchor")rail.TryGetValue("Layers",out anchor);
        popup.IsOpen=false;
        foreach(StackPanel panel in El<StackPanel>("SettingsPages").Children)
            panel.Visibility=panel.Name==name?Visibility.Visible:Visibility.Collapsed;
        popup.PlacementTarget=(UIElement)anchor??El<StackPanel>("MenuBar");
        popup.Placement=name=="LayerAnchor"?System.Windows.Controls.Primitives.PlacementMode.Right:System.Windows.Controls.Primitives.PlacementMode.Bottom;
        var body=El<ScrollViewer>("SettingsBody");
        body.MaxHeight=Math.Max(230,window.ActualHeight-190);
        body.ScrollToTop();
        popup.IsOpen=true;
    }
    void HidePanel()=>SettingsPopup.IsOpen=false;
    void Tool(string m){HidePanel();Mode(m);board.Focus();}
    void DrawLayer(string layer,string m){
        ink=layer;layers[layer].IsChecked=true;Label("Ink").Text=layer;Label("Ink").Foreground=ColorOf(layer);
        El<TextBox>("Dimension").Text=layer=="Street"?"8":layer=="Housing"?"6.2":layer=="Park"?"0.55":"4";
        Tool(m);
        if(layer=="Street"||layer=="Alley")OpenRoadDrawer(layer,false);
        else if(layer=="Housing"||layer=="Market"||layer=="Landmark")OpenBuildingDrawer();
    }
    void Zoom(double factor){
        var center=new P(board.ActualWidth*.5,board.ActualHeight*.5);
        var p=World(center);zoom=Math.Max(.0001,Math.Min(6,zoom*factor));offset+=center-Screen(p);UpdateMapLegend();board.InvalidateVisual();
    }
    Button Icon(string title,string path,Action act,bool small=false){
        var stack=new StackPanel();
        stack.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Hue("#EAF3EF"),StrokeThickness=1.6,Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round,StrokeEndLineCap=PenLineCap.Round,Width=21,Height=21,HorizontalAlignment=HorizontalAlignment.Center});
        if(!small)stack.Children.Add(new TextBlock{Text=title,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,5,0,0)});
        var b=new Button{Content=stack,Width=small?42:77,Height=small?39:55,Margin=new Thickness(1),Padding=new Thickness(2,small?9:6,2,2),Background=Brushes.Transparent,ToolTip=title};
        b.Click+=(s,e)=>Run(act);return b;
    }
    void HighlightWorkspace(string name){
        foreach(var b in El<StackPanel>("Tabs").Children.OfType<Button>())b.Tag=(string)b.Content==name?"Active":null;
    }
    void Workspace(string name){
        foreach(var k in new[]{"RoadBar082","Kit082"})El<WrapPanel>(k).Visibility=Visibility.Collapsed;
        CloseContext();
        part=-1;page=name;HidePanel();Tool("Select");var shelf=El<StackPanel>("Shelf");shelf.Children.Clear();
        HighlightWorkspace(page);
        El<StackPanel>("SculptBox").Visibility=name=="Earthworks"?Visibility.Visible:Visibility.Collapsed;
        UpdateRoadBatch();
        El<ScrollViewer>("Inspector").ScrollToTop();
        void Add(string t,string p,Action a)=>shelf.Children.Add(Icon(t,p,a));
        string land="M1 17L8 4 14 12 18 7 24 17Z M1 21H24",box="M1 6L12 1 23 6 12 12Z M1 6V18L12 24 23 18V6 M12 12V24",line="M1 18L18 1 M6 23L23 6 M6 17L10 13 M13 10L17 6",check="M1 10L8 17 23 1",ring="M12 2 A10 10 0 1 0 12.01 2Z M12 7 A5 5 0 1 0 12.01 7Z";
        if(name=="Earthworks"){
            Add("Level","M0 6H22 M2 13H20 M5 20H17",OpenLevel);
            Add("Ramp","M1 20L22 5 M12 5H22V15",()=>{El<ComboBox>("BrushType").SelectedIndex=1;Tool("Sculpt");});
            Add("Brush","M1 23Q1 13 9 14L19 1 23 5 11 16Q12 23 1 23Z",()=>Tool("Brush"));
            Add("Pick Z",ring,()=>Tool("PickZ"));
            Add("Zero","M1 12H23 M12 1V7 M12 17V23 M12 5A7 7 0 1 0 12.01 5Z",()=>PanelAt("ZeroAnchor"));
            Add("Smooth","M1 7Q6 1 12 7T23 7 M1 14Q6 10 12 14T23 14 M1 21H23",()=>{El<ComboBox>("BrushType").SelectedIndex=4;Tool("Brush");});
            Add("Settings","M1 4H23 M1 12H23 M1 20H23 M6 1V7 M18 9V15 M9 17V23",()=>PanelAt("TerrainAnchor"));
            Add("Engineering",box,()=>PanelAt("EngineeringAnchor"));
            Add("Grade","M1 20H23 M2 15L9 8H22 M2 5H9 M14 13L18 17 22 13 M18 17V10",()=>Fire("GradeNow"));
            Add("Apply",check,ApplySculpt);
        }else if(name=="Buildings"){
            foreach(var kind in new[]{"Housing","Market","Landmark","Park"})Add(kind,kind=="Park"?land:box,()=>DrawLayer(kind,"Polygon"));
            Add("Build on parcels",box,()=>OpenParcelBuilding(Picked()));
            Add("Curve","M1 21Q1 1 22 1 M1 4L5 1",ToggleCurve);
            Add("Round",ring,()=>Fire("RoundHouse"));Add("Merge",line,Merge);
        }else if(name=="Roads"){
            Add("Street",line,()=>DrawLayer("Street","Line"));Add("Alley",line,()=>DrawLayer("Alley","Line"));
            Add("Spline","M1 21C1 1 23 23 23 1",()=>DrawLayer("Street","Curve"));
            Add("Arc","M1 18A11 11 0 0 1 23 18",()=>Tool("Arc"));
            Add("Junction","M10 1H14V10H23V14H14V23H10V14H1V10H10Z",()=>{var kit=El<WrapPanel>("Kit082");kit.Visibility=kit.IsVisible?Visibility.Collapsed:Visibility.Visible;});
            Add("Connect","M1 10H23 M12 10V23 M1 6H23",()=>Fire("Reconnect"));
            Add("Profile",land,()=>Fire("ProfileBtn"));Add("Settings",box,()=>OpenRoadDrawer(ink,true));
            Add("Select block",ring,StartBlockSelection);

        }else{
            Add("Boundary","M1 1H22V22H1Z M5 5V18H18V5Z",()=>{El<ComboBox>("ZoneUse").SelectedIndex=0;Fire("ZoneDraw");});
            Add("District","M1 7L12 1 23 7 12 13Z M1 12L12 18 23 12 M1 17L12 23 23 17",()=>PanelAt("ZoneAnchor"));
            Add("Select block",ring,StartBlockSelection);
            Add("Street",line,()=>DrawLayer("Street","Line"));Add("Alley","M1 23L8 1H16L23 23 M12 1V8 M12 13V21",()=>DrawLayer("Alley","Line"));
            Add("Building",box,()=>DrawLayer("Housing","Polygon"));
            Add("Split","M2 1L20 21 M21 1L2 21 M4 15A4 4 0 1 0 4.1 15 M19 15A4 4 0 1 0 19.1 15",()=>Tool("Split"));
            Add("Merge","M1 1H15V8H23V23H8V15H1Z",Merge);
            Add("Generator","M1 4H23 M1 12H23 M1 20H23 M6 1V7 M18 9V15 M9 17V23",()=>PanelAt("CityAnchor"));
            Add("Network",line,OpenCityPreview);
            Add("Complete",line,CompleteAroundManual);Add("Preview","M4 1L22 12 4 23Z",()=>{HidePanel();Generate();});Add("Apply",check,()=>Fire("AcceptCity"));
        }
        ShelfSize();
    }
    void ShelfSize(){
        var shelf=El<StackPanel>("Shelf");if(shelf.Children.Count==0)return;
        var width=window.ActualWidth>0?window.ActualWidth:window.Width;
        
        foreach(Button b in shelf.Children)b.Width=Math.Max(68,Math.Min(101,(width-(width>=1290?310:30))/shelf.Children.Count));
    }
    void InitDesktop(){
        var shortcuts=El<StackPanel>("Shortcuts");
        void Quick(string title,string path,Action action){
            var b=new Button{Style=(Style)window.FindResource("Quick"),ToolTip=title,
                Content=new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Hue("#CFD3D3"),StrokeThickness=1.5,
                    Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round,Width=16,Height=16}};
            System.Windows.Automation.AutomationProperties.SetName(b,title);
            b.Click+=(sender,e)=>Run(action);
            shortcuts.Children.Add(b);
        }
        Quick("Save plan","M1 1H18L23 6V23H1Z M6 1V9H17V1 M6 23V14H18V23",()=>ActionIn("Storage","Save"));
        Quick("Undo","M10 1L2 9 10 17 M2 9H16Q24 9 22 22",()=>History(-1));
        Quick("Redo","M14 1L22 9 14 17 M22 9H8Q0 9 2 22",()=>History(1));
        InitHistoryMenu();
        window.SizeChanged+=(s,e)=>ShelfSize();
        var tabs=El<StackPanel>("Tabs");Btn("CityMode").Content="City Planning";
        foreach(var name in new[]{"Earthworks","Roads","Buildings"}){
            var t=new Button{Content=name};t.Click+=(s,e)=>{Fire("CityMode");Workspace(name);};
            tabs.Children.Insert(name=="Earthworks"?0:tabs.Children.Count-1,t);
        }
        foreach(Button tab in tabs.Children)tab.Style=(Style)window.FindResource("WorkspaceTab");
        Btn("SurfaceMode").Click+=(s,e)=>HighlightWorkspace("Surfaces");
        Btn("CityMode").Click+=(s,e)=>Workspace("City Planning");
        void Menu(string title,params (string,Action)[] rows){
            var b=new Button{Content=title,Padding=new Thickness(8,4,8,4),Background=Brushes.Transparent,Margin=new Thickness(1)};
            var m=new ContextMenu{PlacementTarget=b,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            foreach(var r in rows){var item=new MenuItem{Header=r.Item1};item.Click+=(s,e)=>Run(r.Item2);m.Items.Add(item);}
            b.Click+=(s,e)=>m.IsOpen=true;El<StackPanel>("MenuBar").Children.Add(b);
        }
        Menu("File",("Save plan",()=>ActionIn("Storage","Save")),("Load plan",()=>ActionIn("Storage","Load")),
            ("Import CityGraph GeoJSON",ImportCityGraph),("Recover",()=>ActionIn("Storage","Recover")),("Close Studio",window.Close));
        Menu("Edit",("Undo",()=>History(-1)),("Redo",()=>History(1)),("Merge footprints",Merge),("Delete selection",DeleteSelected));
        Menu("View",("Check plan",InspectPlan),("Next issue",()=>VisitCheck(focusIssue+1)),("Clear checks",ClearChecks),("Fit map",FitMap),("Elevation",()=>ViewAs("Height")),("Contours",()=>ViewAs("Contours")),("Terrain settings",()=>PanelAt("TerrainAnchor")),("Terrain engineering",()=>PanelAt("EngineeringAnchor")),("Map layers",()=>PanelAt("LayerAnchor")),("Automatic map detail",()=>{fullMapDetail=false;UpdateMapLegend();board.InvalidateVisual();}),("Always show full detail",()=>{fullMapDetail=true;UpdateMapLegend();board.InvalidateVisual();}),("3D preview",ExpandPreview));
        Menu("Create",("Street",()=>DrawLayer("Street","Line")),("Building",()=>DrawLayer("Housing","Polygon")),("District",()=>PanelAt("ZoneAnchor")));
        Menu("Modify",("Close spline",ClosePath),("Curve / linear",ToggleCurve),("Insert vertex",()=>Vertex(true)),("Remove vertex",()=>Vertex(false)));
        Menu("Generate",("Build on selected parcels",()=>OpenParcelBuilding(Picked())),("Iranian pattern catalogue",ShowPatternCatalogue),("City settings",()=>PanelAt("CityAnchor")),("Preview city",Generate),("Complete around my roads",CompleteAroundManual),("Apply city",()=>Fire("AcceptCity")),("Discard",ClearCity));
        Menu("Library",("Pattern catalogue",ShowPatternCatalogue),("Import pattern pack",ImportPatternPack));
        Menu("Window",("City planning",()=>Fire("CityMode")),("Surfaces",()=>Fire("SurfaceMode")),("Outliner  /  float or dock",()=>FloatDock("OutDock","Outliner")),("Details  /  float or dock",()=>FloatDock("InsDock","Details")),("Expand 3D",ExpandPreview));
        Menu("Help",("Drawing shortcuts",()=>MessageBox.Show(window,"V  Select     P  Pan     L  Line     C  Curve     M  Measure\nClick the first point to close. Enter finishes. Esc cancels.\nDrag an edge to move a building. Hold Alt to bypass snapping and merging.\nZero sets the local elevation reference in metres. Capture first, preview, then Apply terrain.","Genesis Studio 0.8.2")));
        void Add(string title,string path,Action extra=null){
            var b=Icon(title,path,extra??(()=>Tool(title)),true);rail[title]=b;El<StackPanel>("Rail").Children.Add(b);
        }
        Add("Select","M3 2L22 14 13 15 9 23Z");Add("Pan","M5 11V5Q7 2 9 5V10 2Q11 -1 13 2V10 4Q15 1 17 4V12 7Q19 4 21 7V17L17 23H8L1 14Q0 10 5 11Z");
        Add("Move","M1 12H23 M12 1V23 M8 5L12 1 16 5 M8 19L12 23 16 19 M5 8L1 12 5 16 M19 8L23 12 19 16");
        Add("Line","M4 18L18 4 M1 17H6V22H1Z M17 1H22V6H17Z");
        Add("Curve","M1 21C3 1 18 22 22 2 M2 12L8 1 M15 23L22 12 M9 9H14V14H9Z");
        Add("Polygon","M12 1L23 9 19 22H5L1 9Z");Add("Split","M2 1L20 21 M21 1L2 21 M4 15A4 4 0 1 0 4.1 15 M19 15A4 4 0 1 0 19.1 15");
        Add("Snap","M2 1V14A10 10 0 0 0 22 14V1H16V14A4 4 0 0 1 8 14V1Z M2 6H8 M16 6H22",()=>{var c=El<CheckBox>("Snap");c.IsChecked=c.IsChecked!=true;Bar();});
        Add("Measure","M1 17L17 1 23 7 7 23Z M5 13L9 17 M9 9L11 11 M13 5L17 9");
        Add("Layers","M1 7L12 1 23 7 12 13Z M1 12L12 18 23 12 M1 17L12 23 23 17",()=>PanelAt("LayerAnchor"));
        Add("Paint","M1 14L13 2 23 12 11 24Z M1 14H21 M8 1L16 9");
        Add("LevelPen","M3 16L16 3 21 8 8 21 2 22Z M13 6L18 11",()=>LevelMode("LevelPen"));
        Add("LevelBrush","M1 23Q1 13 9 14L19 1 23 5 11 16Q12 23 1 23Z",()=>LevelMode("LevelBrush"));
        Add("LevelErase","M2 14L14 2 23 11 12 22H9Z M7 9L16 18 M12 22H24",()=>LevelMode("LevelErase"));
        Add("LevelExpand","M9 2H2V9 M15 2H22V9 M2 15V22H9 M15 22H22V15 M7 7H17V17H7Z",()=>Fire("LevelExpand"));
        Add("LevelShrink","M2 9H9V2 M15 2V9H22 M2 15H9V22 M15 22V15H22",()=>Fire("LevelShrink"));
        foreach(var pair in rail.Where(r=>r.Key.StartsWith("Level"))){pair.Value.ToolTip=pair.Key.Substring(5);pair.Value.Visibility=Visibility.Collapsed;}
        void Wire(string id,Action a)=>Btn(id).Click+=(s,e)=>Run(a);
        Wire("RunAudit",InspectPlan);Wire("NextAudit",()=>VisitCheck(focusIssue+1));Wire("ClearAudit",ClearChecks);
        Wire("Rotate082",()=>{El<TextBox>("SpinValue").Text=El<TextBox>("Degrees082").Text;TransformSelection(true);});
        Wire("ApplyRadius082",Radius082);
        Wire("Stamp082",()=>{Mode("Template");Status("Click the centre of the new junction. Esc cancels.");});
        El<ComboBox>("Pivot082").SelectionChanged+=(a,b)=>board?.InvalidateVisual();
        Wire("Spin",()=>TransformSelection(true));Wire("Resize",()=>TransformSelection(false));
        InitTerrainTools();Wire("ZoomIn",()=>Zoom(1.3));Wire("ZoomOut",()=>Zoom(.77));Wire("FitView",FitMap);
        Wire("MapDraft",()=>SetMapDisplay(false));Wire("MapPresentation",()=>SetMapDisplay(true));
        Wire("ApplyRoadBatch",ApplyRoadBatch);Wire("OpenRoadSection",()=>OpenRoadDrawer(ink,true));
        Wire("ToggleModel",ToggleModelDock);
        Wire("CloseSpline",ClosePath);Wire("StopLine",()=>Tool("Select"));Wire("EndLine",Finish);
        Wire("CurveEdit",ToggleCurve);Wire("Reopen",ClosePath);Wire("InsertPoint",()=>Vertex(true));Wire("DropPoint",()=>Vertex(false));
        Wire("SelPage",()=>{worldPage=false;Details();});Wire("WorldPage",()=>{worldPage=true;Details();});
        El<TextBox>("SearchWorld").TextChanged+=(s,e)=>Tree(true);
        El<TreeView>("SceneTree").SelectedItemChanged+=(s,e)=>{
            if(treeBusy||!(e.NewValue is TreeViewItem row))return;
            if(row.Tag is Shape f){worldPage=false;var ids=Keyboard.Modifiers.HasFlag(ModifierKeys.Control)?doc.selected.Concat(new[]{f.id}).Distinct().ToArray():new[]{f.id};SelectPlan(ids);}
            if(row.Tag is int k){El<ComboBox>("ZoneList").SelectedIndex=k;Fire("ZoneEdit");}
        };
        InitLevel();InitModel();InitSculpt();Fire("CityMode");Workspace("Earthworks");SetMapDisplay(false);Bar();
    }
    void Tree(bool force=false){
        var tree=El<TreeView>("SceneTree");var q=El<TextBox>("SearchWorld").Text.Trim();
        var key=planMap+"|"+planRev+"|"+string.Join(",",doc.selected)+"|"+zones.Length+"|"+proposal.Length+"|"+terrainId;
        if(!force&&key==lastTree)return;
        treeBusy=true;lastTree=key;
        var expanded=tree.Items.OfType<TreeViewItem>().Where(x=>x.IsExpanded).Select(x=>x.Name).ToArray();
        tree.Items.Clear();Label("ObjectCount").Text=doc.items.Length+" objects";
        bool Match(string t)=>t.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
        TreeViewItem Group(string n,int count){
            var row=new TreeViewItem{Name=n,Header=n+"    "+count,IsExpanded=expanded.Contains(n)||q!=""||n=="Districts",FontWeight=FontWeights.SemiBold};
            tree.Items.Add(row);return row;
        }
        var world=Group("World",doc.items.Length);
        if(ground!=null)world.Items.Add(new TreeViewItem{Header="Landscape   "+(ground.dx/100).ToString("0")+" × "+(ground.dy/100).ToString("0")+" m"});
        if(proposal.Length>0)world.Items.Add(new TreeViewItem{Header="Preview   "+proposal.Length+" objects"});
        world.IsExpanded=true;
        var zoneRoot=Group("Districts",zones.Length);
        for(int i=0;i<zones.Length;i++){
            int t=Array.IndexOf(Uses,zones[i].meta);
            if(Match(ZoneNames[t]))zoneRoot.Items.Add(new TreeViewItem{Header="■   "+ZoneNames[t],Foreground=Hue(ZoneColors[t]),Tag=i});
        }
        var selected=new HashSet<string>(doc.selected);
        string SourceId(Shape f)=>f.meta!=null&&f.meta.Contains("\"rules\":\"CityGraph\"")?Links(f).cityGraphId:null;
        var matching=q==""?doc.items:doc.items.Where(f=>Match(f.layer+" "+f.id+" "+SourceId(f)+(IsVilla(f)?" Luxury":"")));
        foreach(var group in matching.GroupBy(f=>f.layer)){
            var features=group.OrderByDescending(f=>selected.Contains(f.id)).ToArray();
            var root=Group(group.Key,features.Length);
            int displayed=0;
            TreeViewItem Row(Shape f){
                var name=(f.locked?"◆  ":"▪  ")+(IsVilla(f)?"Luxury":f.layer)+"  "+(SourceId(f)??f.id.Substring(0,7));
                var item=new TreeViewItem{Tag=f,Foreground=ColorOf(f.layer)};
                var line=new StackPanel{Orientation=Orientation.Horizontal};
                var eye=new CheckBox{IsChecked=f.visible,ToolTip="Show in Unreal",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
                eye.Click+=(s,e)=>{e.Handled=true;if(f.locked){eye.IsChecked=f.visible;Report("Unlock first.");return;}var copy=f.Copy();copy.visible=eye.IsChecked==true;Commit(new[]{copy});};
                if(f.layer!="Parcel")line.Children.Add(eye);
                line.Children.Add(new TextBlock{Text=name,Foreground=ColorOf(f.layer)});
                item.Header=line;return item;
            }
            void LoadPage(){
                if(displayed==0)root.Items.Clear();
                int end=Math.Min(displayed+200,features.Length);
                for(;displayed<end;displayed++){
                    var item=Row(features[displayed]);root.Items.Add(item);
                    if(features[displayed].id==doc.selected.FirstOrDefault()){item.IsSelected=true;item.BringIntoView();}
                }
                if(displayed==features.Length)return;
                var more=new Button{Content="Show more",Padding=new Thickness(6,2,6,2),HorizontalAlignment=HorizontalAlignment.Left};
                var tail=new TreeViewItem{Header=more};
                more.Click+=(s,e)=>{root.Items.Remove(tail);LoadPage();};
                root.Items.Add(tail);
            }
            if(root.IsExpanded||features.Any(f=>selected.Contains(f.id))){
                root.IsExpanded=true;LoadPage();
            }else{
                root.Items.Add(new TreeViewItem());
                root.Expanded+=(s,e)=>{if(e.OriginalSource==root&&displayed==0)LoadPage();};
            }
        }
        treeBusy=false;
    }
    void Details(){
        var a=Picked();var f=a.FirstOrDefault();
        if(worldPage||f==null)Label("Metrics").Text=planMap+"\n"+doc.items.Count(Road)+" roads     "+doc.items.Count(Building)+" buildings     "+zones.Length+" zones\n"+Label("TerrainInfo").Text;
        else{
            var g=Outline(f,false);double len=0;var r=Ring(f);
            for(int i=1;i<r.Length+(f.closed?1:0);i++)len+=(r[i%r.Length]-r[i-1]).Length;
            Label("Metrics").Text=(IsVilla(f)?"Luxury":f.layer)+"   /   "+(f.curve?"Curve":"Linear")+"   ·   "+f.Count()+" points\n"+(f.closed?(g.GetArea()/10000).ToString("N1")+" m²   ·   ":"")+(len/100).ToString("N1")+" m "+(f.curve?"chords":f.closed?"perimeter":"length")+"\n"+(g.Bounds.Width/100).ToString("0.#")+" × "+(g.Bounds.Height/100).ToString("0.#")+" m";
            var data=Links(f);
            if(data.cityGraphId!=null)Label("Metrics").Text+="\nCityGraph  "+data.cityGraphId+
                (String.IsNullOrEmpty(data.cityGraphFrontage)?"":"   ·   fronting "+data.cityGraphFrontage);
        }
        Btn("SelPage").Background=!worldPage?Hue("#285F4E"):Brushes.Transparent;Btn("WorldPage").Background=worldPage?Hue("#285F4E"):Brushes.Transparent;
        UpdateRoadBatch();
    }
    void Bar(){
        foreach(var pair in rail)pair.Value.Background=pair.Key==mode?Hue("#18634E"):pair.Key=="Snap"&&El<CheckBox>("Snap").IsChecked==true?Hue("#294A41"):Brushes.Transparent;
        El<Border>("DrawBar").Visibility=draft.Count>0?Visibility.Visible:Visibility.Collapsed;
        Label("PointCount").Text=mode+"   ·   "+draft.Count+" points";
        Btn("CloseSpline").Content="Close spline";
        Btn("CloseSpline").IsEnabled=Drawing&&draft.Count>=3;
        UpdateMapLegend();
        model?.InvalidateVisual();
    }

    readonly Dictionary<string,Window> panels=new Dictionary<string,Window>();
    GridLength modelDockHeight;
    void ToggleModelDock(){
        var border=El<Border>("ModelView");
        var row=((Grid)((DockPanel)border.Parent).Parent).RowDefinitions[4];
        bool show=border.Visibility!=Visibility.Visible;
        if(!show)modelDockHeight=row.Height;
        row.MinHeight=show?100:32;
        row.Height=show?modelDockHeight:GridLength.Auto;
        border.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        Btn("ToggleModel").Content=show?"Hide":"Show";
        Btn("ExpandModel").Visibility=Btn("ResetModel").Visibility=border.Visibility;
    }
    void FloatDock(string name,string title){
        if(panels.TryGetValue(name,out var old)){old.Close();return;}
        var pane=El<DockPanel>(name);var parent=(Grid)pane.Parent;int index=Grid.GetRow(pane);
        var row=parent.RowDefinitions[index];var height=row.Height;double min=row.MinHeight;
        parent.Children.Remove(pane);row.MinHeight=0;row.Height=new GridLength(0);
        var panel=new Window{Owner=window,Title="Genesis Studio   /   "+title,Background=Hue("#1C2324"),Foreground=Brushes.White,Content=pane,Width=370,Height=600,MinWidth=280,MinHeight=180};
        foreach(var k in window.Resources.Keys)panel.Resources[k]=window.Resources[k];
        panels.Add(name,panel);
        panel.Closed+=(s,e)=>{panel.Content=null;parent.Children.Add(pane);row.MinHeight=min;row.Height=height;panels.Remove(name);};
        panel.Show();
    }
    void TransformSelection(bool rotate){
        var items=Picked().Select(x=>x.Copy()).ToArray();
        if(items.Length!=1||items[0].locked)throw new Exception("Select one editable element.");
        var f=items[0];var pivot=Pivot082(f);
        double angle=rotate?Setting("SpinValue",-360,360)*Math.PI/180:0;
        double scale=rotate?1:Setting("ResizeValue",.01,100);
        f=items[0]=Turn(f,pivot,angle,scale);if(Building(f))Place(f);else Reflow(items);
    }
}
