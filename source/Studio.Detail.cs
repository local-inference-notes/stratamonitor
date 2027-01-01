using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

// Secondary dialog that shows the planned / actual launch command and env diff.
// Flat candy styling to match the main stage; custom scrollbar replaces the classic grey one.
class DetailForm : Form {
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetScrollInfo(IntPtr hWnd,int bar,ref SCROLLINFO si);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
    [StructLayout(LayoutKind.Sequential)] struct SCROLLINFO{public uint cbSize,fMask;public int nMin,nMax;public uint nPage;public int nPos,nTrackPos;}
    const int WM_VSCROLL=0x115,SB_THUMBTRACK=5,SB_VERT=1,EM_SETMARGINS=0xD3,EC_RIGHTMARGIN=0x2,EC_LEFTMARGIN=0x1;
    const uint SIF_ALL=0x17;

    readonly Packet plan,actual;readonly int pid;
    readonly Panel well;readonly RichTextBox box;
    int tab; // 0 = actual (running), 1 = plan
    RectangleF rTab0,rTab1,rTabBox;
    string hoverTab="";
    bool dragging; float dragGrab;
    int sbMax,sbPage,sbPos;

    public DetailForm(MonitorForm owner,Packet plan,Packet actual,int pid){
        this.plan=plan;this.actual=actual;this.pid=pid;
        Text="启动参数与环境差异";StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.None;BackColor=Pal.Bg;ForeColor=Pal.OnDark;
        ClientSize=new Size(880,560);MinimumSize=new Size(600,380);
        DoubleBuffered=true;ResizeRedraw=true;
        try{
            int dark=1,caption=ColorTranslator.ToWin32(Pal.Bg),corners=2;
            int title=ColorTranslator.ToWin32(Pal.H("F2FAF9"));
            DwmSetWindowAttribute(Handle,33,ref corners,4);DwmSetWindowAttribute(Handle,20,ref dark,4);DwmSetWindowAttribute(Handle,35,ref caption,4);DwmSetWindowAttribute(Handle,36,ref title,4);
        }catch{}
        tab=actual!=null?0:1;
        well=new Panel{BackColor=Pal.Bg};
        Controls.Add(well);
        box=new RichTextBox{ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None,BackColor=Pal.Well,ForeColor=Pal.H("DDF0EE"),
            Font=new Font("Consolas",10.5f,GraphicsUnit.Point),WordWrap=true,ScrollBars=RichTextBoxScrollBars.ForcedVertical,ShortcutsEnabled=true};
        well.Controls.Add(box);
        well.Paint+=(s,e)=>PaintWell(e.Graphics);
        well.Resize+=(s,e)=>LayoutBox();
        well.MouseDown+=(s,e)=>{
            if(e.Button!=MouseButtons.Left||sbMax<=0)return;
            RectangleF thumb=ThumbRect();
            if(e.X>=thumb.X-5f&&e.X<=thumb.X+thumb.Width+5f&&e.Y>=thumb.Y-3f&&e.Y<=thumb.Bottom+3f){
                dragging=true;dragGrab=e.Y-thumb.Y;well.Capture=true;
            }
        };
        well.MouseMove+=(s,e)=>{
            if(!dragging)return;
            float z=DeviceDpiScale();
            float W=well.ClientSize.Width/z,H=well.ClientSize.Height/z;
            float trackH=H-20f;float thumbH=ThumbRect().Height;
            if(trackH-thumbH<1f)return;
            float t=(e.Y/z-10f-dragGrab)/(trackH-thumbH);
            t=Math.Max(0f,Math.Min(1f,t));
            int pos=(int)Math.Round(t*sbMax);
            SendMessage(box.Handle,WM_VSCROLL,(IntPtr)((pos<<16)|SB_THUMBTRACK),IntPtr.Zero);
            well.Invalidate();
        };
        well.MouseUp+=(s,e)=>{if(dragging){dragging=false;well.Capture=false;well.Invalidate();}};
        box.VScroll+=(s,e)=>{if(!dragging)well.Invalidate();};
        Resize+=(s,e)=>LayoutAll();
        Paint+=(s,e)=>PaintAll(e.Graphics);
        MouseMove+=(s,e)=>{
            string h=rTab0.Contains(e.Location)?"0":rTab1.Contains(e.Location)?"1":"";
            Cursor=h!=""?Cursors.Hand:Cursors.Default;
            if(h!=hoverTab){hoverTab=h;Invalidate();}
        };
        MouseLeave+=(s,e)=>{if(hoverTab!=""){hoverTab="";Invalidate();}};
        MouseClick+=(s,e)=>{
            if(actual!=null&&plan!=null){
                if(rTab0.Contains(e.Location)&&tab!=0){tab=0;LoadTab();Invalidate();}
                else if(rTab1.Contains(e.Location)&&tab!=1){tab=1;LoadTab();Invalidate();}
            }
        };
        LayoutAll();LoadTab();
    }
    float DeviceDpiScale(){
        using(var g=CreateGraphics())return g.DpiX/96f;
    }
    void PaintAll(Graphics g){
        float z=DeviceDpiScale();
        float W=ClientSize.Width/z,H=ClientSize.Height/z;
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(z,z);
        using(var b=new SolidBrush(Pal.Bg))g.FillRectangle(b,0,0,W,H);
        using(var b=new SolidBrush(Pal.BgDeco0))g.FillEllipse(b,W*0.06f-250f,H*1.10f-250f,500f,500f);
        using(var b=new SolidBrush(Pal.BgDeco1))g.FillEllipse(b,W*0.96f-210f,-190f,420f,420f);
        Art.Grain(g,new RectangleF(0,0,W,H));
        var tf=Typo.Get(19f,Typo.Bold,z);
        Art.Text(g,"启动参数与环境差异",tf,Color.White,22f,Art.CenterBaseline(tf,34f));
        if(actual!=null&&plan!=null){
            var f=Typo.Get(12.5f,Typo.Demibold,z);
            using(var mg=new Bitmap(1,1))
            using(var gg=Graphics.FromImage(mg)){
                float w0=Art.Width(gg,"正在运行 · PID "+pid,f)+28f;
                float w1=Art.Width(gg,"所选配置 · 预计启动",f)+28f;
                rTabBox=new RectangleF(W-22f-(w0+w1+10f),19f,w0+w1+10f,32f);
                rTab0=new RectangleF(rTabBox.X+3f,rTabBox.Y+3f,w0,26f);
                rTab1=new RectangleF(rTab0.Right+4f,rTabBox.Y+3f,w1,26f);
            }
            using(var p=Art.Round(rTabBox,12f))using(var b=new SolidBrush(Color.FromArgb(18,255,255,255)))g.FillPath(b,p);
            Tab(g,rTab0,"正在运行 · PID "+pid,tab==0,hoverTab=="0",f);
            Tab(g,rTab1,"所选配置 · 预计启动",tab==1,hoverTab=="1",f);
        } else {rTabBox=rTab0=rTab1=RectangleF.Empty;}
    }
    void Tab(Graphics g,RectangleF r,string label,bool active,bool hover,Font f){
        if(active){
            using(var p=Art.Round(r,9f))using(var b=new SolidBrush(Pal.H("22B8A6")))g.FillPath(b,p);
        } else if(hover){
            using(var p=Art.Round(r,9f))using(var b=new SolidBrush(Color.FromArgb(18,255,255,255)))g.FillPath(b,p);
        }
        float w=Art.Width(g,label,f);
        Art.Text(g,label,f,active?Color.White:Pal.OnDarkSoft,r.X+(r.Width-w)/2f,Art.CenterBaseline(f,r.Y+r.Height/2f));
    }
    void LayoutAll(){
        float z=DeviceDpiScale();
        float W=ClientSize.Width/z,H=ClientSize.Height/z;
        float x=18f,y=64f,w=W-36f,h=H-82f;
        well.SetBounds((int)Math.Round(x*z),(int)Math.Round(y*z),(int)Math.Round(w*z),(int)Math.Round(h*z));
        LayoutBox();
    }
    void LayoutBox(){
        float z=DeviceDpiScale();
        int ww=well.ClientSize.Width,wh=well.ClientSize.Height;
        int padX=(int)Math.Round(16f*z),padY=(int)Math.Round(12f*z);
        // the RichTextBox is deliberately wider than the panel so its classic grey scrollbar is clipped away
        box.SetBounds(padX,padY,ww-padX+10+26,wh-2*padY);
        if(box.IsHandleCreated){
            int right=(int)Math.Round(24f*z);
            SendMessage(box.Handle,EM_SETMARGINS,(IntPtr)(EC_LEFTMARGIN|EC_RIGHTMARGIN),(IntPtr)((right<<16)|0));
        }
    }
    void UpdateScroll(){
        var si=new SCROLLINFO();
        si.cbSize=(uint)Marshal.SizeOf(typeof(SCROLLINFO));si.fMask=SIF_ALL;
        if(box.IsHandleCreated&&GetScrollInfo(box.Handle,SB_VERT,ref si)){
            sbMax=Math.Max(0,si.nMax);sbPage=Math.Max(1,(int)si.nPage);sbPos=Math.Max(0,si.nPos);
        } else {sbMax=0;sbPage=1;sbPos=0;}
    }
    RectangleF ThumbRect(){
        float z=DeviceDpiScale();
        float W=well.ClientSize.Width/z,H=well.ClientSize.Height/z;
        float trackY=10f,trackH=H-20f;
        float frac=Math.Min(1f,(float)sbPage/Math.Max(1,sbMax+sbPage));
        float thumbH=Math.Max(28f,trackH*frac);
        float t=sbPos/(float)Math.Max(1,sbMax);
        float y=trackY+(trackH-thumbH)*t;
        return new RectangleF(W-14f,y,5f,thumbH);
    }
    void PaintWell(Graphics g){
        float z=DeviceDpiScale();
        float W=well.ClientSize.Width/z,H=well.ClientSize.Height/z;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.ScaleTransform(z,z);
        using(var p=Art.Round(new RectangleF(0,0,W,H),18f)){
            using(var b=new SolidBrush(Pal.Well))g.FillPath(b,p);
            using(var pen=new Pen(Color.FromArgb(16,255,255,255),1f))g.DrawPath(pen,Art.Round(new RectangleF(0.5f,0.5f,W-1f,H-1f),18f));
        }
        UpdateScroll();
        if(sbMax>0){
            var t=ThumbRect();
            using(var b=new SolidBrush(Color.FromArgb(dragging?160:84,255,255,255)))
                g.FillPath(b,Art.Round(t,2.5f));
        }
    }
    void LoadTab(){
        Packet p=(tab==0&&actual!=null)?actual:plan;
        box.Text=p!=null?(p.text??""):"";
        box.Select(0,0);
        well.Invalidate();
    }
}
