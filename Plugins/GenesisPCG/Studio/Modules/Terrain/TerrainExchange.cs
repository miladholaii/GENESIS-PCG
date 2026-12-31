using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Studio {
    sealed class HeightmapReference {
        public int schema {get;set;}=1;
        public string capture {get;set;}
        public double[] extentCm {get;set;}
        public double minCm {get;set;}
        public double maxCm {get;set;}
    }

    HeightmapReference ExportHeightmap(string path,int size=512){
        if(ground==null||terrainId=="")throw new InvalidOperationException("Capture the working area first.");
        var valid=ground.z.Where(h=>h>-1e30).ToArray();
        var reference=new HeightmapReference{capture=terrainId,extentCm=new[]{ground.x,ground.y,ground.dx,ground.dy},
            minCm=valid.Min(),maxCm=valid.Max()};
        if(reference.maxCm-reference.minCm<100)reference.maxCm=reference.minCm+100;
        var rows=new ushort[size*size];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            var p=new Point(ground.x+ground.dx*x/(size-1),ground.y+ground.dy*y/(size-1));
            double height=ground.Height(p);
            if(double.IsNaN(height))height=reference.minCm;
            rows[x+y*size]=(ushort)Math.Round(65535*Math.Max(0,Math.Min(1,(height-reference.minCm)/(reference.maxCm-reference.minCm))));
        }
        var bitmap=BitmapSource.Create(size,size,96,96,PixelFormats.Gray16,null,rows,size*2);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(path))encoder.Save(file);
        File.WriteAllText(path+".genesis.json",codec.Serialize(reference));
        return reference;
    }

    void ImportHeightmap(string path,HeightmapReference reference){
        if(ground==null||reference?.schema!=1||reference.capture!=terrainId||reference.extentCm==null||
            !reference.extentCm.SequenceEqual(new[]{ground.x,ground.y,ground.dx,ground.dy})||
            !(reference.maxCm>reference.minCm&&Math.Abs(reference.minCm)<1e9&&Math.Abs(reference.maxCm)<1e9))
            throw new InvalidDataException("Choose the reference JSON from this captured working area.");
        BitmapFrame image;
        using(var file=File.OpenRead(path)){
            image=BitmapDecoder.Create(file,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
        }
        int width=image.PixelWidth,height=image.PixelHeight;
        if(width<2||height<2||width>8192||height>8192||image.Format!=PixelFormats.Gray16)
            throw new InvalidDataException("Export a 16-bit grayscale PNG from Gaea, up to 8192 pixels per side.");
        var data=new ushort[width*height];image.CopyPixels(data,width*2,0);
        StartStroke();var originalHeights=strokes.Peek();
        int limited=0,changed=0;
        for(int y=0;y<ground.h;y++)for(int x=0;x<ground.w;x++){
            int k=x+y*ground.w;
            if(site.mask[k]!=0||originalHeights[k]<-1e30)continue;
            double u=(double)x*(width-1)/(ground.w-1),v=(double)y*(height-1)/(ground.h-1);
            int i=Math.Min(width-2,(int)u),j=Math.Min(height-2,(int)v),n=i+j*width;
            double Lerp(double a,double b,double t)=>a+(b-a)*t;
            double normalized=Lerp(Lerp(data[n],data[n+1],u-i),Lerp(data[n+width],data[n+width+1],u-i),v-j)/65535;
            double z=Lerp(reference.minCm,reference.maxCm,normalized);
            double limit=Math.Max(ground.baseZ[k]-2500,Math.Min(ground.baseZ[k]+2500,z));
            if(Math.Abs(limit-z)>.01)limited++;
            if(Math.Abs(ground.z[k]-limit)>.01)changed++;
            ground.z[k]=(float)limit;
        }
        RedrawTerrain();
        Status($"Gaea heightmap preview · {changed} samples changed · {limited} limited to ±25 m. Apply terrain to commit.");
    }

    const string GaeaStudioPath=@"C:\Program Files\QuadSpinner\Gaea 3\Gaea.exe";
    void OpenGaea(){
        if(!File.Exists(GaeaStudioPath))throw new FileNotFoundException("Gaea 3 was not found in its standard installation folder.");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(GaeaStudioPath){UseShellExecute=true});
    }

    void PickHeightmapExport(){
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Heightmap (*.png)|*.png",FileName="GenesisWorkingArea.png"};
        if(picker.ShowDialog(window)!=true)return;
        ExportHeightmap(picker.FileName);
        Status("PNG and elevation reference exported. In Gaea, use a File node and export a 16-bit PNG with normalized data in the same range.");
    }

    void PickHeightmapImport(){
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Heightmap (*.png)|*.png"};
        if(picker.ShowDialog(window)!=true)return;
        string image=picker.FileName;
        var data=new Microsoft.Win32.OpenFileDialog{Title="Choose the elevation reference exported by Genesis",
            InitialDirectory=Path.GetDirectoryName(image),Filter="Genesis heightmap reference (*.genesis.json)|*.genesis.json"};
        if(data.ShowDialog(window)==true)ImportHeightmap(image,codec.Deserialize<HeightmapReference>(File.ReadAllText(data.FileName)));
    }
}
