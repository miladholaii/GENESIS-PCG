using System;
using System.IO;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Globalization;
partial class Studio {
    void Group(string text){
        Fields.Children.Add(new TextBlock{Text=text,Margin=new Thickness(0,16,0,9),Foreground=new SolidColorBrush(Color.FromRgb(124,219,192)),FontWeight=FontWeights.SemiBold,FontSize=12});
    }
    void Number(string key,string label,double low,double high,bool integer=false){
        double start=Convert.ToDouble(values[key]);
        var line=new Grid{Margin=new Thickness(0,5,0,5)};
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(135)});
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(88)});
        line.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        var box=new TextBox{Name=key,Text=start.ToString("0.###"),HorizontalContentAlignment=HorizontalAlignment.Right};
        var bar=new Slider{Minimum=Math.Min(start,low),Maximum=Math.Max(start,high),Value=start,Margin=new Thickness(3,0,13,0),VerticalAlignment=VerticalAlignment.Center,SmallChange=integer?1:.01,TickFrequency=integer?1:.01,IsSnapToTickEnabled=true};
        Grid.SetColumn(bar,1);Grid.SetColumn(box,2);
        line.Children.Add(bar);line.Children.Add(box);Fields.Children.Add(line);
        Action save=()=>{
            if(updating||pending!=""||!box.IsLoaded)return;
            if(!double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||double.IsNaN(n)||double.IsInfinity(n)){
                box.Text=start.ToString("0.###");return;
            }
            n=Math.Round(n,integer?0:3);
            if(Math.Abs(n-start)>.0005)Edit(key,n);
        };
        bar.ValueChanged+=(s,e)=>box.Text=bar.Value.ToString(integer?"0":"0.###");
        bar.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler((s,e)=>save()),true);
        bar.KeyUp+=(s,e)=>save();
        box.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;save();}};
        box.LostKeyboardFocus+=(s,e)=>save();
    }
    void Toggle(string key,string label){
        var box=new CheckBox{Content=label,IsChecked=(bool)values[key]};
        box.Click+=(s,e)=>Edit(key,box.IsChecked==true);
        Fields.Children.Add(box);
    }
    static string Guess(string file){
        string n=Path.GetFileNameWithoutExtension(file).ToLowerInvariant().Replace(" ","").Replace("-","_");
        var parts=n.Split('_');
        if(parts.Contains("orm")||parts.Contains("arm")||n.Contains("packed")||n.Contains("roughnessmetallic"))return null;
        if(n.Contains("normalgl")||n.Contains("nor_gl")||parts.Contains("gl"))return null;
        if(n.Contains("normal")||parts.Contains("nor")||parts.Contains("n"))return "NormalMap";
        if(n.Contains("rough")||parts.Contains("r"))return "RoughMap";
        if(n.Contains("occlusion")||parts.Contains("ao"))return "OcclusionMap";
        if(n.Contains("height")||n.Contains("metal")||n.Contains("disp")||n.Contains("mask"))return null;
        if(n.Contains("mortar")||n.Contains("grout"))return "Mortar";
        if(n.Contains("cement"))return "Cement";
        if(n.Contains("soil")||n.Contains("dirt"))return "Soil";
        if(n.Contains("basecolor")||n.Contains("albedo")||n.Contains("diff")||n.Contains("color")||parts.Contains("col")||parts.Contains("bc"))return "Stone";
        return null;
    }
    Button importButton;
    D staged;
    void Stage(string[] paths){
        staged=new D();importButton.Visibility=Visibility.Collapsed;
        try{
            int skipped=0;
            foreach(string path in paths){
                foreach(string file in Directory.Exists(path)?Directory.EnumerateFiles(path):new[]{path}){
                    string slot=Guess(file);
                    if(slot==null||!new[]{".jpg",".jpeg",".tga",".png"}.Contains(Path.GetExtension(file).ToLowerInvariant())){skipped++;continue;}
                    if(staged.ContainsKey(slot)){Status("Multiple files for "+slot+". Drop one set or select individual files.");staged.Clear();return;}
                    staged[slot]=file;
                }
            }
            if(staged.Count==0){Status("No recognized texture names. Use File for individual maps.");return;}
            importButton.Content=new TextBlock{Text="Import selected maps   •   "+skipped+" skipped\n"+String.Join("\n",staged.Select(x=>x.Key+"    ←    "+Path.GetFileName((string)x.Value))),TextWrapping=TextWrapping.Wrap};
            importButton.Visibility=Visibility.Visible;Status("Review the mapping and click Import selected maps to confirm.");
        }catch(Exception e){staged.Clear();Status(e.Message);}
    }
    void Textures(){
        var drop=new Border{Background=new SolidColorBrush(Color.FromRgb(32,68,65)),CornerRadius=new CornerRadius(6),Padding=new Thickness(12),Margin=new Thickness(0,8,6,6),AllowDrop=true};
        drop.Child=new TextBlock{Text="Drop a texture folder or images here\nBase Color  /  Normal DX  /  Roughness  /  AO",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White};
        drop.DragOver+=(sender,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        drop.Drop+=(sender,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] files)Stage(files);e.Handled=true;};
        Fields.Children.Add(drop);
        importButton=new Button{Visibility=Visibility.Collapsed};
        importButton.Click+=(sender,e)=>{if(staged!=null&&staged.Count>0)Send("import",staged);};
        Fields.Children.Add(importButton);
        Fields.Children.Add(new TextBlock{Text="File opens a local image. Use UE assigns one Texture2D selected in the Content Browser.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,6),Foreground=Brushes.LightSteelBlue});
        string[] titles={"Stone • surface","Mortar • joints","Cement • overlay","Soil • dirt","Normal • DX","Roughness","Ambient occlusion"};
        int i=0;
        foreach(string name in new[]{"Stone","Mortar","Cement","Soil","NormalMap","RoughMap","OcclusionMap"}){
            var row=new DockPanel();
            var clear=new Button{Content="Clear"};
            clear.Click+=(sender,e)=>Send("clear."+name);
            var use=new Button{Content="Use UE",Tag=name};
            use.Click+=(sender,e)=>Send("use."+name);
            var file=new Button{Content="File…"};
            file.Click+=(sender,e)=>{
                var before=id+rev;
                var dlg=new Microsoft.Win32.OpenFileDialog{Filter="Texture image|*.png;*.jpg;*.jpeg;*.tga"};
                if(dlg.ShowDialog(window)==true){
                    if(id+rev!=before){Status("Surface changed. Choose the file again.");return;}
                    Send("import",new D{{name,dlg.FileName}});
                }
            };
            foreach(var b in new[]{clear,use,file}){DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);}
            var text=new StackPanel();
            text.Children.Add(new TextBlock{Text=titles[i++],FontWeight=FontWeights.SemiBold});
            text.Children.Add(new TextBlock{Text=(string)values[name],ToolTip=values[name],Foreground=Brushes.LightSteelBlue,TextTrimming=TextTrimming.CharacterEllipsis});
            row.Children.Add(text);Fields.Children.Add(row);
        }
    }
    void Controls(){
        var spline=(bool)state["spline"];
        if(!paving){
            Group("WALL    /    cm");
            Number("Height","Height",50,650); Number("Thickness","Thickness",1,100);
            if(!spline)Toggle("Closed","Close path");
            Toggle("FollowGround","Follow ground");
            Number("SampleCm","Sample interval",5,160);
            Group("OPENINGS    /    cm");
            Toggle("AutoOpenings","Auto layout • entrance on the widest suitable edge");
            if(!(bool)values["AutoOpenings"]){
                Number("DoorEdge","Door edge  (−1 off)",-1,20,true);
                var solid=new TextBox{Text=(string)values["SolidEdges"],ToolTip="Comma-separated spline edge numbers. Door takes priority."};
                var row=new DockPanel();
                var save=new Button{Content="Set solid edges"};
                save.Click+=(sender,e)=>{
                    var str=solid.Text.Replace(" ","").Replace("،",",");
                    if(str!=""&&str.Split(',').Any(x=>!int.TryParse(x,out int i)||i<0||i>2047)){Status("Use edge numbers such as 0,2,4.");return;}
                    Edit("SolidEdges",str);
                };
                DockPanel.SetDock(save,Dock.Right);row.Children.Add(save);row.Children.Add(solid);
                Fields.Children.Add(new TextBlock{Text="No windows on edges (0, 2, 4 …) • first edge is 0"});
                Fields.Children.Add(row);
            }
            Number("DoorWidth","Door width",10,280);Number("DoorHeight","Door height",10,420);
            Toggle("Windows","Add windows");
            if((bool)values["Windows"]){Number("WindowWidth","Window width",10,260);Number("WindowHeight","Window height",10,260);Number("Sill","Sill height",0,200);}
            Number("Frame","Frame width",0,35);
        }else{
            Group("PAVING    /    cm");
            var patterns=new WrapPanel();
            int pattern=Convert.ToInt32(values["Pattern"]);
            string[] labels={"Brick","Square","Herringbone","Flagstone","PNG"};
            for(int i=0;i<labels.Length;i++){
                var b=new Button{Content=labels[i],Tag=i,Padding=new Thickness(10,8,10,8)};
                if(i==pattern)b.Background=new SolidColorBrush(Color.FromRgb(40,113,96));
                b.Click+=(s,e)=>Edit("Pattern",(int)b.Tag);
                patterns.Children.Add(b);
            }
            Fields.Children.Add(patterns);
            if(pattern==4){
                var mask=(string)values["Mask"];
                var choose=new Button{Content=mask==""?"Choose PNG   /   using sample":Path.GetFileName(mask)};
                choose.Click+=(s,e)=>{
                    var dlg=new Microsoft.Win32.OpenFileDialog{Filter="PNG image|*.png"};
                    if(dlg.ShowDialog(window)==true)Edit("Mask",dlg.FileName);
                };
                Fields.Children.Add(choose);
                var reset=new Button{Content="Use sample mask"};
                reset.Click+=(s,e)=>Edit("Mask","");
                Fields.Children.Add(reset);
            }
            if(!spline)Toggle("ClipToPath","Clip to boundary");
            if(!spline&&!(bool)values["ClipToPath"]){Number("Width","Width",10,1600); Number("Depth","Depth",10,1600);}
            if(pattern!=4)Number("StoneSize","Stone size",8,180);
            Number("JointCm","Joint width",.1,10);Number("RecessCm","Recess",0,10);
            Group("DAMAGE    /    VARIATION");
            Number("Seed","Seed",0,10000,true);Number("Tile","Tile ID",0,100,true);
            Number("CrackChance","Crack chance",0,1);Number("ChipChance","Edge wear",0,1);Number("Relief","Relief",0,8);
        }
        Group("MATERIAL");
        Number("Dirt","Dirt",0,1);Number("Wetness","Wetness",0,1);
        Textures();
        Group("PERFORMANCE");
        if(paving)Number("Resolution","Resolution",32,512,true);
        if(paving)Number("PreviewGrid","Preview grid",32,192,true);
        Number("PreviewMs","Live interval (ms)",40,200,true);
        Toggle("Collision","Build collision");
        Group("PRESETS");
        var presets=new WrapPanel();
        var store=new Button{Content="Save preset"};
        var load=new Button{Content="Use selected preset"};
        store.Click+=(s,e)=>Send("store");load.Click+=(s,e)=>Send("preset");
        presets.Children.Add(store);presets.Children.Add(load);
        Fields.Children.Add(presets);
    }
}
