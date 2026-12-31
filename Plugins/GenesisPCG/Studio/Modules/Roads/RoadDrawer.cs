using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

partial class Studio {
    class RoadSection {
        public string preset="Local street", drain="None", curb="Raised", surface="Asphalt";
        public double width=5.5, left=1.5, right=1.5, median, gutter=.32;
        public bool curbL=true,curbR=true,plantL,plantR;
        public string bedL="Rectangle",bedR="Rectangle";
        public string roadMaterial,curbMaterial,walkMaterial;
    }

    static readonly string[] RoadPresets={"Boulevard","Main street","Local street","Residential alley",
        "Narrow alley","Suburban street","Two-way road","Rural / dirt road"};
    RoadSection streetSection=new RoadSection(), alleySection=Preset(3);
    Border RoadSettingsDock=>El<Border>("RoadSettingsDock");
    string drawerRoadId;
    RoadSection inspectedSection;
    bool roadSettingsOpen;
    void CloseContext(){
        CloseCityGraphPreview();
        ClearParcelBuild();
        CloseCityPreview();
        if(mode=="DetectBlock"||mode=="FrontageRange"||mode=="PlaceAlong"||drawDevelopment)Mode("Select");
        ClearFrontage();RoadSettingsDock.Visibility=Visibility.Collapsed;roadSettingsOpen=false;drawerRoadId=null;inspectedSection=null;
    }
    static RoadSection Preset(int i) {
        var p=new RoadSection{preset=RoadPresets[i]};
        switch(i){
            case 0:p.width=11;p.left=p.right=3.25;p.median=1.6;p.drain="Buried";break;
            case 1:p.width=8;p.left=p.right=3.25;p.drain="Both sides";break;
            case 3:p.width=4.5;p.left=p.right=1.5;p.drain="Right";break;
            case 4:p.width=3;p.left=p.right=0;p.curbL=p.curbR=false;p.drain="Center";break;
            case 5:p.width=6.5;p.right=0;p.curbR=false;p.drain="Right";break;
            case 6:p.width=7;p.left=p.right=0;p.curbL=p.curbR=false;break;
            case 7:p.width=4;p.left=p.right=0;p.curbL=p.curbR=false;p.surface="Gravel";p.drain="Both sides";break;
        }
        return p;
    }
    RoadSection DraftSection(string layer)=>layer=="Alley"?alleySection:streetSection;
    void StoreSection(string layer,RoadSection section){if(layer=="Alley")alleySection=section;else streetSection=section;}
    void ApplyDraftRoad(Shape f){
        var m=Links(f);
        m.source="Manual";m.manual=true;
        ApplyRoadSection(f,DraftSection(f.layer),m);
    }
    void ApplyRoadSection(Shape f,RoadSection section,LinkData m){
        m.section=section;m.sectionVersion=2;
        m.walkL=section.left*100;m.walkR=section.right*100;
        m.divide=section.median>0;m.median=section.median*100;
        f.size=section.width*100;f.meta=codec.Serialize(m);
    }

    void CompleteAroundManual(){
        if(!doc.items.Any(Road)){Status("Draw a main street before completing the surrounding city.");return;}
        Generate();
    }

