using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Studio {
    sealed class TerrainMaskPack {
        public int schema {get;set;}=1;
        public double[] extentCm {get;set;}
        public int width {get;set;}
        public int height {get;set;}
        public bool protectFlow {get;set;}
        public double threshold {get;set;}=55;
        public Dictionary<string,string> layers {get;set;}=new Dictionary<string,string>();
    }

    static readonly string[] MaskKinds={"Flow","Wear","Deposits","Protection"};
    static readonly Color[] MaskColors={Color.FromRgb(63,196,247),Color.FromRgb(246,139,92),
        Color.FromRgb(233,203,87),Color.FromRgb(204,139,246)};
    readonly Dictionary<string,byte[]> terrainMasks=new Dictionary<string,byte[]>();
    BitmapSource terrainMaskImage;
    bool restoringMasks;
    string MaskFile=>AutoFile+".gaea-masks.json";
    double[] MaskExtent()=>new[]{ground.x,ground.y,ground.dx,ground.dy};

    void InitTerrainMasks(){
        Btn("ImportGaeaMask").Click+=(s,e)=>Run(PickTerrainMask);
        Btn("RemoveGaeaMask").Click+=(s,e)=>Run(()=>{
            if(ground==null)return;
            terrainMasks.Remove(MaskKind());
            MasksChanged();
        });
        El<ComboBox>("GaeaMaskKind").SelectionChanged+=(s,e)=>RebuildMaskOverlay();
        El<CheckBox>("ShowGaeaMask").Checked+=(s,e)=>board.InvalidateVisual();
        El<CheckBox>("ShowGaeaMask").Unchecked+=(s,e)=>board.InvalidateVisual();
        El<CheckBox>("ProtectFlow").Checked+=(s,e)=>MaskOptionsChanged();
        El<CheckBox>("ProtectFlow").Unchecked+=(s,e)=>MaskOptionsChanged();
        El<TextBox>("MaskThreshold").LostKeyboardFocus+=(s,e)=>Run(MasksChanged);
    }

    string MaskKind()=>MaskKinds[Math.Max(0,El<ComboBox>("GaeaMaskKind").SelectedIndex)];

    void PickTerrainMask(){
        if(ground==null)throw new InvalidOperationException("Capture terrain first.");
        var image=new Microsoft.Win32.OpenFileDialog{Title="Import "+MaskKind()+" map",Filter="Grayscale PNG (*.png)|*.png"};
        if(image.ShowDialog(window)!=true)return;
        var data=new Microsoft.Win32.OpenFileDialog{Title="Select the Genesis reference for this working area",
            InitialDirectory=Path.GetDirectoryName(image.FileName),Filter="Genesis heightmap reference (*.genesis.json)|*.genesis.json"};
        if(data.ShowDialog(window)==true)ImportTerrainMask(MaskKind(),image.FileName,
            codec.Deserialize<HeightmapReference>(File.ReadAllText(data.FileName)));
    }

    void ImportTerrainMask(string role,string path,HeightmapReference reference){
        if(ground==null||reference?.schema!=1||reference.extentCm==null||!MaskExtent().SequenceEqual(reference.extentCm))
            throw new InvalidDataException("This mask reference must match the captured working area.");
        if(!MaskKinds.Contains(role))throw new InvalidDataException("Choose a supported mask type.");
        BitmapFrame image;
        using(var file=File.OpenRead(path)){
            if(file.Length>64000000)throw new InvalidDataException("Choose a PNG under 64 MB.");
            image=BitmapDecoder.Create(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
        }
        int width=image.PixelWidth,height=image.PixelHeight;
        bool highPrecision=image.Format==PixelFormats.Gray16;
        if(width<2||height<2||width>8192||height>8192||!highPrecision&&image.Format!=PixelFormats.Gray8)
            throw new InvalidDataException("Export an 8- or 16-bit grayscale PNG from Gaea, up to 8192 pixels per side.");
        var raw=new byte[width*height*(highPrecision?2:1)];
        image.CopyPixels(raw,width*(highPrecision?2:1),0);
        int Read(int index)=>highPrecision?raw[index*2]+256*raw[index*2+1]:raw[index]*257;
        var fitted=new byte[ground.w*ground.h];
        for(int y=0;y<ground.h;y++)for(int x=0;x<ground.w;x++){
            double u=(double)x*(width-1)/(ground.w-1),v=(double)y*(height-1)/(ground.h-1);
            int i=Math.Min(width-2,(int)u),j=Math.Min(height-2,(int)v),n=i+j*width;
            double t=u-i,s=v-j;
            double interpolated=(1-s)*(Read(n)*(1-t)+Read(n+1)*t)+s*(Read(n+width)*(1-t)+Read(n+width+1)*t);
            fitted[x+y*ground.w]=(byte)Math.Round(interpolated/257);
        }
        terrainMasks[role]=fitted;
        El<ComboBox>("GaeaMaskKind").SelectedIndex=Array.IndexOf(MaskKinds,role);
        MasksChanged();
        Status($"{role} aligned to the capture. Use the mask picker to inspect other layers.");
    }

    void MaskOptionsChanged(){
        if(!restoringMasks&&ground!=null&&terrainMasks.Count>0)Run(MasksChanged);
    }

    void MasksChanged(){
        if(restoringMasks||ground==null)return;
        InvalidateTerrainAnalysis();
        var data=new TerrainMaskPack{extentCm=MaskExtent(),width=ground.w,height=ground.h,
            threshold=Setting("MaskThreshold",1,100),protectFlow=El<CheckBox>("ProtectFlow").IsChecked==true,
            layers=terrainMasks.ToDictionary(pair=>pair.Key,pair=>Convert.ToBase64String(pair.Value))};
        string destination=MaskFile,temporary=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        RebuildMaskOverlay();
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        try{
            File.WriteAllText(temporary,codec.Serialize(data));
            if(File.Exists(destination))File.Replace(temporary,destination,null);else File.Move(temporary,destination);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    void RestoreTerrainMasks(){
        terrainMasks.Clear();terrainMaskImage=null;
        if(ground==null)return;
        try{
            if(!File.Exists(MaskFile))return;
            var data=codec.Deserialize<TerrainMaskPack>(File.ReadAllText(MaskFile));
            if(data?.schema!=1||data.extentCm==null||!MaskExtent().SequenceEqual(data.extentCm)||
               data.width!=ground.w||data.height!=ground.h||data.layers==null)return;
            foreach(var pair in data.layers.Where(pair=>MaskKinds.Contains(pair.Key))){
                var bytes=Convert.FromBase64String(pair.Value);
                if(bytes.Length==ground.w*ground.h)terrainMasks[pair.Key]=bytes;
            }
            restoringMasks=true;
            El<TextBox>("MaskThreshold").Text=Math.Max(1,Math.Min(100,data.threshold)).ToString("0.#");
            El<CheckBox>("ProtectFlow").IsChecked=data.protectFlow;
        }catch(Exception ex){Status("Can't restore terrain masks: "+ex.Message);}
        finally{restoringMasks=false;RebuildMaskOverlay();}
    }

    void ApplyTerrainMaskProtection(Site terrain){
        bool useFlow=El<CheckBox>("ProtectFlow").IsChecked==true;
        terrainMasks.TryGetValue("Flow",out var flow);
        terrainMasks.TryGetValue("Protection",out var stop);
        if(stop==null&&(!useFlow||flow==null))return;
        int threshold=(int)Math.Ceiling(Setting("MaskThreshold",1,100)*255/100);
        for(int k=0;k<terrain.mask.Length;k++)
            if(terrain.mask[k]==0&&(stop!=null&&stop[k]>=threshold||useFlow&&flow!=null&&flow[k]>=threshold))
                terrain.mask[k]=6;
    }

    void RebuildMaskOverlay(){
        terrainMaskImage=null;
        string role=MaskKind();
        if(ground!=null&&terrainMasks.TryGetValue(role,out var data)&&data.Length==ground.w*ground.h){
            var color=MaskColors[Array.IndexOf(MaskKinds,role)];
            var pixels=new byte[data.Length*4];
            double threshold=double.TryParse(El<TextBox>("MaskThreshold").Text,out double level)?Math.Max(1,Math.Min(100,level)):55;
            for(int i=0;i<data.Length;i++){
                if(data[i]<20||ground.z[i]<-1e30)continue;
                int k=i*4;
                pixels[k]=color.B;pixels[k+1]=color.G;pixels[k+2]=color.R;
                pixels[k+3]=(byte)(data[i]<threshold*2.55?data[i]/3:data[i]*.80);
            }
            terrainMaskImage=BitmapSource.Create(ground.w,ground.h,96,96,PixelFormats.Bgra32,null,pixels,ground.w*4);
            terrainMaskImage.Freeze();
        }
        Label("GaeaMaskInfo").Text=terrainMasks.Count==0?"No maps loaded":String.Join(" · ",MaskKinds.Where(terrainMasks.ContainsKey));
        board?.InvalidateVisual();
    }

    void PaintTerrainMask(DrawingContext dc){
        if(ground!=null&&terrainMaskImage!=null&&El<CheckBox>("ShowGaeaMask").IsChecked==true)
            dc.DrawImage(terrainMaskImage,new Rect(Screen(new Point(ground.x,ground.y)),new Size(ground.dx*zoom,ground.dy*zoom)));
    }
}
