using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using P=System.Windows.Point;

partial class Studio {
    sealed class SitePattern {
        public string id { get; set; }
        public string label { get; set; }
        public string kind { get; set; }
        public string refUrl { get; set; }
        public string style { get; set; }
        public double width { get; set; }
        public double depth { get; set; }
        public int storeys { get; set; }
        public double[] ring { get; set; }
        public double[][] guides { get; set; }
    }
    sealed class PatternCatalog {
        public int schema { get; set; }
        public SitePattern[] items { get; set; }
    }
    SitePattern[] patternEntries;
    string LocalPatterns=>Path.Combine(root,"Library","Patterns.json");
    SitePattern[] Patterns(){
        if(patternEntries!=null)return patternEntries;
        using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("IranianPatterns.json"))
        using(var reader=new StreamReader(stream??throw new InvalidOperationException("Pattern catalogue missing."))){
            var catalog=codec.Deserialize<PatternCatalog>(reader.ReadToEnd());
            if(catalog.schema!=1||catalog.items.Any(p=>p.ring.Length<6||p.ring.Length%2!=0||p.width<=0||p.depth<=0)||
               catalog.items.Select(p=>p.id).Distinct().Count()!=catalog.items.Length)
                throw new InvalidDataException("Invalid Iranian pattern catalogue.");
            if(!File.Exists(LocalPatterns))return patternEntries=catalog.items;
            return patternEntries=catalog.items.Concat(ReadPatternPack(LocalPatterns)).ToArray();
        }
    }

    SitePattern[] ReadPatternPack(string file){
        if(new FileInfo(file).Length>1000000)throw new InvalidDataException("Pattern pack is larger than 1 MB.");
        var catalog=codec.Deserialize<PatternCatalog>(File.ReadAllText(file));
        if(catalog?.schema!=1||catalog.items==null||catalog.items.Length==0||catalog.items.Length>256)
            throw new InvalidDataException("Pattern pack needs schema 1 and 1–256 patterns.");
        bool Coordinates(double[] path,int minimum)=>path!=null&&path.Length>=minimum&&path.Length<=256&&
            path.Length%2==0&&path.All(n=>n>=0&&n<=1);
        foreach(var p in catalog.items){
            if(p==null||String.IsNullOrWhiteSpace(p.id)||p.id.Length>64||!p.id.All(c=>Char.IsLetterOrDigit(c)||c=='-'||c=='_')||
                String.IsNullOrWhiteSpace(p.label)||p.label.Length>100||
                !new[]{"home","apartment","mixed","park"}.Contains(p.kind)||
                !(p.width>=2&&p.width<=200&&p.depth>=2&&p.depth<=300)||p.storeys<1||p.storeys>25||
                !Coordinates(p.ring,6)||p.guides!=null&&(p.guides.Length>32||p.guides.Any(x=>!Coordinates(x,4))))
                throw new InvalidDataException("Invalid dimensions, category or coordinates in pattern "+p?.id+".");
            var polygon=new Shape{layer="Housing",closed=true,points=Enumerable.Range(0,p.ring.Length/2)
                .SelectMany(i=>new[]{p.ring[2*i]*p.width*100,p.ring[2*i+1]*p.depth*100,0d}).ToArray()};
            if(!Valid(polygon))throw new InvalidDataException("Crossing or degenerate footprint in "+p.id+".");
        }
        if(catalog.items.Select(x=>x.id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=catalog.items.Length)
            throw new InvalidDataException("The pack contains duplicate pattern IDs.");
        return catalog.items;
    }

    void ImportPatternPack(){
        var picker=new Microsoft.Win32.OpenFileDialog{Title="Import Genesis pattern pack",Filter="Genesis pattern pack (*.json)|*.json"};
        if(picker.ShowDialog(window)!=true)return;
        var incoming=ReadPatternPack(picker.FileName);
        var ids=Patterns().Select(p=>p.id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(incoming.Any(p=>ids.Contains(p.id)))throw new InvalidDataException("Use unique pattern IDs to add a pack.");
        var previous=File.Exists(LocalPatterns)?ReadPatternPack(LocalPatterns):Array.Empty<SitePattern>();
        if(previous.Length+incoming.Length>256)throw new InvalidDataException("The local catalogue supports 256 imported patterns.");
        Directory.CreateDirectory(Path.GetDirectoryName(LocalPatterns));
        var temp=LocalPatterns+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,codec.Serialize(new PatternCatalog{schema=1,items=previous.Concat(incoming).ToArray()}));
            if(File.Exists(LocalPatterns))File.Replace(temp,LocalPatterns,null);else File.Move(temp,LocalPatterns);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        patternEntries=null;ClearCity();Status($"{incoming.Length} patterns added. Reopen Building settings to select them.");
    }

    bool TryFitPattern(SitePattern pattern,P[] lot,bool frontAtBack,out P[] footprint,out double[][] guides){
        footprint=null;guides=null;
        if(lot.Length!=4)return false;
        // Put the front edge next to the correct street, including the back row of a block.
        var q=frontAtBack?new[]{lot[2],lot[3],lot[0],lot[1]}:lot;
        double width=Math.Min((q[1]-q[0]).Length,(q[2]-q[3]).Length);
        double depth=Math.Min((q[3]-q[0]).Length,(q[2]-q[1]).Length);
        bool green=pattern.kind=="park";
        double w=green?.96:pattern.width*100/width;
        double h=green?.96:pattern.depth*100/depth;
        double setback=green?.02:50/depth;
        if(width<100||depth<100||w>.97||h+setback>.98)return false;
        P At(double x,double y){
            double u=(1-w)/2+x*w,v=setback+y*h;
            var near=q[0]+(q[1]-q[0])*u;
            var far=q[3]+(q[2]-q[3])*u;
            return near+(far-near)*v;
        }
        P[] Fit(double[] xy)=>Enumerable.Range(0,xy.Length/2).Select(i=>At(xy[2*i],xy[2*i+1])).ToArray();
        footprint=Fit(pattern.ring);
        guides=pattern.guides?.Select(g=>Fit(g).SelectMany(p=>new[]{p.X,p.Y}).ToArray()).ToArray();
        return true;
    }

    Shape PatternLot(P[] lot,bool back,bool park,bool market,bool apartments,long choice,Func<P,bool> usable){
        var all=Patterns();
        string kind=park?"park":market?"mixed":apartments?"apartment":"home";
        var options=all.Where(p=>p.kind==kind).ToArray();
        int start=(int)((ulong)choice%(ulong)options.Length);
        for(int i=0;i<options.Length;i++){
            var pattern=options[(start+i)%options.Length];
            if(!TryFitPattern(pattern,lot,back,out var points,out var guides)||points.Any(p=>!usable(p)))continue;
            var f=Create(points,true,false);
            f.layer=park?"Park":market?"Market":"Housing";
            f.size=park?55:pattern.storeys*310;
            if(!Valid(f))continue;
            if(!park&&!HasFootprintSample(Outline(f,false)))continue;
            var meta=Links(f);
            meta.pattern=pattern.id;meta.patternPaths=guides;meta.seed=ActiveSeed;
            if(market)meta.zoneUse="Market";
            f.meta=codec.Serialize(meta);
            return f;
        }
        return apartments&&!market&&!park?PatternLot(lot,back,false,false,false,choice,usable):null;
    }

    bool HasFootprintSample(Geometry outline){
        if(ground==null)return true;
        // The grading solver needs at least one landscape sample inside the footprint.
        double sx=ground.dx/(ground.w-1),sy=ground.dy/(ground.h-1);
        var rect=outline.Bounds;
        for(int y=Math.Max(0,(int)Math.Ceiling((rect.Top-ground.y)/sy));y<ground.h&&ground.y+y*sy<=rect.Bottom;y++)
            for(int x=Math.Max(0,(int)Math.Ceiling((rect.Left-ground.x)/sx));x<ground.w&&ground.x+x*sx<=rect.Right;x++)
                if(outline.FillContains(new P(ground.x+x*sx,ground.y+y*sy)))return true;
        return false;
    }

    void PaintPatternGuides(DrawingContext dc,Shape f){
        if(f.layer!="Park"||zoom<.003||f.meta==null||!f.meta.Contains(@"""patternPaths"":[["))return;
        var paths=Links(f).patternPaths;
        if(paths==null)return;
        var pen=new Pen(Hue("#D5DDAD"),1.25);
        foreach(var path in paths)
            for(int i=2;i+1<path.Length;i+=2)
                dc.DrawLine(pen,Screen(new P(path[i-2],path[i-1])),Screen(new P(path[i],path[i+1])));
    }

    void ShowPatternCatalogue(){
        var view=new ListBox{Margin=new Thickness(10)};
        foreach(var p in Patterns()){
            var row=new StackPanel{Margin=new Thickness(2)};
            row.Children.Add(new TextBlock{Text=p.label,FontWeight=FontWeights.SemiBold});
            row.Children.Add(new TextBlock{Text=$"{p.id}   ·   {p.width:0.#} × {p.depth:0.#} m   ·   {p.style??p.kind}",FontSize=11});
            view.Items.Add(new ListBoxItem{Content=row,ToolTip=p.refUrl});
        }
        new Window{Owner=window,Title="Iranian pattern catalogue",Width=470,Height=510,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Hue("#1C2425"),Content=view}.ShowDialog();
    }
}
