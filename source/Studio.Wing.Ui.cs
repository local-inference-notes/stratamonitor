using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

static class Pal {
    public static Color H(string h){return ColorTranslator.FromHtml("#"+h);}
    public static Color A(Color c,int a){return Color.FromArgb(Math.Max(0,Math.Min(255,a)),c);}
    // flat candy palette: solid jewel teal canvas, solid candy cards, no gloss
    public static readonly Color Bg=H("0A4E58"),Bg1=H("0A4E58"),BgDeco0=H("0C5661"),BgDeco1=H("0B525C");
    public static readonly Color Rail=H("074049");
    public static readonly Color Surface=H("0D515C"),SurfaceHi=H("105C67"),Field=H("0A454F"),Well=H("07323C");
    public static readonly Color Panel=H("0E525C"),PanelDeep=H("07323C");
    public static readonly Color OnDark=H("F2FAF9"),OnDarkSoft=H("BBDAD7"),OnDarkMute=H("8FBDBB");
    public static readonly Color Mint=H("6FE7C0"),Amber=H("FFC983"),Rose=H("FF9DBB"),Red=H("FF8A9C"),Cyan=H("6FD6E8");
    public static readonly Color Ink=H("2A1530"),InkSoft=H("6A3F5C"),InkMute=H("8E607C"),InkValue=H("4A2846");
    public static readonly Color CardArena=H("F8B3D0"),CardPre=H("FBC3CB"),CardDec=H("E9BDF4"),CardRes=H("F6C7D9");
    public static readonly Color TealAccent=H("0F9182"),PlumAccent=H("8F52D4"),RoseAccent=H("D94A84"),BlueAccent=H("2E7FA6"),CoralAccent=H("DD566E");
}