    StackPanel ContextBody(string title) {
        var body=new StackPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,8)};
        var close=new Button{Content="×",Padding=new Thickness(8,2,8,2)};
        DockPanel.SetDock(close,Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=16});
        body.Children.Add(header);
        ((ContentControl)RoadSettingsDock.Child).Content=body;
        close.Click+=(s,e)=>{CloseContext();board.Focus();};
        return body;
    }
    void ShowContext(){RoadSettingsDock.Visibility=Visibility.Visible;}
    void OpenBuildingDrawer(){
        roadSettingsOpen=false;drawerRoadId=null;inspectedSection=null;
        var body=ContextBody("Building  ·  next footprint");
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(new TextBlock{Text="Height (m)   ",Margin=new Thickness(0,5,0,0)});
        var value=new TextBox{Text=El<TextBox>("Dimension").Text,Width=75};
        value.TextChanged+=(s,e)=>{if(double.TryParse(value.Text,out var h)&&h>=1&&h<=100)El<TextBox>("Dimension").Text=value.Text;};
        row.Children.Add(value);body.Children.Add(row);ShowContext();
    }
    void OpenRoadDrawer(string layer,bool useSelection){
        var picked=useSelection?Picked():new Shape[0];
        var target=picked.Length==1&&RoadLayer(picked[0])?picked[0]:null;
        if(target!=null)layer=target.layer;
        if(layer!="Alley")layer="Street";
        var section=codec.Deserialize<RoadSection>(codec.Serialize(target==null?DraftSection(layer):SectionOf(target)));
        roadSettingsOpen=true;drawerRoadId=target?.id;inspectedSection=target==null?null:section;
        var body=ContextBody((layer=="Alley"?"Alley":"Street")+"  ·  "+(target==null?"next path":"selected path"));
        var columns=new Grid();body.Children.Add(columns);
        foreach(var width in new[]{2d,1d,.72})columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width,GridUnitType.Star)});
        StackPanel Column(int index){
            var panel=new StackPanel{Margin=new Thickness(3,0,9,0)};Grid.SetColumn(panel,index);columns.Children.Add(panel);return panel;
        }
        var sectionPanel=Column(0);
        Dictionary<string,RoadSection> custom;
        try{custom=CustomRoadSections();}catch(Exception ex){Report("Cannot read road presets. "+ex.Message);custom=new Dictionary<string,RoadSection>();}
        var presetRow=new WrapPanel();
        var preset=new ComboBox{ItemsSource=RoadPresets.Concat(custom.Keys).ToArray(),SelectedItem=section.preset,Width=155,Margin=new Thickness(0,0,6,0)};
        var presetName=new TextBox{Width=112,ToolTip="Name for the custom section"};
        var savePreset=new Button{Content="Save preset",Padding=new Thickness(6,4,6,4)};
        presetRow.Children.Add(preset);presetRow.Children.Add(presetName);presetRow.Children.Add(savePreset);
        sectionPanel.Children.Add(presetRow);
        savePreset.Click+=(s,e)=>Run(()=>{
            SaveRoadPreset(presetName.Text,section);
            custom=CustomRoadSections();preset.ItemsSource=RoadPresets.Concat(custom.Keys).ToArray();
            preset.SelectedItem=presetName.Text.Trim();
            Status("Saved road preset "+presetName.Text.Trim()+".");
        });
        var controls=new StackPanel();sectionPanel.Children.Add(controls);
        var materials=Column(1);var actions=Column(2);
        var diagram=new SectionDrawing{Height=95,Section=section};
        materials.Children.Add(diagram);
        var inputs=new StackPanel();materials.Children.Add(inputs);
        var ops=new WrapPanel();body.Children.Add(ops);
        void Action(string title,Action command){
            var b=new Button{Content=title,Margin=new Thickness(3)};
            b.Click+=(s,e)=>Run(command);ops.Children.Add(b);
        }
        void Changed(){
            if(target==null)StoreSection(layer,section);else inspectedSection=section;
            diagram.Section=section;diagram.InvalidateVisual();
        }
        void Rebuild(){
            controls.Children.Clear();
            var row=new WrapPanel();controls.Children.Add(row);
            void Value(string title,double number,double min,double max,Action<double> change){
                var group=new StackPanel{Margin=new Thickness(3)};
                group.Children.Add(new TextBlock{Text=title});
                var x=new TextBox{Text=number.ToString("0.##"),Width=54,Padding=new Thickness(3,1,3,1)};
                x.TextChanged+=(s,e)=>{if(double.TryParse(x.Text,out var n)&&n>=min&&n<=max){change(n);Changed();}};
                group.Children.Add(x);row.Children.Add(group);
            }
            void Toggle(string name,bool value,Action<bool> apply){
                var box=new CheckBox{Content=name,IsChecked=value,Margin=new Thickness(4,3,4,2)};
                box.Checked+=(s,e)=>{apply(true);Changed();};box.Unchecked+=(s,e)=>{apply(false);Changed();};
                row.Children.Add(box);
            }
            void Choice(string[] options,string active,Action<string> apply){
                var b=new ComboBox{ItemsSource=options,SelectedItem=active,Margin=new Thickness(3),MinWidth=82};
                b.SelectionChanged+=(s,e)=>{if(b.SelectedItem is string option){apply(option);Changed();}};row.Children.Add(b);
            }
            Value("Road width",section.width,2,40,n=>section.width=n);
            Value("L walk",section.left,0,8,n=>section.left=n);
            Value("R walk",section.right,0,8,n=>section.right=n);
            Value("Median",section.median,0,12,n=>section.median=n);
            Value("Gutter",section.gutter,.15,1.5,n=>section.gutter=n);
            row=new WrapPanel();controls.Children.Add(row);
            Toggle("L curb",section.curbL,b=>section.curbL=b);
            Toggle("R curb",section.curbR,b=>section.curbR=b);
            Toggle("L planting",section.plantL,b=>section.plantL=b);
            Choice(new[]{"Rectangle","Tapered","Continuous"},section.bedL,n=>section.bedL=n);
            Toggle("R planting",section.plantR,b=>section.plantR=b);
            Choice(new[]{"Rectangle","Tapered","Continuous"},section.bedR,n=>section.bedR=n);
            row=new WrapPanel();controls.Children.Add(row);
            row.Children.Add(new TextBlock{Text="Buried drain position",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4)});
            Choice(new[]{"None","Center","Left","Right","Both sides","Buried"},section.drain,n=>section.drain=n);
            Choice(new[]{"Raised","Low","Chamfered"},section.curb,n=>section.curb=n);
            Choice(new[]{"Asphalt","Gravel","Paving"},section.surface,n=>section.surface=n);
            inputs.Children.Clear();
            void Material(string title,string path,Action<string> assign){
                var line=new DockPanel{Margin=new Thickness(0,1,0,1)};
                line.Children.Add(new TextBlock{Text=title,Width=79,VerticalAlignment=VerticalAlignment.Center});
                var value=new TextBox{Text=path??"",Padding=new Thickness(3,1,3,1),ToolTip="Paste the Unreal material reference. Empty uses the Genesis default."};
                value.TextChanged+=(s,e)=>{assign(MaterialPath(value.Text));Changed();};
                line.Children.Add(value);inputs.Children.Add(line);
            }
            Material("Road surface",section.roadMaterial,value=>section.roadMaterial=value);
            Material("Curb",section.curbMaterial,value=>section.curbMaterial=value);
            Material("Sidewalk",section.walkMaterial,value=>section.walkMaterial=value);
        }
        preset.SelectionChanged+=(s,e)=>{if(preset.SelectedItem is string name){
            var replacement=custom.TryGetValue(name,out var saved)?codec.Deserialize<RoadSection>(codec.Serialize(saved)):Preset(preset.SelectedIndex);
            if(!custom.ContainsKey(name)){
                replacement.roadMaterial=section.roadMaterial;replacement.curbMaterial=section.curbMaterial;replacement.walkMaterial=section.walkMaterial;
            }
            section=replacement;Rebuild();Changed();
        }};
        Action("Swap sides",()=>{
            double left=section.left;section.left=section.right;section.right=left;
            bool curb=section.curbL;section.curbL=section.curbR;section.curbR=curb;
            bool plant=section.plantL;section.plantL=section.plantR;section.plantR=plant;
            string bed=section.bedL;section.bedL=section.bedR;section.bedR=bed;
            if(section.drain=="Left")section.drain="Right";else if(section.drain=="Right")section.drain="Left";
            Rebuild();Changed();
        });
        var pivotSource=El<ComboBox>("Pivot082");
        var pivot=new ComboBox{ItemsSource=pivotSource.Items.OfType<ComboBoxItem>().Select(item=>item.Content).ToArray(),
            SelectedIndex=pivotSource.SelectedIndex,Width=110,Margin=new Thickness(3)};
        pivot.SelectionChanged+=(s,e)=>pivotSource.SelectedIndex=pivot.SelectedIndex;
        var angle=new TextBox{Text=El<TextBox>("Degrees082").Text,Width=52,Margin=new Thickness(3)};
        ops.Children.Add(pivot);ops.Children.Add(angle);
        Action("Rotate °",()=>{El<TextBox>("Degrees082").Text=angle.Text;Fire("Rotate082");});
        Action("Snap",()=>{var b=El<CheckBox>("Snap");b.IsChecked=b.IsChecked!=true;Bar();});
        if(target!=null){
            actions.Children.Add(new TextBlock{Text="Select a side of the road to build.",TextWrapping=TextWrapping.Wrap});
            foreach(var side in new[]{-1,1}){
                var button=new Button{Content=side<0?"Left frontage":"Right frontage",Padding=new Thickness(6,4,6,4)};
                button.Click+=(s,e)=>SelectFrontage(target.id,side);actions.Children.Add(button);
            }
            var save=new Button{Content="Save road settings",Padding=new Thickness(6,4,6,4)};
            save.Click+=(s,e)=>SaveSelectedRoadSection();actions.Children.Add(save);
        }else actions.Children.Add(new TextBlock{Text="Right-click on the map to finish the path.",TextWrapping=TextWrapping.Wrap});
        Rebuild();Changed();ShowContext();
    }

    static string MaterialPath(string value){
        value=value.Trim();
        int quote=value.IndexOf('\'');
        return quote>=0&&value.EndsWith("'")?value.Substring(quote+1,value.Length-quote-2):value;
    }

    bool SaveSelectedRoadSection(){
        if(!roadSettingsOpen||drawerRoadId==null||inspectedSection==null)return false;
        var current=doc.items.FirstOrDefault(x=>x.id==drawerRoadId);
        if(current==null||current.locked){Status("Select an unlocked road.");return true;}
        if(inspectedSection.median>=inspectedSection.width-1){Status("Leave at least 1 m of road outside the median.");return true;}
        var copy=current.Copy();ApplyRoadSection(copy,inspectedSection,Links(copy));
        if(current.meta!=copy.meta||current.size!=copy.size)Commit(new[]{copy},action:"Change road section");
        return true;
    }

    sealed class SectionDrawing:FrameworkElement {
        public RoadSection Section;
        public bool Compact;
        protected override void OnRender(DrawingContext dc){
            var p=Section;if(p==null)return;
            var w=ActualWidth;
            var asphalt=Hue(p.surface=="Gravel"?"#A38E73":p.surface=="Paving"?"#A7A4A0":"#4D5C66");
            var walk=Hue("#B9B0A0");var curb=Hue("#DDD2BF");
            var grate=Hue("#82919A");var soil=Hue("#74835B");
            void Label(string s,double x,double y){
                dc.DrawText(new FormattedText(s,System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,new Typeface("Segoe UI"),12,Hue("#D4E1DD"),
                    VisualTreeHelper.GetDpi(this).PixelsPerDip),new Point(x,y));
            }
            if(!Compact){Label("Section",10,5);Label("2 m preview",w*.54,5);}
            double span=p.width+p.left+p.right+.5;
            double scale=Math.Min(32,(w*(Compact?.91:.41))/span);
            for(int view=0;view<(Compact?1:2);view++){
                double x=w*(Compact?.5:view==0?.24:.69),y=Compact?24:view==0?61:66,dx=view==0?0:30,dy=view==0?0:-24;
                void Band(double a,double b,double elevation,Brush color){
                    if(b<=a)return;
                    a=x+a*scale;b=x+b*scale;double yy=y-elevation;
                    if(view==0){dc.DrawRectangle(color,null,new Rect(a,yy,b-a,7));return;}
                    var g=new StreamGeometry();
                    using(var z=g.Open()){z.BeginFigure(new Point(a,yy),true,true);z.LineTo(new Point(b,yy),true,false);
                        z.LineTo(new Point(b+dx,yy+dy),true,false);z.LineTo(new Point(a+dx,yy+dy),true,false);}
                    dc.DrawGeometry(color,new Pen(Hue("#40504E"),.7),g);
                }
                double h=p.width/2,m=p.median/2;
                Band(-h,h,0,asphalt);
                if(m>0)Band(-m,m,9,soil);
                if(p.drain=="Center"&&m==0)Band(-p.gutter/2,p.gutter/2,0,grate);
                if(p.drain=="Left"||p.drain=="Both sides"||p.drain=="Buried")Band(-h,-h+p.gutter,0,grate);
                if(p.drain=="Right"||p.drain=="Both sides"||p.drain=="Buried")Band(h-p.gutter,h,0,grate);
                double l=h+(p.curbL?.15:0),r=h+(p.curbR?.15:0);
                if(p.curbL)Band(-l,-h,7,curb);
                if(p.curbR)Band(h,r,7,curb);
                Band(-l-p.left,-l,p.curbL?7:0,walk);
                Band(r,r+p.right,p.curbR?7:0,walk);
                if(p.plantL&&p.left>=1.15)Band(-l-p.left+.12,-l-p.left+.72,p.curbL?8:1,soil);
                if(p.plantR&&p.right>=1.15)Band(r+p.right-.72,r+p.right-.12,p.curbR?8:1,soil);
            }
            if(!Compact)Label("L     ← direction of travel     R",10,77);
        }
    }
}
