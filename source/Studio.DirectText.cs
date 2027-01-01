using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;

static class StudioDirectText {
    [StructLayout(LayoutKind.Sequential)]
    struct Metrics {public float Advance,Baseline; public int Width,Height,Pad;}
    [DllImport("Studio.DirectText.Native.dll",CharSet=CharSet.Unicode)]
    static extern int StudioDWriteInit(string directory);
    [DllImport("Studio.DirectText.Native.dll",CharSet=CharSet.Unicode)]
    static extern int StudioDWriteMeasure(string text,uint length,string family,float px,int weight,out Metrics m);
    [DllImport("Studio.DirectText.Native.dll",CharSet=CharSet.Unicode)]
    static extern int StudioDWriteRaster(string text,uint length,string family,float px,int weight,uint argb,int contrast,out Metrics m,out IntPtr bytes);
    static bool Tried;
    public static int NativeDraws,NativeStatus,Failures;
    static readonly Dictionary<string,float> widths=new Dictionary<string,float>(256);
    class Sprite {public Bitmap Image; public Metrics Metrics;}
    static readonly Dictionary<string,Sprite> sprites=new Dictionary<string,Sprite>(128);
    static readonly Queue<string> order=new Queue<string>(128);
    static readonly int Contrast = Environment.GetEnvironmentVariable("STRATA_STUDIO_TEXT_CONTRAST")=="0"?0:1;
    static bool Ready(){
        if(Tried)return NativeStatus!=0;
        Tried=true;
#if STRATAMONITOR_RUNTIME
        try{NativeStatus=StudioDWriteInit(PortableRuntime.Assets);}
#else
        try{NativeStatus=StudioDWriteInit(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ArenaAssets"));}
#endif
        catch(DllNotFoundException){}catch(EntryPointNotFoundException){}catch(BadImageFormatException){}
        return NativeStatus!=0;
    }
    static string Family(Font f){
        string n=f.FontFamily.Name;
        return n.StartsWith("Monitor Han Sans",StringComparison.OrdinalIgnoreCase) ? "Monitor Han Sans" : n;
    }
    static int Weight(Font f){
        if(f.Bold||Typo.WeightOf(f)==Typo.Bold)return 700;
        var w=Typo.WeightOf(f);
        if(w==Typo.Demibold)return 600;
        return w==Typo.Medium?500:400;
    }
    static void Coordinates(Graphics g,out float z,out float dx,out float dy){
        using(var t=g.Transform){var e=t.Elements;z=e[0];dx=e[4];dy=e[5];}
    }
    static string Key(string s,string fam,int weight,float px) {
        return fam+"|"+weight+"|"+px.ToString("0.###",CultureInfo.InvariantCulture)+"|"+s;
    }
    public static bool Width(Graphics g,string text,Font f,out float width){
        width=0;
        if(!Ready())return false;
        float z,dx,dy;Coordinates(g,out z,out dx,out dy);
        if(z<=0f)return false;
        float px=f.Size*z;
        var family=Family(f);int weight=Weight(f);
        var key=Key(text,family,weight,px);
        float w;
        if(!widths.TryGetValue(key,out w)){
            Metrics m;
            if(StudioDWriteMeasure(text,(uint)text.Length,family,px,weight,out m)<0)return false;
            if(widths.Count>=384)widths.Clear();
            widths.Add(key,w=m.Advance);
        }
        width=w/z;return true;
    }
    public static bool Draw(Graphics g,string text,Font f,Color color,float x,float baseline){
        if(!Ready())return false;
        float z,dx,dy;Coordinates(g,out z,out dx,out dy);
        if(z<=0f)return false;
        float px=f.Size*z;string fam=Family(f);int weight=Weight(f);
        string key=color.ToArgb()+"|"+Key(text,fam,weight,px);
        Sprite sprite;
        if(!sprites.TryGetValue(key,out sprite)){
            Metrics m; IntPtr data;
            if(StudioDWriteRaster(text,(uint)text.Length,fam,px,weight,unchecked((uint)color.ToArgb()),Contrast,out m,out data)<0) {Failures++;return false;}
            if(data==IntPtr.Zero)return false;
            Bitmap b=null;
            try{
                b=new Bitmap(m.Width,m.Height,PixelFormat.Format32bppPArgb);
                var bits=b.LockBits(new Rectangle(0,0,m.Width,m.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                try{
                    var bytes=new byte[m.Width*m.Height*4];
                    Marshal.Copy(data,bytes,0,bytes.Length);
                    for(int y=0;y<m.Height;y++)Marshal.Copy(bytes,y*m.Width*4,IntPtr.Add(bits.Scan0,y*bits.Stride),m.Width*4);
                }finally{b.UnlockBits(bits);}
                sprite=new Sprite{Image=b,Metrics=m};
            }catch{if(b!=null)b.Dispose();return false;}
            finally{Marshal.FreeCoTaskMem(data);}
            if(sprites.Count>=128){string old=order.Dequeue();sprites[old].Image.Dispose();sprites.Remove(old);}
            sprites.Add(key,sprite);order.Enqueue(key);
        }
        int left=(int)Math.Round(x*z+dx)-sprite.Metrics.Pad;
        int top=(int)Math.Round(baseline*z+dy-sprite.Metrics.Baseline)-sprite.Metrics.Pad;
        var state=g.Save();
        try{
            g.ResetTransform();
            g.CompositingMode=CompositingMode.SourceOver;
            g.DrawImageUnscaled(sprite.Image,left,top);
        }finally{g.Restore(state);}
        NativeDraws++;
        return true;
    }
}