static class Typo {
    public const int Regular=0,Medium=1,Demibold=2,Bold=3;
    static FontFamily fReg,fMed,fDemi,fBold;
    static PrivateFontCollection loadedFonts;
    static bool tried;
    static readonly Dictionary<string,Font> cache=new Dictionary<string,Font>();
    static readonly Dictionary<Font,int> weights=new Dictionary<Font,int>();
    static void Ensure(){
        if(tried)return;tried=true;
        try{
#if STRATAMONITOR_RUNTIME
            string root=PortableRuntime.Assets;
#else
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ArenaAssets");
#endif
            var pfc=loadedFonts=new PrivateFontCollection();
            int added=0;
            foreach(string n in new[]{"MonitorHanSans-Regular.ttf","MonitorHanSans-Medium.ttf","MonitorHanSans-Demibold.ttf","MonitorHanSans-Bold.ttf"}){
                string p=Path.Combine(root,n);
                if(File.Exists(p)){pfc.AddFontFile(p);added++;}
            }
            if(added==0)return;
            foreach(var fam in pfc.Families){
                if(fam.Name=="Monitor Han Sans")fReg=fam;
                else if(fam.Name=="Monitor Han Sans Medium")fMed=fam;
                else if(fam.Name=="Monitor Han Sans Demibold")fDemi=fam;
            }
            if(fReg!=null){
                try{if(fReg.IsStyleAvailable(FontStyle.Bold))fBold=fReg;}catch{}
            }
            if(fBold==null)fBold=fDemi;
        }catch{}
    }
    public static Font Get(float px,int weight,float z){
        Ensure();
        string key=weight+"|"+px.ToString("0.###",CultureInfo.InvariantCulture)+"|"+z.ToString("0.###",CultureInfo.InvariantCulture);
        Font f;
        if(cache.TryGetValue(key,out f))return f;
        // callers draw inside a scaled Graphics, so the font is specified in logical pixels
        float size=px;
        FontFamily fam=null;FontStyle style=FontStyle.Regular;
        if(weight==Bold){
            if(fBold!=null){fam=fBold;style=fBold==fReg?FontStyle.Bold:FontStyle.Regular;}
            else if(fReg!=null){fam=fReg;style=FontStyle.Bold;}
        } else if(weight==Demibold)fam=fDemi??fReg;
        else if(weight==Medium)fam=fMed??fReg;
        else fam=fReg;
        try{
            if(fam!=null)f=new Font(fam,size,style,GraphicsUnit.Pixel);
            else f=new Font("Microsoft YaHei UI",size,weight==Bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }catch{
            f=new Font("Microsoft YaHei UI",size,weight==Bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        cache[key]=f;weights[f]=weight;return f;
    }
    public static int WeightOf(Font f){int w;return f!=null&&weights.TryGetValue(f,out w)?w:Regular;}
    public static void Clear(){foreach(var f in cache.Values)f.Dispose();cache.Clear();weights.Clear();}
}

static class Art {
    public static readonly StringFormat Fmt=new StringFormat(StringFormat.GenericTypographic){
        FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip|StringFormatFlags.MeasureTrailingSpaces,
        Trimming=StringTrimming.None
    };
    static readonly Dictionary<string,Bitmap> glyphs=new Dictionary<string,Bitmap>();
    static Bitmap mascot,grain;

    public static GraphicsPath Round(RectangleF r,float rad){
        var p=new GraphicsPath();
        float d=Math.Min(rad*2f,Math.Min(r.Width,r.Height));
        if(d<=0.05f){p.AddRectangle(r);return p;}
        p.AddArc(r.X,r.Y,d,d,180,90);
        p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        p.AddArc(r.X,r.Bottom-d,d,d,90,90);
        p.CloseFigure();return p;
    }
    public static RectangleF Inset(RectangleF r,float i){return new RectangleF(r.X+i,r.Y+i,r.Width-2*i,r.Height-2*i);}
    public static GraphicsPath Ellipse(float cx,float cy,float rx,float ry){
        var p=new GraphicsPath();
        p.AddEllipse(cx-rx,cy-ry,rx*2f,ry*2f);
        return p;
    }
    public static GraphicsPath Poly(params PointF[] pts){
        var p=new GraphicsPath();p.AddPolygon(pts);return p;
    }
    public static PointF Lerp(PointF a,PointF b,float t){return new PointF(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);}

    public static void FillGrad(Graphics g,GraphicsPath path,RectangleF bounds,float angle,Color[] colors,float[] pos){
        using(var br=new LinearGradientBrush(bounds,colors[0],colors[colors.Length-1],angle)){
            if(colors.Length>2)br.InterpolationColors=new ColorBlend{Colors=colors,Positions=pos};
            g.FillPath(br,path);
        }
    }
    public static Brush GradBrush(RectangleF bounds,float angle,Color[] colors,float[] pos){
        var br=new LinearGradientBrush(bounds,colors[0],colors[colors.Length-1],angle);
        if(colors.Length>2)br.InterpolationColors=new ColorBlend{Colors=colors,Positions=pos};
        return br;
    }
    public static void Radial(Graphics g,float cx,float cy,float rx,float ry,Color center,Color edge){
        if(rx<=0||ry<=0)return;
        using(var path=Ellipse(cx,cy,rx,ry))
        using(var br=new PathGradientBrush(path)){
            br.CenterPoint=new PointF(cx,cy);
            br.CenterColor=center;
            var cols=new Color[path.PointCount];
            for(int i=0;i<cols.Length;i++)cols[i]=edge;
            br.SurroundColors=cols;
            g.FillPath(br,path);
        }
    }
    // Soft minimal elevation; used sparingly so surfaces still read as flat.
    // Rendered once into a quarter-resolution bitmap and cached per geometry, then upscaled:
    // shadows are low-frequency, so this is visually identical and ~15x cheaper than 10 AA fills per frame.
    class ShadowEntry { public Bitmap bmp; }
    static readonly Dictionary<string,ShadowEntry> shadows=new Dictionary<string,ShadowEntry>();
    public static void Shadow(Graphics g,RectangleF r,float rad,float blur,float dy,Color color){
        int n=10;float a=color.A/255f;
        if(a<=0f||r.Width<=0f||r.Height<=0f)return;
        float dev=g.Transform.Elements[0];
        if(dev<=0.01f)dev=1f;
        float k=0.25f*dev;
        int bw=Math.Max(2,(int)Math.Ceiling((r.Width+2f*blur)*k)),bh=Math.Max(2,(int)Math.Ceiling((r.Height+2f*blur)*k));
        string key=((int)Math.Round(r.Width*4f))+"x"+((int)Math.Round(r.Height*4f))+"|"+((int)Math.Round(rad*4f))+"|"+((int)Math.Round(blur*4f))+"|"+((int)Math.Round(dy*4f))+"|"+color.ToArgb()+"|"+((int)Math.Round(k*1000f));
        ShadowEntry e;
        if(!shadows.TryGetValue(key,out e)){
            if(shadows.Count>48){foreach(var v in shadows.Values)v.bmp.Dispose();shadows.Clear();}
            var bmp=new Bitmap(bw,bh,PixelFormat.Format32bppPArgb);
            using(var sg=Graphics.FromImage(bmp)){
                sg.Clear(Color.FromArgb(0,0,0,0));
                sg.SmoothingMode=SmoothingMode.AntiAlias;
                sg.PixelOffsetMode=PixelOffsetMode.Half;
                sg.ScaleTransform(k,k);
                float[] w=new float[n];float sum=0f;
                for(int i=0;i<n;i++){float t=(i+0.5f)/n;w[i]=(float)Math.Pow(1f-t,1.5f);sum+=w[i];}
                for(int i=0;i<n;i++){
                    float t=(i+0.5f)/n;float grow=blur*t;
                    int ai=(int)Math.Round(255f*a*w[i]/sum);
                    if(ai<=0)continue;
                    using(var p=Round(new RectangleF(r.X-grow+blur,r.Y-grow+dy+blur,r.Width+2f*grow,r.Height+2f*grow),rad+grow))
                    using(var b=new SolidBrush(Color.FromArgb(ai,color)))sg.FillPath(b,p);
                }
            }
            e=new ShadowEntry{bmp=bmp};
            shadows[key]=e;
        }
        var dst=new RectangleF(r.X-blur,r.Y-blur+dy,r.Width+2f*blur,r.Height+2f*blur);
        var st=g.Save();
        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.CompositingQuality=CompositingQuality.HighSpeed;
        using(var attr=new ImageAttributes()){
            attr.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(e.bmp,new[]{new PointF(dst.X,dst.Y),new PointF(dst.Right,dst.Y),new PointF(dst.X,dst.Bottom)},new RectangleF(0,0,e.bmp.Width,e.bmp.Height),GraphicsUnit.Pixel,attr);
        }
        g.Restore(st);
    }
    static Bitmap GrainBitmap(int amp,int seed){
        var bmp=new Bitmap(128,128,PixelFormat.Format32bppPArgb);
        var rnd=new Random(seed);
        var rect=new Rectangle(0,0,128,128);
        var data=bmp.LockBits(rect,ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        var buf=new byte[data.Stride*128];
        for(int y=0;y<128;y++){
            for(int x=0;x<128;x++){
                int v=rnd.Next(-amp,amp+1);
                int al=Math.Abs(v);
                byte pv=(byte)(v>0?al:0);
                int i=y*data.Stride+x*4;
                buf[i]=pv;buf[i+1]=pv;buf[i+2]=pv;buf[i+3]=(byte)al;
            }
        }
        Marshal.Copy(buf,0,data.Scan0,buf.Length);
        bmp.UnlockBits(data);
        return bmp;
    }
    public static void Grain(Graphics g,RectangleF r){
        if(grain==null)grain=GrainBitmap(1,20261227);
        using(var br=new TextureBrush(grain,WrapMode.Tile))g.FillRectangle(br,r);
    }
    public static void Grain(Graphics g,GraphicsPath path){
        if(grain==null)grain=GrainBitmap(1,20261227);
        using(var br=new TextureBrush(grain,WrapMode.Tile))g.FillPath(br,path);
    }
    public static void GrainSoft(Graphics g,GraphicsPath path){Grain(g,path);}
    // Fast ±1 dither pass over an opaque cached surface (replaces per-shape TextureBrush fills on big canvases).
    static sbyte[] noise;
    public static void ApplyGrain(Bitmap bmp){
        if(noise==null){
            noise=new sbyte[1<<18];
            uint s=20261227u;
            for(int i=0;i<noise.Length;i++){
                s^=s<<13;s^=s>>17;s^=s<<5;
                noise[i]=(sbyte)((int)(s%3u)-1);
            }
        }
        var rect=new Rectangle(0,0,bmp.Width,bmp.Height);
        var data=bmp.LockBits(rect,ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
        try{
            int stride=data.Stride,bytes=stride*bmp.Height,mask=noise.Length-1;
            var buf=new byte[bytes];
            Marshal.Copy(data.Scan0,buf,0,bytes);
            for(int y=0;y<bmp.Height;y++){
                int i=y*stride,end=i+bmp.Width*4,nidx=(y*131)&mask;
                for(;i<end;i+=4){
                    int v=noise[nidx];nidx=(nidx+1)&mask;
                    if(v==0)continue;
                    int b=buf[i]+v,g=buf[i+1]+v,r=buf[i+2]+v;
                    buf[i]=(byte)(b<0?0:(b>255?255:b));
                    buf[i+1]=(byte)(g<0?0:(g>255?255:g));
                    buf[i+2]=(byte)(r<0?0:(r>255?255:r));
                }
            }
            Marshal.Copy(buf,0,data.Scan0,bytes);
        }finally{bmp.UnlockBits(data);}
    }

    public static Bitmap GlyphBitmap(string key){
        if(key=="grid")key="dashboard";
        if(key=="journal")key="logs";
        Bitmap bmp;
        if(glyphs.TryGetValue(key,out bmp))return bmp;
        using(var s=typeof(Art).Assembly.GetManifestResourceStream("ph."+key+".png")){
            if(s==null)return null;
            using(var img=Image.FromStream(s))bmp=new Bitmap(img);
        }
        glyphs[key]=bmp;return bmp;
    }
    public static bool Glyph(Graphics g,string key,Color tint,float size,float cx,float cy){
        var bmp=GlyphBitmap(key);
        if(bmp==null)return false;
        using(var attr=new ImageAttributes()){
            var m=new ColorMatrix();
            m.Matrix00=m.Matrix11=m.Matrix22=0f;
            m.Matrix40=tint.R/255f;m.Matrix41=tint.G/255f;m.Matrix42=tint.B/255f;
            m.Matrix33=tint.A/255f;
            attr.SetColorMatrix(m);
            var dst=new Rectangle((int)Math.Round(cx-size/2f),(int)Math.Round(cy-size/2f),(int)Math.Round(size),(int)Math.Round(size));
            g.DrawImage(bmp,dst,0,0,bmp.Width,bmp.Height,GraphicsUnit.Pixel,attr);
        }
        return true;
    }
    public static void Vector(Graphics g,string kind,Color c,float cx,float cy,float size,float stroke){
        using(var pen=new Pen(c,stroke)){pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
            switch(kind){
                case "chevron":
                    g.DrawLines(pen,new[]{new PointF(cx-size*0.42f,cy-size*0.2f),new PointF(cx,cy+size*0.24f),new PointF(cx+size*0.42f,cy-size*0.2f)});
                    break;
                case "chevron-up":
                    g.DrawLines(pen,new[]{new PointF(cx-size*0.42f,cy+size*0.2f),new PointF(cx,cy-size*0.24f),new PointF(cx+size*0.42f,cy+size*0.2f)});
                    break;
                case "check-circle":
                    g.DrawEllipse(pen,cx-size/2f,cy-size/2f,size,size);
                    g.DrawLines(pen,new[]{new PointF(cx-size*0.25f,cy+size*0.02f),new PointF(cx-size*0.05f,cy+size*0.22f),new PointF(cx+size*0.27f,cy-size*0.2f)});
                    break;
                case "check":
                    g.DrawLines(pen,new[]{new PointF(cx-size*0.34f,cy+size*0.02f),new PointF(cx-size*0.08f,cy+size*0.28f),new PointF(cx+size*0.36f,cy-size*0.26f)});
                    break;
                case "plus":
                    g.DrawLine(pen,cx-size*0.3f,cy,cx+size*0.3f,cy);g.DrawLine(pen,cx,cy-size*0.3f,cx,cy+size*0.3f);break;
            }
        }
    }

    // ---- text ----
    // DirectWrite first for every text role; GDI+ only if native rendering is unavailable.
    public static float Width(Graphics g,string s,Font f){
        if(String.IsNullOrEmpty(s))return 0f;

        float dw;
        if(StudioDirectText.Width(g,s,f,out dw))return dw;
        return g.MeasureString(s,f,100000,Fmt).Width;
    }
    public static float Ascent(Font f){
        var ff=f.FontFamily;
        return f.Size*ff.GetCellAscent(f.Style)/ff.GetEmHeight(f.Style);
    }
    public static float CenterBaseline(Font f,float cy){return cy+f.Size*0.355f;}
    public static void Text(Graphics g,string s,Font f,Color c,float x,float baseline){
        if(String.IsNullOrEmpty(s))return;
        if(StudioDirectText.Draw(g,s,f,c,x,baseline))return;
        using(var b=new SolidBrush(c))g.DrawString(s,f,b,x,baseline-Ascent(f),Fmt);
    }
    public static void TextShadow(Graphics g,string s,Font f,Color c,Color shadow,float x,float baseline,float dx,float dy){
        Text(g,s,f,shadow,x+dx,baseline+dy);
        Text(g,s,f,c,x,baseline);
    }
    public static string Ellipsis(Graphics g,string s,Font f,float maxW){
        if(String.IsNullOrEmpty(s)||maxW<=0f)return "";
        if(Width(g,s,f)<=maxW)return s;
        string ell="…";float ew=Width(g,ell,f);
        if(ew>=maxW)return "";
        int lo=0,hi=s.Length;
        while(lo<hi){
            int mid=(lo+hi+1)/2;
            if(Width(g,s.Substring(0,mid),f)+ew<=maxW)lo=mid;else hi=mid-1;
        }
        return s.Substring(0,lo).TrimEnd()+ell;
    }
    public static void TextClipped(Graphics g,string s,Font f,Color c,float x,float cy,float maxW,bool rightAlign){
        if(String.IsNullOrEmpty(s)||maxW<=0f)return;
        string t=Ellipsis(g,s,f,maxW);
        if(t=="")return;
        float w=Width(g,t,f);
        Text(g,t,f,c,rightAlign?x-w:x,CenterBaseline(f,cy));
    }

    // ---- flat decorative shapes ----
    public static void Star(Graphics g,float cx,float cy,float s,Color c){
        using(var p=new GraphicsPath())
        using(var b=new SolidBrush(c)){
            float k=0.24f;
            p.AddPolygon(new[]{new PointF(cx,cy-s),new PointF(cx+s*k,cy-s*k),new PointF(cx+s,cy),new PointF(cx+s*k,cy+s*k),new PointF(cx,cy+s),new PointF(cx-s*k,cy+s*k),new PointF(cx-s,cy),new PointF(cx-s*k,cy-s*k)});
            g.FillPath(b,p);
        }
    }
    public static void Petal(Graphics g,float cx,float cy,float rx,float ry,float angle,Color c){
        var st=g.Save();
        g.TranslateTransform(cx,cy);g.RotateTransform(angle);
        using(var p=new GraphicsPath()){
            p.AddArc(-rx,-ry,rx*2f,ry*2f,90,180);
            p.AddArc(rx*0.05f,-ry,rx*1.6f,ry*2f,270,180);
            p.CloseFigure();
            using(var b=new SolidBrush(c))g.FillPath(b,p);
        }
        g.Restore(st);
    }
    static Bitmap MascotBitmap(){
        if(mascot!=null)return mascot;
        using(var s=typeof(Art).Assembly.GetManifestResourceStream("DragonMascot.png")){
            if(s==null)return null;
            using(var img=Image.FromStream(s))mascot=new Bitmap(img);
        }
        return mascot;
    }
    public static void Mascot(Graphics g,RectangleF r){
        var bmp=MascotBitmap();if(bmp==null)return;
        using(var attr=new ImageAttributes()){
            attr.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(bmp,new[]{new PointF(r.X,r.Y),new PointF(r.Right,r.Y),new PointF(r.X,r.Bottom)},new RectangleF(0,0,bmp.Width,bmp.Height),GraphicsUnit.Pixel,attr);
        }
    }
    // Flat candy chip: one solid colour tile with a white glyph.
    public static void IconChip(Graphics g,RectangleF r,float rad,string key,Color fill,Color glyph,float glyphSize){
        using(var p=Round(r,rad))using(var b=new SolidBrush(fill))g.FillPath(b,p);
        Glyph(g,key,glyph,glyphSize,r.X+r.Width/2f,r.Y+r.Height/2f);
    }
    // Flat sparkline: solid stroke, tonal area fill, ringed end dot.
    public static void Sparkline(Graphics g,RectangleF r,List<double> vals,Color accent){
        int n=vals.Count;if(n<2)return;
        double min=Double.MaxValue,max=Double.MinValue;
        for(int i=0;i<n;i++){if(vals[i]<min)min=vals[i];if(vals[i]>max)max=vals[i];}
        if(max-min<1e-9){max=min+1;}
        double pad=(max-min)*0.22;min-=pad;max+=pad;
        using(var gp=new Pen(A(accent,46),1f)){
            gp.DashStyle=DashStyle.Dash;gp.DashPattern=new float[]{2f,3.2f};
            g.DrawLine(gp,r.Left,r.Y+r.Height*0.22f,r.Right,r.Y+r.Height*0.22f);
            g.DrawLine(gp,r.Left,r.Y+r.Height*0.78f,r.Right,r.Y+r.Height*0.78f);
        }
        var pts=new PointF[n];
        for(int i=0;i<n;i++){
            float x=r.X+r.Width*i/(n-1);
            float y=r.Bottom-4f-(float)((vals[i]-min)/(max-min))*(r.Height-8f);
            pts[i]=new PointF(x,y);
        }
        using(var path=new GraphicsPath()){
            path.AddCurve(pts,0.45f);
            using(var area=(GraphicsPath)path.Clone()){
                area.AddLine(pts[n-1],new PointF(r.Right,r.Bottom));
                area.AddLine(new PointF(r.Right,r.Bottom),new PointF(r.Left,r.Bottom));
                area.CloseFigure();
                using(var b=new SolidBrush(A(accent,22)))g.FillPath(b,area);
            }
            using(var pen=new Pen(accent,2.5f)){pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;g.DrawPath(pen,path);}
        }
        var end=pts[n-1];
        using(var b=new SolidBrush(Color.White))g.FillEllipse(b,end.X-5.2f,end.Y-5.2f,10.4f,10.4f);
        using(var b=new SolidBrush(accent))g.FillEllipse(b,end.X-3.2f,end.Y-3.2f,6.4f,6.4f);
    }
    public static Color A(Color c,int a){return Color.FromArgb(Math.Max(0,Math.Min(255,a)),c);}
}

partial class MonitorForm {
    class Surface : Control {
        readonly MonitorForm f;
        PointF mouse;
        readonly Timer settle=new Timer{Interval=90};
        bool sizing;
        public Surface(MonitorForm form){
            f=form;
            // OptimizedDoubleBuffer keeps the window blit atomic; the control additionally paints into its
            // own `frame` bitmap so the last complete frame is available to stretch during live resize
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            TabStop=false;
            settle.Tick+=(s,e)=>{settle.Stop();sizing=false;Invalidate();};
        }
        protected override void OnResize(EventArgs e){
            base.OnResize(e);
            if(Width<2||Height<2)return;
            // While the window is being resized/maximized, keep painting the previous frame stretched
            // (one cheap blit per frame) and rebuild the crisp cache once the size settles.
            sizing=true;settle.Stop();settle.Start();
        }
        protected override void Dispose(bool disposing){if(disposing){settle.Dispose();DropCache();if(frame!=null){frame.Dispose();frame=null;}}base.Dispose(disposing);}
        PointF Logical(MouseEventArgs e){return new PointF(e.X/f.scale,e.Y/f.scale);}

        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            mouse=Logical(e);f.mouse=mouse;
            if(f.menuOpen){
                int old=f.menuHover;f.menuHover=-1;
                if(f.rMenu.Contains(mouse)){
                    for(int i=f.menuScroll;i<Math.Min(f.presetRows.Count,f.menuScroll+f.menuVisible);i++)
                        if(f.MenuRowRect(i).Contains(mouse)){f.menuHover=i;break;}
                }
                if(old!=f.menuHover)Invalidate();
            }
            if(f.draggingThumb&&f.showingLog){
                float trackH=f.logViewH-16f-f.logThumbH;
                if(trackH>1f){
                    float t=(mouse.Y-f.rLogWell.Y-8f-f.dragGrab)/trackH;
                    t=Math.Max(0f,Math.Min(1f,t));
                    f.logScroll=t*f.logMaxScroll;f.logPinnedBottom=false;Invalidate();
                }
                return;
            }
            var hit=f.HitAt(mouse);
            string id=hit!=null?hit.id:"";
            if(id=="menu-outside")id="";
            if(id!=f.hoverId)f.HoverChanged(id);
            Cursor=hit!=null&&hit.enabled&&id!=""?Cursors.Hand:Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e){
            base.OnMouseLeave(e);
            if(f.draggingThumb)return;
            f.menuHover=-1;
            if(f.hoverId!=""||f.tipId!="")f.HoverChanged("");
            Cursor=Cursors.Default;
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            mouse=Logical(e);f.mouse=mouse;
            if(f.showingLog&&!f.menuOpen&&f.logMaxScroll>0&&f.logThumbHit(mouse)){
                f.draggingThumb=true;f.dragGrab=mouse.Y-f.logThumbY;f.logPinnedBottom=false;Invalidate();return;
            }
            var hit=f.HitAt(mouse);
            if(hit==null)return;
            if(hit.id=="menu-outside"){f.CloseMenu();return;}
            if(!hit.enabled)return;
            f.pressedId=hit.id;f.CancelTipOnly();Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left)return;
            if(f.draggingThumb){f.draggingThumb=false;Invalidate();return;}
            mouse=Logical(e);
            string pressed=f.pressedId;
            f.pressedId="";
            if(pressed=="")return;
            var hit=f.HitAt(mouse);
            if(hit!=null&&hit.id==pressed&&hit.enabled)f.Activate(pressed);
            else Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);
            f.ScrollBy(e.Delta>0?-58f:58f);
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            base.OnMouseCaptureChanged(e);
            if(!f.draggingThumb&&f.pressedId!=""){f.pressedId="";Invalidate();}
        }
        protected override bool IsInputKey(Keys keyData){return true;}
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Escape){
                if(f.menuOpen){f.CloseMenu();return;}
                if(f.tipId!=""){f.CancelTipOnly();Invalidate();return;}
            }
        }

        Bitmap cache;float cacheW,cacheH;bool cacheLogs;
        Bitmap frame;int framePw,framePh;
        void DropCache(){if(cache!=null){cache.Dispose();cache=null;}}
        Bitmap EnsureCache(float W,float H){
            bool logs=f.showingLog;
            float h=logs?H:Math.Max(H,f.contentH);
            int pw=Math.Max(1,(int)Math.Ceiling(W*f.scale)),ph=Math.Max(1,(int)Math.Ceiling(h*f.scale));
            if(cache!=null&&cacheW==W&&cacheH==h&&cacheLogs==logs&&cache.Width==pw&&cache.Height==ph)return cache;
            DropCache();
            cache=new Bitmap(pw,ph,PixelFormat.Format32bppPArgb);
            using(var cg=Graphics.FromImage(cache)){
                cg.SmoothingMode=SmoothingMode.AntiAlias;
                cg.PixelOffsetMode=PixelOffsetMode.HighQuality;
                cg.InterpolationMode=InterpolationMode.HighQualityBicubic;
                cg.CompositingQuality=CompositingQuality.HighQuality;
                cg.ScaleTransform(f.scale,f.scale);
                PaintBackdrop(cg,W,h);
                if(!logs){
                    PaintHeaderBg(cg,f.rHead);
                    CardShadow(cg,f.rArena,22f);
                    CardShadow(cg,f.rPre,20f);
                    CardShadow(cg,f.rDec,20f);
                    CardShadow(cg,f.rRes,22f);
                    PaintArenaBg(cg,f.rArena);
                    PaintRateBg(cg,f.rPre,true);
                    PaintRateBg(cg,f.rDec,false);
                    PaintWingArt(cg,f.rArena,f.rPre,f.rDec);
                    PaintCardBadges(cg,f.rArena,f.rPre,f.rDec);
                    PaintResourcesBg(cg,f.rRes);
                }
            }
            Art.ApplyGrain(cache);
            cacheW=W;cacheH=h;cacheLogs=logs;
            return cache;
        }
        protected override void OnPaint(PaintEventArgs e){
            var eg=e.Graphics;
            float z=f.scale;float W=f.W,H=f.H;
            if(W<50||H<50){eg.Clear(Pal.Bg);return;}
            if(sizing&&frame!=null){
                // Live resize / maximize animation: stretch the last complete frame (one bilinear blit),
                // no cache rebuild and no text measurement until the window size settles.
                eg.InterpolationMode=InterpolationMode.Bilinear;
                eg.PixelOffsetMode=PixelOffsetMode.Half;
                eg.CompositingQuality=CompositingQuality.HighSpeed;
                eg.CompositingMode=CompositingMode.SourceCopy;
                using(var attr=new ImageAttributes()){
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    eg.DrawImage(frame,new[]{new PointF(0,0),new PointF(W*z,0),new PointF(0,H*z)},new RectangleF(0,0,frame.Width,frame.Height),GraphicsUnit.Pixel,attr);
                }
                return;
            }
            int pw=Math.Max(1,(int)Math.Ceiling(W*z)),ph=Math.Max(1,(int)Math.Ceiling(H*z));
            if(frame==null||framePw!=pw||framePh!=ph){
                if(frame!=null)frame.Dispose();
                // PArgb matches the cache and the window buffer so both blits are fast opaque copies
                frame=new Bitmap(pw,ph,PixelFormat.Format32bppPArgb);framePw=pw;framePh=ph;
            }
            using(var g=Graphics.FromImage(frame)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.CompositingQuality=CompositingQuality.HighQuality;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                var c=EnsureCache(W,H);
                float off=f.showingLog?0f:(f.scrollable?-f.scrollY:0f);
                g.InterpolationMode=InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(c,new RectangleF(0,off*z,c.Width,c.Height),new RectangleF(0,0,c.Width,c.Height),GraphicsUnit.Pixel);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.ScaleTransform(z,z);
                PaintRail(g,H);
                if(f.showingLog)PaintLogs(g,W,H);else PaintDashboard(g,W,H);
                if(f.menuOpen)PaintMenu(g,W,H);
                else if(f.tipId!=""&&f.pressedId=="")PaintTooltip(g,W,H);
            }
            eg.InterpolationMode=InterpolationMode.NearestNeighbor;
            eg.PixelOffsetMode=PixelOffsetMode.Half;
            eg.CompositingQuality=CompositingQuality.HighSpeed;
            eg.CompositingMode=CompositingMode.SourceCopy;
            eg.DrawImage(frame,new Rectangle(0,0,pw,ph),0,0,pw,ph,GraphicsUnit.Pixel);
        }

        // ---------- backdrop: solid teal + flat tonal discs ----------
        void PaintBackdrop(Graphics g,float W,float H){
            var full=new RectangleF(0,0,W,H);
            using(var b=new SolidBrush(Pal.Bg))g.FillRectangle(b,full);
            using(var b=new SolidBrush(Pal.BgDeco0))g.FillEllipse(b,W*0.10f-330f,H*1.10f-330f,660f,660f);
            using(var b=new SolidBrush(Pal.BgDeco1))g.FillEllipse(b,W*0.96f-250f,H*0.06f-250f,500f,500f);
            using(var b=new SolidBrush(Pal.BgDeco1))g.FillEllipse(b,W*0.56f-150f,H*0.62f-150f,300f,300f);
        }

        // ---------- rail ----------
        void PaintRail(Graphics g,float H){
            var r=new RectangleF(0,0,RailW,H);
            using(var b=new SolidBrush(Pal.Rail))g.FillRectangle(b,r);
            using(var p=new Pen(Color.FromArgb(16,255,255,255),1f))g.DrawLine(p,RailW-0.5f,0,RailW-0.5f,H);
            PaintBrand(g,new RectangleF((RailW-40f)/2f,14f,40f,40f));
            using(var p=new Pen(Color.FromArgb(16,255,255,255),1f))g.DrawLine(p,22f,68f,RailW-22f,68f);
            NavButton(g,f.rDash,"dashboard","nav-dash",!f.showingLog);
            NavButton(g,f.rLogs,"logs","nav-logs",f.showingLog);
            // bottom status LED: flat dot that mirrors the real service state colour
            float lx=RailW/2f,ly=H-30f;
            Color sc=f.dStatusColor;
            using(var ring=Art.Round(new RectangleF(lx-14f,ly-14f,28f,28f),14f))
            using(var b=new SolidBrush(Color.FromArgb(18,255,255,255)))g.FillPath(b,ring);
            using(var b=new SolidBrush(sc))g.FillEllipse(b,lx-4.5f,ly-4.5f,9f,9f);
        }
        void PaintBrand(Graphics g,RectangleF r){
            using(var p=Art.Round(r,13f))using(var b=new SolidBrush(Pal.H("17B3A2")))g.FillPath(b,p);
            Art.Glyph(g,"stack",Color.White,22f,r.X+r.Width/2f,r.Y+r.Height/2f);
            // flat pink candy dot on the corner
            using(var b=new SolidBrush(Pal.H("FF9DBB")))g.FillEllipse(b,r.Right-9f,r.Y-2f,11f,11f);
            using(var b=new SolidBrush(Pal.Rail))g.FillEllipse(b,r.Right-6.6f,r.Y+0.4f,6.2f,6.2f);
        }
        void NavButton(Graphics g,RectangleF r,string key,string id,bool active){
            bool hover=f.hoverId==id,pressed=f.pressedId==id;
            if(active){
                using(var path=Art.Round(r,16f))using(var b=new SolidBrush(Pal.H("22B8A6")))g.FillPath(b,path);
                Art.Glyph(g,key,Color.White,24f,r.X+r.Width/2f,r.Y+r.Height/2f);
            } else {
                if(hover||pressed){
                    using(var path=Art.Round(r,16f))using(var b=new SolidBrush(Color.FromArgb(pressed?12:20,255,255,255)))g.FillPath(b,path);
                }
                Art.Glyph(g,key,Art.A(Pal.OnDarkMute,hover?255:205),23f,r.X+r.Width/2f,r.Y+r.Height/2f);
            }
        }

        // ---------- dashboard ----------
        void PaintDashboard(Graphics g,float W,float H){
            float off=f.scrollable?-f.scrollY:0f;
            var st=g.Save();
            g.TranslateTransform(0,off);
            PaintConfigRow(g);
            PaintHeader(g);
            PaintArena(g,f.rArena);
            PaintRate(g,f.rPre,"Prefill","pre",f.dPre,f.dPreState,f.dPreNote,f.preSamples,Pal.TealAccent);
            PaintRate(g,f.rDec,"Decode","dec",f.dDec,f.dDecState,f.dDecNote,f.decSamples,Pal.PlumAccent);
            PaintResources(g,f.rRes);
            PaintFooter(g,W,f.scrollable?f.contentH-24f:H-19f);
            g.Restore(st);
            if(f.scrollable)PaintPageScrollbar(g,W,H);
        }

        void PaintConfigRow(Graphics g){
            var pick=f.rPick;
            FlatTile(g,pick,14f,f.hoverId=="pick",f.pressedId=="pick","folder",Pal.H("FFB0CB"),20f);
            // preset pill
            var r=f.rPresets;
            bool hov=f.hoverId=="presets",press=f.pressedId=="presets";
            Color bg=f.menuOpen?Pal.SurfaceHi:hov?Pal.H("105C67"):press?Pal.H("0B4751"):Pal.Surface;
            using(var path=Art.Round(r,14f)){
                using(var b=new SolidBrush(bg))g.FillPath(b,path);
                using(var pen=new Pen(f.menuOpen?Art.A(Pal.Mint,150):Color.FromArgb(hov?26:14,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(r,0.5f),14f));
            }
            var ic=new RectangleF(r.X+10f,r.Y+(r.Height-26f)/2f,26f,26f);
            using(var p=Art.Round(ic,8f))using(var b=new SolidBrush(Color.FromArgb(36,Pal.Mint)))g.FillPath(b,p);
            Art.Glyph(g,"file",Pal.Mint,15f,ic.X+13f,ic.Y+13f);
            Font tf=Typo.Get(14f,Typo.Medium,f.scale);
            string name=f.presetsFileName;
            float tx=r.X+46f,maxW=r.Width-46f-40f,cy=r.Y+r.Height/2f;
            if(name=="")Art.TextClipped(g,"选择 JSON 配置文件",tf,Pal.OnDarkMute,tx,cy,maxW,false);
            else Art.TextClipped(g,name,tf,Pal.OnDark,tx,cy,maxW,false);
            var cc=new RectangleF(r.Right-32f,r.Y+(r.Height-26f)/2f,26f,26f);
            using(var p=Art.Round(cc,13f))using(var b=new SolidBrush(f.menuOpen?Art.A(Pal.Mint,46):Color.FromArgb(hov?28:14,255,255,255)))g.FillPath(b,p);
            Art.Vector(g,f.menuOpen?"chevron-up":"chevron",f.menuOpen?Pal.Mint:Art.A(Pal.OnDarkSoft,hov?255:215),cc.X+13f,cc.Y+13f,9f,1.8f);
            PaintBadge(g,f.rHead.Right,cy);
        }
        void PaintBadge(Graphics g,float right,float cy){
            if(f.dBadge=="")return;
            Font bf=Typo.Get(12.5f,Typo.Demibold,f.scale);
            float tw=Art.Width(g,f.dBadge,bf);
            bool icon=f.dBadgeKind>0;
            float pw=tw+(icon?46f:24f);
            var r=new RectangleF(right-pw,cy-15f,pw,30f);
            Color fill,ink;
            if(f.dBadgeKind==1){fill=Pal.Mint;ink=Pal.H("053B37");}
            else if(f.dBadgeKind==2){fill=Pal.Amber;ink=Pal.H("3E2A08");}
            else if(f.dBadgeKind==3){fill=Pal.Red;ink=Pal.H("3D0C16");}
            else {fill=Color.FromArgb(22,255,255,255);ink=Pal.OnDarkSoft;}
            using(var p=Art.Round(r,15f))using(var b=new SolidBrush(fill))g.FillPath(b,p);
            float tx=r.X+12f;
            if(f.dBadgeKind==1){Art.Vector(g,"check-circle",ink,tx+7f,cy,15f,1.8f);tx+=21f;}
            else if(f.dBadgeKind==2){
                using(var b=new SolidBrush(ink)){g.FillEllipse(b,tx+1f,cy-2.6f,5.2f,5.2f);g.FillEllipse(b,tx+8.5f,cy-2.6f,5.2f,5.2f);}
                tx+=21f;
            } else if(f.dBadgeKind==3){
                using(var pen=new Pen(ink,1.8f))g.DrawEllipse(pen,tx,cy-7.5f,15f,15f);
                using(var b=new SolidBrush(ink)){g.FillEllipse(b,tx+6.6f,cy-3.8f,1.9f,5.2f);g.FillEllipse(b,tx+6.6f,cy+3f,1.9f,1.9f);}
                tx+=21f;
            }
            Art.Text(g,f.dBadge,bf,ink,tx,Art.CenterBaseline(bf,cy));
        }
        // Flat icon tile: solid surface, hover/press shift tone only.
        void FlatTile(Graphics g,RectangleF r,float rad,bool hover,bool press,string key,Color glyph,float glyphSize){
            Color bg=press?Pal.H("0B4751"):hover?Pal.SurfaceHi:Pal.Surface;
            using(var path=Art.Round(r,rad)){
                using(var b=new SolidBrush(bg))g.FillPath(b,path);
                using(var pen=new Pen(Color.FromArgb(hover?26:14,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(r,0.5f),rad));
            }
            Art.Glyph(g,key,glyph,glyphSize,r.X+r.Width/2f,r.Y+r.Height/2f);
        }

        // ---------- header ----------
        void PaintHeaderBg(Graphics g,RectangleF r){
            float rad=24f;
            Art.Shadow(g,r,rad,18f,8f,Color.FromArgb(70,1,24,31));
            using(var path=Art.Round(r,rad)){
                using(var b=new SolidBrush(Pal.Surface))g.FillPath(b,path);
                var st=g.Save();g.SetClip(path,CombineMode.Intersect);
                // one flat tonal disc behind the action cluster
                using(var b2=new SolidBrush(Pal.SurfaceHi))g.FillEllipse(b2,r.Right-170f,r.Y-86f,250f,250f);
                g.Restore(st);
                using(var pen=new Pen(Color.FromArgb(18,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(r,0.5f),rad));
            }
        }
        void PaintHeader(Graphics g){
            var r=f.rHead;
            float pad=20f,rowCy=r.Y+33f;
            Font mf=Typo.Get(f.dModel=="准备启动"?20f:22f,Typo.Bold,f.scale);
            Font pf=Typo.Get(12.5f,Typo.Demibold,f.scale);
            string pill=f.dStatus;
            float pillW=13f+8f+7f+Art.Width(g,pill,pf)+13f;
            float maxModelW=Math.Max(60f,f.rDetail.X-14f-(r.X+pad)-pillW-12f);
            string model=Art.Ellipsis(g,f.dModel,mf,maxModelW);
            float mw=Art.Width(g,model,mf);
            Art.Text(g,model,mf,Color.White,r.X+pad,rowCy+mf.Size*0.36f);
            var pr=new RectangleF(r.X+pad+mw+12f,rowCy-13f,pillW,26f);
            Color sc=f.dStatusColor;
            if(sc.ToArgb()==Pal.OnDarkMute.ToArgb())sc=Pal.OnDarkSoft;
            using(var pp=Art.Round(pr,13f))using(var b=new SolidBrush(Art.A(sc,32)))g.FillPath(b,pp);
            using(var b=new SolidBrush(sc))g.FillEllipse(b,pr.X+13.5f,rowCy-3.5f,7f,7f);
            Art.Text(g,pill,pf,sc,pr.X+27f,rowCy+pf.Size*0.355f);
            ActionButton(g,f.rDetail,"detail","detail",f.canDetail,f.hoverId=="detail",f.pressedId=="detail");
            ActionButton(g,f.rStart,"play","start",f.canStart,f.hoverId=="start",f.pressedId=="start");
            ActionButton(g,f.rStop,"stop","stop",f.canStop,f.hoverId=="stop",f.pressedId=="stop");
            PaintSpecStrip(g,r);
            // hairline divider
            float dy=r.Y+100f;
            using(var pen=new Pen(Color.FromArgb(18,255,255,255),1f))g.DrawLine(pen,r.X+pad,dy,r.Right-pad,dy);
            // progress caption row
            float pcy=r.Y+113f;
            Font lf=Typo.Get(12.5f,Typo.Medium,f.scale),phf=Typo.Get(13f,Typo.Demibold,f.scale);
            Art.Text(g,"启动进度",lf,Pal.OnDarkMute,r.X+pad,Art.CenterBaseline(lf,pcy));
            Color pc=f.startupFailed?Pal.Red:f.startupReady?Pal.Mint:(f.startupStarted&&!f.startupCancelled&&!f.stopping)?Pal.Amber:Pal.OnDarkMute;
            float lx=r.X+pad+Art.Width(g,"启动进度",lf)+12f;
            float elW=Art.Width(g,f.startupBar.elapsed,lf);
            float phaseMax=r.Right-pad-elW-16f-lx;
            Art.TextClipped(g,f.startupBar.phase,phf,pc,lx,pcy,phaseMax,false);
            Art.Text(g,f.startupBar.elapsed,lf,Pal.OnDarkMute,r.Right-pad-elW,Art.CenterBaseline(lf,pcy));
            // flat progress bar
            var bar=new RectangleF(r.X+pad,r.Y+121f,r.Width-2f*pad,10f);
            using(var bp=Art.Round(bar,5f)){
                using(var tb=new SolidBrush(Pal.Field))g.FillPath(tb,bp);
                using(var ticks=new SolidBrush(Color.FromArgb(22,255,255,255))){
                    for(int i=1;i<4;i++)g.FillRectangle(ticks,bar.X+bar.Width*i/4f-0.5f,bar.Y+3f,1f,4f);
                }
                float frac=(float)Math.Max(0,Math.Min(1,f.startupBar.shown));
                if(frac>0.001f){
                    float fw=Math.Max(10f,bar.Width*frac);
                    Color fc=f.startupFailed?Pal.Red:f.startupReady?Pal.Mint:f.startupStarted&&!f.startupCancelled&&!f.stopping?Pal.Cyan:Pal.Mint;
                    using(var fp=Art.Round(new RectangleF(bar.X,bar.Y,fw,bar.Height),5f))
                    using(var fb=new SolidBrush(fc))g.FillPath(fb,fp);
                }
            }
        }
        void PaintSpecStrip(Graphics g,RectangleF r){
            var s=new RectangleF(r.X+20f,r.Y+62f,r.Width-40f,28f);
            using(var sp=Art.Round(s,9f))using(var b=new SolidBrush(Pal.H("0B4A55")))g.FillPath(b,sp);
            float x=s.X+12f,maxRight=s.Right-12f,cy=s.Y+s.Height/2f;
            string ep=f.dEndpoint??"",sm=f.dSummary??"";
            Font lab=Typo.Get(11.5f,Typo.Medium,f.scale),val=Typo.Get(12.5f,Typo.Demibold,f.scale),valSoft=Typo.Get(12f,Typo.Medium,f.scale);
            if(f.dBadgeKind==3){
                Color ec=Pal.Red;
                using(var pen=new Pen(ec,1.6f))g.DrawEllipse(pen,x,cy-6.5f,13f,13f);
                using(var b=new SolidBrush(ec)){g.FillEllipse(b,x+5.7f,cy-3.4f,1.8f,4.6f);g.FillEllipse(b,x+5.7f,cy+2.6f,1.8f,1.8f);}
                string err=ep=="配置不可用"?sm:(ep+"  ·  "+sm);
                Art.TextClipped(g,err,val,ec,x+20f,cy,maxRight-x-20f,false);
                return;
            }
            if(f.plan==null&&f.preview==null&&f.dBadgeKind==0){
                Color hc=Pal.OnDarkMute;
                using(var pen=new Pen(hc,1.5f))g.DrawEllipse(pen,x,cy-6.5f,13f,13f);
                using(var b=new SolidBrush(hc)){g.FillEllipse(b,x+5.6f,cy-3.4f,1.8f,4.6f);g.FillEllipse(b,x+5.6f,cy+2.6f,1.8f,1.8f);}
                Art.Text(g,"选择 JSON 文件或已保存的预设",valSoft,Pal.OnDarkSoft,x+20f,Art.CenterBaseline(valSoft,cy));
                return;
            }
            var segs=new List<string[]>();
            if(ep.StartsWith("目标  "))segs.Add(new[]{"目标",ep.Substring(4),"v"});
            else if(ep!="")segs.Add(new[]{"",ep,"v"});
            if(sm.StartsWith("预计参数"))segs.Add(new[]{"预计参数",sm.Substring(4).TrimStart(),"soft"});
            else if(sm!="")segs.Add(new[]{"",sm,"soft"});
            for(int i=0;i<segs.Count;i++){
                if(x>maxRight-30f)break;
                if(i>0){
                    using(var pen=new Pen(Color.FromArgb(34,255,255,255),1f))g.DrawLine(pen,x+10f,cy-6f,x+10f,cy+6f);
                    x+=21f;
                }
                string l=segs[i][0],v=segs[i][1];bool soft=segs[i][2]=="soft";
                if(l!=""){
                    Art.Text(g,l,lab,Pal.OnDarkMute,x,Art.CenterBaseline(lab,cy));
                    x+=Art.Width(g,l,lab)+8f;
                }
                Color vc=soft?Pal.OnDarkSoft:Pal.OnDark;
                Font vf=soft?valSoft:val;
                string fit=Art.Ellipsis(g,v,vf,maxRight-x);
                Art.Text(g,fit,vf,vc,x,Art.CenterBaseline(vf,cy));
                x+=Art.Width(g,fit,vf);
            }
        }
        void ActionButton(Graphics g,RectangleF r,string key,string id,bool enabled,bool hover,bool press){
            float rad=13f;
            bool primary=key=="play",danger=key=="stop";
            if(!enabled){
                using(var path=Art.Round(r,rad))using(var b=new SolidBrush(Color.FromArgb(16,255,255,255)))g.FillPath(b,path);
                Color hint=primary?Art.A(Pal.Mint,118):danger?Art.A(Pal.Rose,118):Art.A(Pal.OnDarkSoft,92);
                Art.Glyph(g,key,hint,key=="detail"?19f:18f,r.X+r.Width/2f,r.Y+r.Height/2f);
                return;
            }
            Color fill,ink;
            if(primary){fill=press?Pal.H("58D4AD"):hover?Pal.H("86F2D2"):Pal.Mint;ink=Pal.H("053B37");}
            else if(danger){fill=press?Pal.H("E2678C"):hover?Pal.H("FFAEC6"):Pal.H("F0789C");ink=Color.White;}
            else {fill=press?Pal.H("0F4D57"):hover?Pal.H("176873"):Pal.H("125B66");ink=Pal.OnDark;}
            var rr=new RectangleF(r.X,r.Y+(press?1f:0f),r.Width,r.Height);
            using(var path=Art.Round(rr,rad))using(var b=new SolidBrush(fill))g.FillPath(b,path);
            Art.Glyph(g,key,ink,key=="detail"?19f:18f,rr.X+rr.Width/2f,rr.Y+rr.Height/2f);
        }

        // ---------- flat candy cards ----------
        void CardShadow(Graphics g,RectangleF r,float rad){
            Art.Shadow(g,r,rad,14f,6f,Color.FromArgb(72,1,26,33));
        }
        void FlatCard(Graphics g,RectangleF r,float rad,Color fill){
            using(var path=Art.Round(r,rad))
            using(var b=new SolidBrush(fill))g.FillPath(b,path);
        }

        void PaintArenaBg(Graphics g,RectangleF r){
            FlatCard(g,r,22f,Pal.CardArena);


        }
        void PaintArena(Graphics g,RectangleF r){
            Font tf=Typo.Get(16.5f,Typo.Bold,f.scale);
            Art.Text(g,"Arena 内存",tf,Pal.Ink,r.X+62f,Art.CenterBaseline(tf,r.Y+31f));
            string raw=f.dArena??"—";string num=raw,unit="";
            int sp=raw.LastIndexOf(' ');
            if(sp>0){num=raw.Substring(0,sp);unit=raw.Substring(sp+1);}
            Font nf=Typo.Get(38f,Typo.Bold,f.scale),uf=Typo.Get(15f,Typo.Demibold,f.scale);
            float baseline=r.Y+r.Height-35f;
            if(num=="—")Art.Text(g,"—",nf,Pal.InkMute,r.X+18f,baseline);
            else{
                Art.Text(g,num,nf,Pal.Ink,r.X+18f,baseline);
                if(unit!="")Art.Text(g,unit,uf,Pal.InkSoft,r.X+18f+Art.Width(g,num,nf)+7f,baseline);
            }
            float pinCy=r.Y+r.Height-18f;
            if(f.dPin!=""){
                Font pf=Typo.Get(11.5f,Typo.Bold,f.scale);
                float pw=Math.Min(Art.Width(g,f.dPin,pf)+30f,Math.Max(80f,r.Width-32f-140f));
                var pr=new RectangleF(r.X+16f,pinCy-11f,pw,22f);
                using(var pp=Art.Round(pr,11f))using(var b=new SolidBrush(Pal.H("0F8F7E")))g.FillPath(b,pp);
                using(var b=new SolidBrush(Color.White))g.FillEllipse(b,pr.X+9f,pinCy-3f,6f,6f);
                Art.TextClipped(g,f.dPin,pf,Color.White,pr.X+20f,pinCy,pr.Width-28f,false);
            } else {
                Font pf=Typo.Get(11.5f,Typo.Bold,f.scale);
                string hint="等待模型加载";
                float pw=Art.Width(g,hint,pf)+24f;
                var pr=new RectangleF(r.X+16f,pinCy-11f,pw,22f);
                using(var pp=Art.Round(pr,11f))using(var b=new SolidBrush(Color.FromArgb(120,255,255,255)))g.FillPath(b,pp);
                Art.Text(g,hint,pf,Pal.InkSoft,pr.X+12f,Art.CenterBaseline(pf,pinCy));
            }
        }

        static Bitmap wingArtwork;
        static bool wingArtworkLoaded;
        static Bitmap LoadWingArtwork(){
            if(!wingArtworkLoaded){
                wingArtworkLoaded=true;
                using(var data=typeof(MonitorForm).Assembly.GetManifestResourceStream("StudioWing.png")){
                    if(data!=null){
                        using(var source=Image.FromStream(data))wingArtwork=new Bitmap(source);
                    }
                }
            }
            return wingArtwork;
        }

        void PaintWingArt(Graphics g,RectangleF arena,RectangleF pre,RectangleF dec){
            var im=LoadWingArtwork();
            if(im==null){PaintArenaArt(g,arena);return;}
            RectangleF union=RectangleF.Union(arena,RectangleF.Union(pre,dec));
            bool stacked=Math.Abs(pre.Top-dec.Top)>1f;
            float height=stacked?Math.Max(union.Width*1.08f,union.Height*0.83f):
                 Math.Max(union.Height*1.15f,union.Width*0.90f);
            float iw=height*im.Width/im.Height;
            float x=union.Left+union.Width*(stacked?0.21f:0.27f);
            float y=union.Top-height*(stacked?0.11f:0.055f);
            using(var clip=new GraphicsPath(FillMode.Winding))
            using(var a=Art.Round(arena,22f))using(var p=Art.Round(pre,20f))using(var d=Art.Round(dec,20f)){
                clip.AddPath(a,false);clip.AddPath(p,false);clip.AddPath(d,false);
                var st=g.Save();
                try{
                    g.SetClip(clip,CombineMode.Intersect);
                    using(var attr=new ImageAttributes()){
                        attr.SetWrapMode(WrapMode.TileFlipXY);
                        attr.SetColorMatrix(new ColorMatrix{Matrix33=0.64f});
                        g.DrawImage(im,new[]{new PointF(x,y),new PointF(x+iw,y),new PointF(x,y+height)},
                              new RectangleF(0,0,im.Width,im.Height),GraphicsUnit.Pixel,attr);
                    }
                    // A soft ink-safe zone on the readout side; the image stays continuous.
                    using(var dc=Art.Round(dec,20f)){
                        var veilState=g.Save();
                        g.SetClip(dc,CombineMode.Intersect);
                        var veil=new RectangleF(dec.Left,dec.Top,dec.Width*0.78f,dec.Height);
                        using(var brush=new LinearGradientBrush(veil,Color.FromArgb(105,Pal.CardDec),Color.FromArgb(0,Pal.CardDec),0f))
                            g.FillRectangle(brush,veil);
                        g.Restore(veilState);
                    }
                } finally {g.Restore(st);}
            }
        }

        void PaintCardBadges(Graphics g,RectangleF arena,RectangleF pre,RectangleF dec){
            Art.IconChip(g,new RectangleF(arena.X+16f,arena.Y+13f,36f,36f),11f,"stack",Pal.H("DE4F88"),Color.White,20f);
            Art.IconChip(g,new RectangleF(pre.X+14f,pre.Y+11f,34f,34f),10.5f,"pre",Pal.H("0F9E8C"),Color.White,19f);
            Art.IconChip(g,new RectangleF(dec.X+14f,dec.Y+11f,34f,34f),10.5f,"dec",Pal.H("8F52D4"),Color.White,19f);
        }

        void PaintArenaArt(Graphics g,RectangleF card){
            float ms=116f;
            float mx=card.Right-12f-ms,my=card.Y+(card.Height-ms)/2f;
            float cx=mx+ms*0.5f,cy=my+ms*0.5f;
            // flat tonal disc + sparkles behind the sticker
            using(var b=new SolidBrush(Color.FromArgb(92,255,255,255)))g.FillEllipse(b,cx-52f,cy-52f,104f,104f);
            Art.Star(g,cx-60f,cy-38f,6.5f,Color.FromArgb(235,255,255,255));
            Art.Star(g,cx+54f,cy-44f,5f,Color.FromArgb(215,255,255,255));
            Art.Star(g,cx-46f,cy+36f,4f,Color.FromArgb(195,255,255,255));
            Art.Mascot(g,new RectangleF(mx,my,ms,ms));
        }

        void PaintRateBg(Graphics g,RectangleF r,bool pre){
            if(pre){
                FlatCard(g,r,20f,Pal.CardPre);
                using(var clip=Art.Round(r,20f)){
                    var st=g.Save();g.SetClip(clip,CombineMode.Intersect);
                    using(var b=new SolidBrush(Color.FromArgb(52,255,255,255)))g.FillEllipse(b,r.Right-44f,r.Bottom-38f,104f,104f);
                    g.Restore(st);
                }

            } else {
                FlatCard(g,r,20f,Pal.CardDec);
                using(var clip=Art.Round(r,20f)){
                    var st=g.Save();g.SetClip(clip,CombineMode.Intersect);
                    using(var b=new SolidBrush(Color.FromArgb(46,255,255,255)))g.FillEllipse(b,r.Right-56f,r.Bottom-30f,96f,96f);
                    g.Restore(st);
                }

            }
        }
        void PaintRate(Graphics g,RectangleF r,string title,string key,string value,string state,string note,List<double> samples,Color accent){
            Font tf=Typo.Get(16f,Typo.Bold,f.scale);
            Art.Text(g,title,tf,Pal.Ink,r.X+56f,Art.CenterBaseline(tf,r.Y+28f));
            // state pill: solid accent for live, tonal neutral otherwise
            bool live=state=="实时";
            Font sf=Typo.Get(11f,Typo.Bold,f.scale);
            float dotW=live?9f:0f;
            float sw=Art.Width(g,state,sf);float pw=sw+dotW+18f;
            var pr=new RectangleF(r.Right-14f-pw,r.Y+28f-11f,pw,22f);
            if(live){
                using(var pp=Art.Round(pr,11f))using(var b=new SolidBrush(accent))g.FillPath(b,pp);
                using(var b=new SolidBrush(Color.White))g.FillEllipse(b,pr.X+8f,pr.Y+8f,6f,6f);
                Art.Text(g,state,sf,Color.White,pr.X+9f+dotW,pr.Y+11f+sf.Size*0.355f);
            } else {
                using(var pp=Art.Round(pr,11f))using(var b=new SolidBrush(Color.FromArgb(24,60,24,48)))g.FillPath(b,pp);
                Color sc=state=="上次请求"?Pal.InkSoft:Pal.InkSoft;
                Art.Text(g,state,sf,sc,pr.X+9f,pr.Y+11f+sf.Size*0.355f);
            }
            // number
            string num=value,unit="";
            int sp=value.LastIndexOf(' ');
            if(sp>0){num=value.Substring(0,sp);unit=value.Substring(sp+1);}
            Font nf=Typo.Get(31f,Typo.Bold,f.scale),uf=Typo.Get(13.5f,Typo.Bold,f.scale);
            float baseline=r.Y+91f;
            if(num=="—")Art.Text(g,"—",nf,Pal.InkMute,r.X+16f,baseline);
            else{
                Art.Text(g,num,nf,Pal.Ink,r.X+16f,baseline);
                if(unit!="")Art.Text(g,unit,uf,Pal.InkSoft,r.X+16f+Art.Width(g,num,nf)+6f,baseline);
            }
            Font nf2=Typo.Get(11.5f,Typo.Bold,f.scale);
            if(note!=""){
                var parts=note.Split(new[]{'\n'},2);
                Art.TextClipped(g,parts[0],nf2,Pal.InkSoft,r.X+16f,r.Y+109f,r.Width-32f,false);
                if(parts.Length>1)
                    Art.TextClipped(g,parts[1],nf2,Pal.InkSoft,r.X+16f,r.Y+125f,r.Width-32f,false);
            }else if(num=="—"){
                Art.Text(g,"启动并完成请求后显示速率",nf2,Pal.H("563249"),r.X+16f,Art.CenterBaseline(nf2,r.Y+109f));
            }
            if(samples!=null&&samples.Count>=2&&r.Height>=155f){
                var sr=new RectangleF(r.X+16f,r.Y+138f,r.Width-32f,Math.Max(10f,r.Height-138f-9f));
                Art.Sparkline(g,sr,samples,accent);
            }

        }

        void PaintResourcesBg(Graphics g,RectangleF r){
            FlatCard(g,r,22f,Pal.CardRes);
            Art.IconChip(g,new RectangleF(r.X+16f,r.Y+12f,36f,36f),11f,"pulse",Pal.H("E4507A"),Color.White,20f);
            float d1=r.Y+54f,d2=r.Y+196f;
            using(var pen=new Pen(Color.FromArgb(30,120,40,80),1f)){
                g.DrawLine(pen,r.X+16f,d1,r.Right-16f,d1);
                g.DrawLine(pen,r.X+16f,d2,r.Right-16f,d2);
                g.DrawLine(pen,r.X+r.Width/2f,r.Y+152f,r.X+r.Width/2f,r.Y+186f);
                g.DrawLine(pen,r.X+136f,d2+10f,r.X+136f,r.Bottom-18f);
            }
        }
        void PaintResources(Graphics g,RectangleF r){
            Font df=Typo.Get(11.5f,Typo.Bold,f.scale);
            string dev=Art.Ellipsis(g,f.dDevice,df,Math.Max(40f,r.Width-62f-16f-118f));
            float dw=Art.Width(g,dev,df);
            Art.Text(g,dev,df,Pal.InkSoft,r.Right-16f-dw,Art.CenterBaseline(df,r.Y+30f));
            using(var b=new SolidBrush(Pal.H("E4507A")))g.FillEllipse(b,r.Right-16f-dw-12f,r.Y+30f-2.6f,5.2f,5.2f);
            float x=r.X+16f,w=r.Width-32f;
            float r1=r.Y+74f,b1=r.Y+88f,r2=r.Y+116f,b2=r.Y+130f,r3=r.Y+158f,b3=r.Y+172f;
            ResRow(g,x,w,r1,b1,"显存","VRAM",f.dVram,f.sVram,Pal.H("A94BC9"));
            ResRow(g,x,w,r2,b2,"内存","RAM",f.dRam,f.sRam,Pal.H("3B86CF"));
            float colGap=28f,colW=(w-colGap)/2f;
            ResRow(g,x,colW,r3,b3,"GPU 负载","",f.dGpu,f.sGpu,Pal.H("14A58F"));
            ResRow(g,x+colW+colGap,colW,r3,b3,"CPU 负载","",f.dCpu,f.sCpu,Pal.H("E45A7C"));
            // bottom: temperature + disk
            float bot=r.Y+216f;
            Font lf=Typo.Get(12.5f,Typo.Bold,f.scale);
            Art.Text(g,"GPU 温度",lf,Pal.InkSoft,x,Art.CenterBaseline(lf,bot));
            string tval=f.dTemp??"—";string tnum=tval,tunit="";
            int ts=tval.LastIndexOf(' ');
            if(ts>0){tnum=tval.Substring(0,ts);tunit=tval.Substring(ts+1);}
            Font nf=Typo.Get(25f,Typo.Bold,f.scale),uf=Typo.Get(12f,Typo.Bold,f.scale);
            float tb=r.Y+258f;
            if(tnum=="—")Art.Text(g,"—",nf,Pal.InkMute,x,tb);
            else{
                Art.Text(g,tnum,nf,Pal.Ink,x,tb);
                if(tunit!="")Art.Text(g,tunit,uf,Pal.InkSoft,x+Art.Width(g,tnum,nf)+5f,tb);
            }
            float dx=r.X+152f,dw2=r.Width-152f-16f;
            Font hf=Typo.Get(12.5f,Typo.Bold,f.scale);
            Art.Text(g,"磁盘 MB/s",hf,Pal.Ink,dx,Art.CenterBaseline(hf,bot));
            double lastR=Double.NaN,lastW=Double.NaN;
            if(f.diskPoints.Count>0){lastR=f.diskPoints[f.diskPoints.Count-1].read;lastW=f.diskPoints[f.diskPoints.Count-1].write;}
            string rs="读 "+(Double.IsNaN(lastR)?"—":lastR.ToString("0.00",CultureInfo.InvariantCulture));
            string ws="写 "+(Double.IsNaN(lastW)?"—":lastW.ToString("0.00",CultureInfo.InvariantCulture));
            Font gf=Typo.Get(11.5f,Typo.Bold,f.scale);
            float gx=r.Right-16f;
            float ww=Art.Width(g,ws,gf);
            Art.Text(g,ws,gf,Pal.H("902843"),gx-ww,Art.CenterBaseline(gf,bot));
            using(var b=new SolidBrush(Pal.H("E2547A")))g.FillEllipse(b,gx-ww-11f,bot-2.6f,5.2f,5.2f);
            float rw=Art.Width(g,rs,gf);
            float rx=gx-ww-12f-6f-rw;
            Art.Text(g,rs,gf,Pal.H("116256"),rx,Art.CenterBaseline(gf,bot));
            using(var b=new SolidBrush(Pal.H("119485")))g.FillEllipse(b,rx-11f,bot-2.6f,5.2f,5.2f);
            var cr=new RectangleF(dx,r.Y+232f,dw2,r.Bottom-16f-(r.Y+232f));
            if(cr.Height>10f)PaintDiskChart(g,cr,f.diskPoints);
        }
        void ResRow(Graphics g,float x,float w,float cy,float barY,string cn,string en,string value,float frac,Color fill){
            Font lf=Typo.Get(13.5f,Typo.Bold,f.scale);
            Art.Text(g,cn,lf,Pal.Ink,x,Art.CenterBaseline(lf,cy));
            if(en!=""){
                Font ef=Typo.Get(10.5f,Typo.Bold,f.scale);
                Art.Text(g,en,ef,Pal.InkSoft,x+Art.Width(g,cn,lf)+7f,Art.CenterBaseline(ef,cy+0.6f));
            }
            Font vf=Typo.Get(13.5f,Typo.Bold,f.scale);
            string v=Art.Ellipsis(g,value,vf,w*0.68f);
            Art.Text(g,v,vf,Pal.InkValue,x+w-Art.Width(g,v,vf),Art.CenterBaseline(vf,cy));
            var bar=new RectangleF(x,barY,w,10f);
            using(var tp=Art.Round(bar,5f))using(var tb=new SolidBrush(Color.FromArgb(140,255,255,255)))g.FillPath(tb,tp);
            float fr=Math.Max(0f,Math.Min(1f,frac));
            if(fr>0.004f){
                float fw=Math.Max(10f,w*fr);
                using(var fp=Art.Round(new RectangleF(x,barY,fw,10f),5f))using(var fb=new SolidBrush(fill))g.FillPath(fb,fp);
            }
        }
        void PaintDiskChart(Graphics g,RectangleF r,List<DiskPoint> pts){
            using(var gp=new Pen(Color.FromArgb(26,120,40,80),1f)){
                for(int i=1;i<=3;i++)g.DrawLine(gp,r.Left,r.Y+r.Height*i/4f,r.Right,r.Y+r.Height*i/4f);
            }
            if(pts.Count<2){
                Font ef=Typo.Get(11f,Typo.Bold,f.scale);
                string s="等待磁盘采样";
                Art.Text(g,s,ef,Pal.InkSoft,r.X+(r.Width-Art.Width(g,s,ef))/2f,Art.CenterBaseline(ef,r.Y+r.Height/2f));
                return;
            }
            double peak=1.0;
            foreach(var p in pts){
                if(!Double.IsNaN(p.read))peak=Math.Max(peak,p.read);
                if(!Double.IsNaN(p.write))peak=Math.Max(peak,p.write);
            }
            double scale=Math.Min(10000.0,Math.Max(1.0,Math.Ceiling(peak*1.2)));
            Series(g,r,pts,scale,true,Pal.H("119485"));
            Series(g,r,pts,scale,false,Pal.H("E2547A"));
        }
        void Series(Graphics g,RectangleF r,List<DiskPoint> pts,double scale,bool reading,Color c){
            int n=pts.Count;if(n<2)return;
            var seg=new List<PointF>();
            PointF last=PointF.Empty;bool hasLast=false;
            Action flush=()=>{
                if(seg.Count==0)return;
                if(seg.Count==1){
                    using(var b=new SolidBrush(c))g.FillEllipse(b,seg[0].X-2f,seg[0].Y-2f,4f,4f);
                    seg.Clear();return;
                }
                using(var path=new GraphicsPath()){
                    path.AddCurve(seg.ToArray(),0.45f);
                    using(var area=(GraphicsPath)path.Clone()){
                        area.AddLine(seg[seg.Count-1],new PointF(seg[seg.Count-1].X,r.Bottom));
                        area.AddLine(new PointF(seg[seg.Count-1].X,r.Bottom),new PointF(seg[0].X,r.Bottom));
                        area.CloseFigure();
                        using(var b=new SolidBrush(Art.A(c,22)))g.FillPath(b,area);
                    }
                    using(var pen=new Pen(c,2.3f)){pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;g.DrawPath(pen,path);}
                }
                seg.Clear();
            };
            for(int i=0;i<n;i++){
                double v=reading?pts[i].read:pts[i].write;
                if(Double.IsNaN(v)||Double.IsInfinity(v)){flush();continue;}
                float x=r.X+r.Width*i/(n-1);
                float y=r.Bottom-4f-(float)(Math.Min(scale,v)/scale)*(r.Height-8f);
                var p=new PointF(x,y);
                seg.Add(p);last=p;hasLast=true;
            }
            flush();
            if(hasLast){
                using(var b=new SolidBrush(Color.White))g.FillEllipse(b,last.X-4.6f,last.Y-4.6f,9.2f,9.2f);
                using(var b=new SolidBrush(c))g.FillEllipse(b,last.X-2.8f,last.Y-2.8f,5.6f,5.6f);
            }
        }

        void PaintFooter(Graphics g,float W,float cy){
            float x0=RailW+20f,x1=W-20f;
            Font f1=Typo.Get(12f,Typo.Medium,f.scale),f2=Typo.Get(11.5f,Typo.Regular,f.scale);
            bool running=f.live!=null;
            if(f.dFooter=="配置路径"){
                Art.Glyph(g,"folder",Pal.H("FFB0CB"),14f,x0+7f,cy);
                Art.Text(g,"配置路径",f1,Pal.OnDarkSoft,x0+20f,Art.CenterBaseline(f1,cy));
            } else {
                Color dot=running?Pal.Mint:(f.plan==null?Art.A(Pal.OnDarkMute,200):Pal.Amber);
                using(var b=new SolidBrush(dot))g.FillEllipse(b,x0+1f,cy-3f,6f,6f);
                Art.TextClipped(g,f.dFooter,f1,Pal.OnDarkSoft,x0+15f,cy,Math.Max(60f,x1-x0-15f-(f.dPath!=""&&!running?260f:0f)),false);
            }
            if(!running&&f.dPath!=""){
                string p=f.dPath;float maxW=(x1-x0)*0.5f;
                string fit=Art.Ellipsis(g,p,f2,maxW);
                float tw=Art.Width(g,fit,f2);
                Art.Glyph(g,"folder",Pal.OnDarkMute,13f,x1-tw-10f,cy);
                Art.Text(g,fit,f2,Pal.OnDarkMute,x1-tw,Art.CenterBaseline(f2,cy));
            }
        }
        void PaintPageScrollbar(Graphics g,float W,float H){
            float max=Math.Max(1f,f.contentH-H+8f);
            float thumbH=Math.Max(36f,H*H/(f.contentH+8f));
            float y=8f+(H-16f-thumbH)*(f.scrollY/max);
            using(var b=new SolidBrush(Color.FromArgb(70,255,255,255)))g.FillPath(b,Art.Round(new RectangleF(W-8f,y,4f,thumbH),2f));
        }

        // ---------- menu ----------
        void PaintMenu(Graphics g,float W,float H){
            var r=f.rMenu;
            Art.Shadow(g,r,16f,18f,8f,Color.FromArgb(96,1,22,28));
            using(var path=Art.Round(r,16f)){
                using(var b=new SolidBrush(Pal.Panel))g.FillPath(b,path);
                using(var pen=new Pen(Color.FromArgb(20,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(r,0.5f),16f));
            }
            int n=f.presetRows.Count;
            Font hf=Typo.Get(11f,Typo.Demibold,f.scale);
            Art.Text(g,"已保存的预设",hf,Pal.OnDarkMute,r.X+16f,Art.CenterBaseline(hf,r.Y+19f));
            string cnt=n.ToString()+" 项";
            Font cf=Typo.Get(10.5f,Typo.Medium,f.scale);
            Art.Text(g,cnt,cf,Pal.OnDarkMute,r.Right-16f-Art.Width(g,cnt,cf),Art.CenterBaseline(cf,r.Y+19f));
            using(var pen=new Pen(Color.FromArgb(18,255,255,255),1f))g.DrawLine(pen,r.X+12f,r.Y+32f,r.Right-12f,r.Y+32f);
            if(n==0){
                Art.Text(g,"选择 JSON 后自动保存预设",hf,Pal.OnDarkMute,r.X+16f,Art.CenterBaseline(hf,r.Y+32f+(r.Height-32f)/2f));
                return;
            }
            int from=f.menuScroll,to=Math.Min(n,f.menuScroll+f.menuVisible);
            for(int i=from;i<to;i++){
                var row=f.presetRows[i];RectangleF rr=f.MenuRowRect(i);bool hov=f.menuHover==i;
                if(row.current){
                    using(var p=Art.Round(rr,10f))using(var b=new SolidBrush(Color.FromArgb(30,Pal.Mint)))g.FillPath(b,p);
                    using(var p=Art.Round(new RectangleF(rr.X+3f,rr.Y+11f,3f,18f),1.5f))using(var b=new SolidBrush(Pal.Mint))g.FillPath(b,p);
                } else if(hov){
                    using(var p=Art.Round(rr,10f))using(var b=new SolidBrush(Color.FromArgb(20,255,255,255)))g.FillPath(b,p);
                }
                Font nf=Typo.Get(13f,row.current?Typo.Demibold:Typo.Medium,f.scale);
                string label=(row.exists?"":"[失效] ")+row.name;
                Color nc=!row.exists?Art.A(Pal.OnDarkMute,150):row.current?Pal.Mint:Pal.OnDark;
                Art.TextClipped(g,label,nf,nc,rr.X+14f,rr.Y+20f,rr.Width-14f-58f,false);
                if(row.current)Art.Vector(g,"check",Pal.Mint,rr.Right-50f,rr.Y+20f,10f,1.8f);
                RectangleF del=new RectangleF(rr.Right-34f,rr.Y+6f,28f,28f);
                bool dh=hov&&del.Contains(f.mouse);
                if(dh)using(var p=Art.Round(del,8f))using(var b=new SolidBrush(Color.FromArgb(52,255,120,160)))g.FillPath(b,p);
                Art.Glyph(g,"trash",dh?Pal.H("FFC0D3"):Art.A(Pal.OnDarkMute,dh?255:200),16f,del.X+14f,del.Y+14f);
            }
            if(n>f.menuVisible){
                float trackH=r.Height-32f-12f;
                float thumbH=Math.Max(24f,trackH*f.menuVisible/n);
                float y=r.Y+38f+(trackH-thumbH)*(f.menuScroll/(float)Math.Max(1,n-f.menuVisible));
                using(var b=new SolidBrush(Color.FromArgb(70,255,255,255)))g.FillPath(b,Art.Round(new RectangleF(r.Right-7f,y,3f,thumbH),1.5f));
            }
        }

        // ---------- tooltip ----------
        void PaintTooltip(Graphics g,float W,float H){
            string text=f.TipOf(f.tipId);
            if(String.IsNullOrEmpty(text))return;
            RectangleF anchor=f.RectOf(f.tipId);
            if(anchor.Width<=0)return;
            Font tf=Typo.Get(12f,Typo.Demibold,f.scale);
            Font pf=Typo.Get(11f,Typo.Regular,f.scale);
            string[] raw=text.Replace("\r","").Split('\n');
            float maxW=Math.Min(330f,Math.Max(120f,W-40f));
            var lines=new List<string>();var fonts=new List<Font>();
            for(int i=0;i<raw.Length;i++){
                Font ff=i==0?tf:pf;
                string l=Art.Ellipsis(g,raw[i],ff,maxW-24f);
                if(l!=""){lines.Add(l);fonts.Add(ff);}
            }
            if(lines.Count==0)return;
            float tw=0f,bh=14f;
            for(int i=0;i<lines.Count;i++){tw=Math.Max(tw,Art.Width(g,lines[i],fonts[i]));bh+=i==0?18f:16f;}
            float bw=tw+24f;
            float bx=anchor.X+anchor.Width/2f-bw/2f;
            bx=Math.Max(8f,Math.Min(W-8f-bw,bx));
            bool below=true;
            float by=anchor.Bottom+11f;
            if(by+bh>H-6f){below=false;by=anchor.Y-11f-bh;}
            if(by<6f)by=6f;
            var br=new RectangleF(bx,by,bw,bh);
            Art.Shadow(g,br,10f,12f,5f,Color.FromArgb(90,1,18,24));
            float ax=Math.Max(br.X+14f,Math.Min(br.Right-14f,anchor.X+anchor.Width/2f));
            using(var cp=new GraphicsPath()){
                if(below)cp.AddPolygon(new[]{new PointF(ax-7.5f,br.Y+1.5f),new PointF(ax+7.5f,br.Y+1.5f),new PointF(ax,br.Y-6f)});
                else cp.AddPolygon(new[]{new PointF(ax-7.5f,br.Bottom-1.5f),new PointF(ax+7.5f,br.Bottom-1.5f),new PointF(ax,br.Bottom+6f)});
                using(var cb=new SolidBrush(Pal.H("FFE1EC")))g.FillPath(cb,cp);
            }
            using(var p=Art.Round(br,10f)){
                using(var b=new SolidBrush(Pal.H("FFE1EC")))g.FillPath(b,p);
                using(var pen=new Pen(Color.FromArgb(190,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(br,0.5f),10f));
            }
            float ly=br.Y+7f;
            for(int i=0;i<lines.Count;i++){
                float lh=i==0?18f:16f;
                Art.Text(g,lines[i],fonts[i],i==0?Pal.H("33162D"):Pal.H("7B4A6B"),br.X+12f,ly+lh/2f+fonts[i].Size*0.355f);
                ly+=lh;
            }
        }

        // ---------- logs ----------
        void PaintLogs(Graphics g,float W,float H){
            float x0=f.rLogWell.X,x1=f.rLogWell.Right;
            using(var p=Art.Round(new RectangleF(x0,14f,36f,36f),11f))using(var b=new SolidBrush(Pal.Surface))g.FillPath(b,p);
            Art.Glyph(g,"logs",Pal.Mint,18f,x0+18f,32f);
            Font hf=Typo.Get(19f,Typo.Bold,f.scale);
            Color hc=f.logHeadingFlash?(f.logFlashKind==1?Pal.Mint:f.logFlashKind==2?Pal.Red:Pal.OnDark):Pal.OnDark;
            Art.Text(g,f.logHeadingText,hf,hc,x0+48f,Art.CenterBaseline(hf,32f));
            // action buttons
            LogIconButton(g,f.rLogCopy,"copy",f.hoverId=="copy",f.pressedId=="copy",Pal.H("FFB0CB"));
            LogIconButton(g,f.rLogClear,"clear",f.hoverId=="clear",f.pressedId=="clear",Pal.OnDarkSoft);
            // follow toggle inside a flat capsule
            var fr=f.rLogFollow;bool fh=f.hoverId=="follow";
            using(var fp=Art.Round(fr,12f)){
                using(var b=new SolidBrush(fh?Pal.SurfaceHi:Pal.Surface))g.FillPath(b,fp);
                using(var pen=new Pen(Color.FromArgb(fh?24:12,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(fr,0.5f),12f));
            }
            Font ff=Typo.Get(12.5f,Typo.Medium,f.scale);
            Art.Text(g,"自动滚动",ff,f.follow?Pal.OnDark:Pal.OnDarkSoft,fr.X+14f,Art.CenterBaseline(ff,fr.Y+fr.Height/2f));
            float sw=36f,sh=20f;var sr=new RectangleF(fr.Right-sw-8f,fr.Y+(fr.Height-sh)/2f,sw,sh);
            using(var sp=Art.Round(sr,sh/2f)){
                using(var b=new SolidBrush(f.follow?Pal.Mint:Color.FromArgb(40,255,255,255)))g.FillPath(b,sp);
                float kx=f.follow?sr.Right-18f:sr.X+2f;
                using(var kb=new SolidBrush(f.follow?Color.White:Pal.OnDarkSoft))g.FillEllipse(kb,kx,sr.Y+2f,16f,16f);
            }
            // well
            var w=f.rLogWell;
            using(var wp=Art.Round(w,18f)){
                using(var wb=new SolidBrush(Pal.Well))g.FillPath(wb,wp);
                var st=g.Save();g.SetClip(wp,CombineMode.Intersect);
                PaintLogContent(g,w);
                g.Restore(st);
                using(var pen=new Pen(Color.FromArgb(14,255,255,255),1f))g.DrawPath(pen,Art.Round(Art.Inset(w,0.5f),18f));
            }
        }
        void LogIconButton(Graphics g,RectangleF r,string key,bool hover,bool press,Color glyph){
            if(hover||press){
                using(var p=Art.Round(r,11f))using(var b=new SolidBrush(Color.FromArgb(press?16:24,255,255,255)))g.FillPath(b,p);
            }
            Art.Glyph(g,key,hover?Pal.OnDark:Art.A(glyph,230),18f,r.X+r.Width/2f,r.Y+r.Height/2f);
        }
        void PaintLogContent(Graphics g,RectangleF w){
            Font font=Typo.Get(12.5f,Typo.Regular,f.scale);
            float lineH=23f,padX=18f,padTop=12f,padBottom=12f;
            float tsW=Art.Width(g,"00:00:00.000",font)+16f;
            float textW=Math.Max(80f,w.Width-padX*2f-tsW-10f);
            f.EnsureLogRows(g,font,textW);
            float viewH=w.Height-padTop-padBottom;
            float totalH=f.logRows.Count*lineH;
            f.logViewH=viewH;f.logTotalH=totalH;f.logMaxScroll=Math.Max(0f,totalH-viewH);
            f.logThumbH=Math.Max(30f,viewH*viewH/Math.Max(viewH,totalH));
            if(f.follow&&f.logPinnedBottom)f.logScroll=f.logMaxScroll;
            if(f.logScroll>f.logMaxScroll)f.logScroll=f.logMaxScroll;
            if(f.logScroll<0)f.logScroll=0;
            f.logThumbY=w.Y+8f+(viewH-16f-f.logThumbH)*(f.logMaxScroll<=0?0f:f.logScroll/f.logMaxScroll);
            if(f.logRows.Count==0){
                float cx=w.X+w.Width/2f,cy=w.Y+w.Height/2f;
                using(var p=Art.Round(new RectangleF(cx-27f,cy-72f,54f,54f),18f))using(var b=new SolidBrush(Color.FromArgb(20,255,255,255)))g.FillPath(b,p);
                Art.Glyph(g,"logs",Art.A(Pal.Mint,235),24f,cx,cy-45f);
                Font ef=Typo.Get(14.5f,Typo.Demibold,f.scale);
                string s="暂无日志";float sw=Art.Width(g,s,ef);
                Art.Text(g,s,ef,Pal.OnDark,cx-sw/2f,Art.CenterBaseline(ef,cy+2f));
                Font sf=Typo.Get(12f,Typo.Regular,f.scale);
                string s2="启动服务后，引擎输出会显示在这里";float sw2=Art.Width(g,s2,sf);
                Art.Text(g,s2,sf,Pal.OnDarkMute,cx-sw2/2f,Art.CenterBaseline(sf,cy+26f));
                return;
            }
            int first=(int)Math.Floor(f.logScroll/lineH);
            int last=Math.Min(f.logRows.Count-1,(int)Math.Ceiling((f.logScroll+viewH)/lineH));
            for(int i=Math.Max(0,first);i<=last;i++){
                var row=f.logRows[i];
                float y=w.Y+padTop+i*lineH-f.logScroll;
                float baseY=y+lineH/2f+font.Size*0.355f;
                bool err=row.text.IndexOf("错误")>=0||row.text.IndexOf("失败")>=0||row.text.IndexOf("Error")>=0||row.text.IndexOf("error")>=0;
                bool ok=!err&&(row.text.IndexOf("就绪")>=0||row.text.IndexOf("已停止")>=0);
                if(err||ok){
                    using(var p=Art.Round(new RectangleF(w.X+8f,y+1.5f,w.Width-16f,lineH-3f),7f))
                    using(var b=new SolidBrush(ok?Color.FromArgb(26,Pal.Mint):Color.FromArgb(30,Pal.Red)))g.FillPath(b,p);
                }
                if(row.time!=null&&row.time!=""){
                    Art.Text(g,row.time,font,ok?Pal.H("6CC9B6"):err?Pal.H("D98E9E"):Pal.H("639FA6"),w.X+padX,baseY);
                }
                Color tc=err?Pal.H("FFB6C2"):ok?Pal.H("A9F6D9"):Pal.H("E0F3F1");
                Art.Text(g,row.text,font,tc,w.X+padX+tsW,baseY);
            }
            if(f.logMaxScroll>0){
                bool hot=f.hoverId=="logbar"||f.draggingThumb;
                using(var b=new SolidBrush(Color.FromArgb(hot?90:46,255,255,255)))
                    g.FillPath(b,Art.Round(new RectangleF(w.Right-10f,f.logThumbY,5f,f.logThumbH),2.5f));
            }
        }
    }
}
