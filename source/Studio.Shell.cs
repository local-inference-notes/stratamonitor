using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Globalization;

partial class MonitorForm : Form {
    const float RailW=72f;
    float scale=1f;
    float W=950f,H=570f;
    Surface stage;
    readonly Timer anim=new Timer{Interval=16};
    readonly Timer tipDelay=new Timer{Interval=420};
    readonly Timer notice=new Timer{Interval=2400};
    readonly StartupBar startupBar=new StartupBar();
    float sVram=0f,sRam=0f,sGpu=0f,sCpu=0f;

    // layout rects (logical 96-DPI pixels; dashboard rects are content-space, shifted by -scrollY)
    RectangleF rPick,rPresets,rDetail,rStart,rStop,rHead,rArena,rPre,rDec,rRes,rFooter,rDash,rLogs,rLogCopy,rLogClear,rLogFollow,rLogWell,rMenu;
    float scrollY,contentH;
    bool scrollable;
    int menuVisible=6;
    readonly List<Hit> hits=new List<Hit>();

    // pointer state
    string hoverId="",pressedId="",tipId="";
    int menuHover=-1;
    PointF mouse;

    // logs view
    class LogRow { public string time,text; }
    readonly List<LogRow> logRows=new List<LogRow>();
    bool logRowsDirty=true; float logRowWidth=-1f; float logScroll;
    bool draggingThumb; float dragGrab;
    float logViewH,logTotalH,logMaxScroll,logThumbH,logThumbY;

    NotifyIcon tray;
    ContextMenuStrip trayMenu;
    ResourceSampler sampler;
    int Px(int n){return (int)Math.Round(n*scale);}

    internal void InvalidateStage(){if(stage!=null&&!stage.IsDisposed)stage.Invalidate();}

    internal void EnsureAnim(){
        if(!anim.Enabled)anim.Start();
    }

    void StepAnim(){
        bool busy=false;
        startupBar.Step();
        if(startupBar.Animating)busy=true;
        busy|=StepMeter(ref sVram,fVram);
        busy|=StepMeter(ref sRam,fRam);
        busy|=StepMeter(ref sGpu,fGpu);
        busy|=StepMeter(ref sCpu,fCpu);
        InvalidateStage();
        if(!busy)anim.Stop();
    }
    bool StepMeter(ref float shown,double target){
        float t=Double.IsNaN(target)||Double.IsInfinity(target)?0f:(float)Math.Max(0,Math.Min(1,target));
        float d=t-shown;
        if(Math.Abs(d)<0.0015f){if(shown!=t){shown=t;return true;}return false;}
        shown+=d*0.2f;
        return true;
    }
    internal void KickMeters(){
        if(Math.Abs(sVram-Target(fVram))>0.0015f||Math.Abs(sRam-Target(fRam))>0.0015f||Math.Abs(sGpu-Target(fGpu))>0.0015f||Math.Abs(sCpu-Target(fCpu))>0.0015f)EnsureAnim();
    }
    static float Target(double v){return Double.IsNaN(v)||Double.IsInfinity(v)?0f:(float)Math.Max(0,Math.Min(1,v));}

    MonitorForm(){
        Text="Strata Monitor";StartPosition=FormStartPosition.CenterScreen;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode=AutoScaleMode.None;BackColor=Pal.Bg1;ForeColor=Pal.OnDark;
        using(var g=CreateGraphics())scale=g.DpiX/96f;
        int dark=1,caption=ColorTranslator.ToWin32(Pal.H("0A4E58")),titleColor=ColorTranslator.ToWin32(Pal.H("EAF7F5")),corners=2;
        try{
            DwmSetWindowAttribute(Handle,33,ref corners,4);
            DwmSetWindowAttribute(Handle,20,ref dark,4);
            DwmSetWindowAttribute(Handle,35,ref caption,4);
            DwmSetWindowAttribute(Handle,36,ref titleColor,4);
        }catch(EntryPointNotFoundException){}
        var area=Screen.FromHandle(Handle).WorkingArea;
        MinimumSize=new Size(Px(560),Px(420));
        ClientSize=new Size(Px(950),Px(570));
        if(Width>area.Width||Height>area.Height)Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
        Location=new Point(area.X+(area.Width-Width)/2,area.Y+(area.Height-Height)/2);
        DoubleBuffered=true;ResizeRedraw=true;
        stage=new Surface(this){Dock=DockStyle.Fill};
        Controls.Add(stage);
        anim.Tick+=(s,e)=>StepAnim();
        tipDelay.Tick+=(s,e)=>{tipDelay.Stop();if(hoverId!=""&&pressedId==""&&!menuOpen){tipId=hoverId;InvalidateStage();}};
        notice.Tick+=(s,e)=>{notice.Stop();logHeadingText="运行日志";logHeadingFlash=false;InvalidateStage();};
        Resize+=(s,e)=>{Arrange();};
        Deactivate+=(s,e)=>{CancelPointer();};
        CreateTray();
        sampler=new ResourceSampler();
        timer.Tick+=(s,e)=>TickUI();
        Arrange();TickUI();timer.Start();
    }

    void CancelPointer(){
        tipDelay.Stop();tipId="";hoverId="";pressedId="";menuHover=-1;
        if(menuOpen){menuOpen=false;}
        InvalidateStage();
    }

    // ---- geometry ----
    void Arrange(){
        if(stage==null||WindowState==FormWindowState.Minimized)return;
        W=stage.ClientSize.Width/scale;H=stage.ClientSize.Height/scale;
        if(W<100||H<100)return;
        rDash=new RectangleF(12,82,48,48);rLogs=new RectangleF(12,138,48,48);
        float x0=RailW+18f,x1=W-18f,cw=Math.Max(200,x1-x0);
        rPick=new RectangleF(x0,14,44,44);
        float pw=Math.Min(380f,Math.Max(200f,cw-52-200));
        rPresets=new RectangleF(x0+52,14,pw,44);
        rHead=new RectangleF(x0,68,cw,142);
        rDetail=new RectangleF(rHead.Right-156,rHead.Top+13,40,40);
        rStart=new RectangleF(rHead.Right-108,rHead.Top+13,40,40);
        rStop=new RectangleF(rHead.Right-60,rHead.Top+13,40,40);
        hits.Clear();
        if(showingLog){
            rLogCopy=new RectangleF(x1-36,14,36,36);
            rLogClear=new RectangleF(x1-36-8-36,14,36,36);
            rLogFollow=new RectangleF(x1-36-8-36-10-116,14,116,36);
            rLogWell=new RectangleF(x0,62,cw,Math.Max(120,H-62-16));
            scrollable=false;contentH=H;scrollY=0;
            InvalidateStage();return;
        }
        float cardsTop=rHead.Bottom+12f;
        float cardsBottom=H-38f;
        float cardsH=Math.Max(220f,cardsBottom-cardsTop);
        scrollable=false;scrollY=0;
        if(cw>=700){
            float gap=12f;
            float leftW=(float)Math.Round((cw-gap)*0.5f);
            float rightW=cw-gap-leftW;
            float arenaH=(float)Math.Round((cardsH-12f)*0.45f);
            float rateH=cardsH-12f-arenaH;
            rArena=new RectangleF(x0,cardsTop,leftW,arenaH);
            float rateW=(float)Math.Floor((leftW-10f)/2f);
            rPre=new RectangleF(x0,cardsTop+arenaH+12f,rateW,rateH);
            rDec=new RectangleF(x0+rateW+10f,cardsTop+arenaH+12f,rateW,rateH);
            rRes=new RectangleF(x0+leftW+gap,cardsTop,rightW,cardsH);
            contentH=cardsTop+cardsH;
        } else {
            float y=cardsTop;
            float aw=Math.Min(cw,560f);
            rArena=new RectangleF(x0,y,aw,150f);y+=160f;
            if(cw>=430){
                float hw=(float)Math.Floor((Math.Min(cw,560f)-10f)/2f);
                rPre=new RectangleF(x0,y,hw,156f);rDec=new RectangleF(x0+hw+10f,y,hw,156f);y+=166f;
            } else {
                rPre=new RectangleF(x0,y,aw,156f);y+=166f;
                rDec=new RectangleF(x0,y,aw,156f);y+=166f;
            }
            rRes=new RectangleF(x0,y,Math.Min(cw,560f),318f);y+=318f;
            contentH=y+44f;
            scrollable=contentH>H-6f;
            if(!scrollable)contentH=H;
        }
        if(menuOpen)LayoutMenu();
        ClampScroll();
        InvalidateStage();
    }

    void ClampScroll(){
        float max=Math.Max(0,contentH-H+8f);
        if(!scrollable)max=0;
        if(scrollY>max)scrollY=max;
        if(scrollY<0)scrollY=0;
    }

    void LayoutMenu(){
        int n=presetRows.Count;
        menuVisible=Math.Min(Math.Max(n,1),6);
        float head=26f,rowH=40f,pad=6f;
        float mh=pad*2+head+menuVisible*rowH;
        float anchorY=rPresets.Bottom+6f-(scrollable?scrollY:0);
        float my=anchorY;
        if(my+mh>H-8f)my=Math.Max(8f,rPresets.Y-6f-(scrollable?scrollY:0)-mh);
        rMenu=new RectangleF(rPresets.X,my,rPresets.Width,mh);
        int maxScroll=Math.Max(0,n-menuVisible);
        if(menuScroll>maxScroll)menuScroll=maxScroll;
        if(menuScroll<0)menuScroll=0;
    }

    void OpenMenu(){
        LoadPresets();menuOpen=true;menuHover=-1;menuScroll=0;CancelTipOnly();
        LayoutMenu();InvalidateStage();
    }
    void CloseMenu(){
        if(!menuOpen)return;
        menuOpen=false;menuHover=-1;InvalidateStage();
    }
    void CancelTipOnly(){tipDelay.Stop();tipId="";}

    // ---- pointer / hit testing ----
    internal Hit HitAt(PointF p){
        if(menuOpen){
            if(rMenu.Contains(p)){
                int n=presetRows.Count;
                if(n==0)return null;
                for(int i=menuScroll;i<Math.Min(n,menuScroll+menuVisible);i++){
                    RectangleF row=MenuRowRect(i);
                    if(!row.Contains(p))continue;
                    RectangleF del=new RectangleF(row.Right-34,row.Y+6,28,28);
                    if(del.Contains(p))return new Hit{id="preset-del:"+i,rect=del,enabled=true,tip="移除这条预设记录（保留 JSON 文件）"};
                    return new Hit{id="preset:"+i,rect=row,enabled=presetRows[i].exists,tip=presetRows[i].path};
                }
                return null;
            }
            return new Hit{id="menu-outside",rect=new RectangleF(0,0,W,H),enabled=false,tip=""};
        }
        if(rDash.Contains(p))return new Hit{id="nav-dash",rect=rDash,enabled=true,tip=tipNavDash};
        if(rLogs.Contains(p))return new Hit{id="nav-logs",rect=rLogs,enabled=true,tip=tipNavLogs};
        float ldx=p.X-RailW/2f,ldy=p.Y-(H-30f);
        if(ldx*ldx+ldy*ldy<=17f*17f)return new Hit{id="led",rect=new RectangleF(RailW/2f-15f,H-45f,30f,30f),enabled=false,tip="当前状态 · "+dStatus};
        if(showingLog){
            if(rLogCopy.Contains(p))return new Hit{id="copy",rect=rLogCopy,enabled=true,tip=tipCopy};
            if(rLogClear.Contains(p))return new Hit{id="clear",rect=rLogClear,enabled=true,tip=tipClear};
            if(rLogFollow.Contains(p))return new Hit{id="follow",rect=rLogFollow,enabled=true,tip=tipFollow};
            return null;
        }
        PointF q=new PointF(p.X,p.Y+(scrollable?scrollY:0));
        if(rPick.Contains(q))return new Hit{id="pick",rect=rPick,enabled=true,tip=tipPick};
        if(rPresets.Contains(q))return new Hit{id="presets",rect=rPresets,enabled=true,tip=tipPresets};
        if(rDetail.Contains(q))return new Hit{id="detail",rect=rDetail,enabled=canDetail,tip=tipDetail};
        if(rStart.Contains(q))return new Hit{id="start",rect=rStart,enabled=canStart,tip=tipStart};
        if(rStop.Contains(q))return new Hit{id="stop",rect=rStop,enabled=canStop,tip=tipStop};
        return null;
    }
    internal RectangleF MenuRowRect(int i){
        return new RectangleF(rMenu.X+6,rMenu.Y+32+(i-menuScroll)*40f,rMenu.Width-12-(presetRows.Count>menuVisible?6:0),40f);
    }
    internal bool logThumbHit(PointF p){
        return logMaxScroll>0&&p.X>=rLogWell.Right-18f&&p.Y>=logThumbY-4f&&p.Y<=logThumbY+logThumbH+4f;
    }
    internal string TipOf(string id){
        if(id=="nav-dash")return tipNavDash;
        if(id=="nav-logs")return tipNavLogs;
        if(id=="led")return "当前状态 · "+dStatus;
        if(id=="pick")return tipPick;
        if(id=="presets")return tipPresets;
        if(id=="detail")return tipDetail;
        if(id=="start")return tipStart;
        if(id=="stop")return tipStop;
        if(id=="copy")return tipCopy;
        if(id=="clear")return tipClear;
        if(id=="follow")return tipFollow;
        if(id!=null&&id.StartsWith("preset-del:"))return "移除这条预设记录（保留 JSON 文件）";
        if(id!=null&&id.StartsWith("preset:")){
            int i;if(Int32.TryParse(id.Substring(7),out i)&&i>=0&&i<presetRows.Count)return presetRows[i].name+"\n"+presetRows[i].path;
        }
        return "";
    }
    internal RectangleF RectOf(string id){
        float off=scrollable?-scrollY:0f;
        if(id=="nav-dash")return rDash;
        if(id=="nav-logs")return rLogs;
        if(id=="led")return new RectangleF(RailW/2f-15f,H-45f,30f,30f);
        if(id=="pick")return new RectangleF(rPick.X,rPick.Y+off,rPick.Width,rPick.Height);
        if(id=="presets")return new RectangleF(rPresets.X,rPresets.Y+off,rPresets.Width,rPresets.Height);
        if(id=="detail")return new RectangleF(rDetail.X,rDetail.Y+off,rDetail.Width,rDetail.Height);
        if(id=="start")return new RectangleF(rStart.X,rStart.Y+off,rStart.Width,rStart.Height);
        if(id=="stop")return new RectangleF(rStop.X,rStop.Y+off,rStop.Width,rStop.Height);
        if(id=="copy")return rLogCopy;
        if(id=="clear")return rLogClear;
        if(id=="follow")return rLogFollow;
        if(id!=null&&id.StartsWith("preset:")){
            int i;if(Int32.TryParse(id.Substring(7),out i)&&i>=0&&i<presetRows.Count)return MenuRowRect(i);
        }
        if(id!=null&&id.StartsWith("preset-del:")){
            int i;if(Int32.TryParse(id.Substring(11),out i)&&i>=0&&i<presetRows.Count){var rr=MenuRowRect(i);return new RectangleF(rr.Right-34f,rr.Y+6f,28f,28f);}
        }
        return RectangleF.Empty;
    }
    internal void EnsureLogRows(Graphics g,Font font,float textW){
        if(!logRowsDirty&&Math.Abs(logRowWidth-textW)<0.5f)return;
        logRowsDirty=false;logRowWidth=textW;logRows.Clear();
        foreach(var l in logLines){
            if(String.IsNullOrEmpty(l.text)){logRows.Add(new LogRow{time=l.time,text=""});continue;}
            var chunks=WrapText(g,l.text,font,textW);
            for(int i=0;i<chunks.Count;i++)logRows.Add(new LogRow{time=i==0?l.time:"",text=chunks[i]});
        }
    }
    static List<string> WrapText(Graphics g,string text,Font font,float maxW){
        var res=new List<string>();
        if(maxW<=20f||Art.Width(g,text,font)<=maxW){res.Add(text);return res;}
        int start=0;
        while(start<text.Length){
            int lo=1,hi=text.Length-start,lastGood=1;
            while(lo<=hi){
                int mid=(lo+hi)/2;
                if(Art.Width(g,text.Substring(start,mid),font)<=maxW){lastGood=mid;lo=mid+1;}else hi=mid-1;
            }
            res.Add(text.Substring(start,lastGood));
            start+=lastGood;
        }
        return res;
    }
    internal void HoverChanged(string id){
        hoverId=id;tipId="";tipDelay.Stop();
        if(id!=""&&id!="menu-outside")tipDelay.Start();
        InvalidateStage();
    }
    internal void Activate(string id){
        if(id==null)return;
        if(id=="menu-outside"){CloseMenu();return;}
        if(id.StartsWith("preset-del:")){
            int i;if(!Int32.TryParse(id.Substring(11),out i)||i<0||i>=presetRows.Count)return;
            RemovePreset(presetRows[i]);LayoutMenu();InvalidateStage();return;
        }
        if(id.StartsWith("preset:")){
            int i;if(!Int32.TryParse(id.Substring(7),out i)||i<0||i>=presetRows.Count)return;
            if(!presetRows[i].exists)return;
            string path=presetRows[i].path;CloseMenu();SelectConfig(path,false);return;
        }
        switch(id){
            case "nav-dash":CloseMenu();Navigate(false);break;
            case "nav-logs":CloseMenu();Navigate(true);break;
            case "pick":CloseMenu();Choose();break;
            case "presets":if(menuOpen)CloseMenu();else OpenMenu();break;
            case "detail":CloseMenu();Details();break;
            case "start":CloseMenu();if(canStart)Launch();break;
            case "stop":CloseMenu();if(canStop)StopOwned();break;
            case "copy":CopyLog();break;
            case "clear":ClearLog();break;
            case "follow":ToggleFollow();break;
        }
    }
    void Navigate(bool show){
        CancelTipOnly();showingLog=show;logRowsDirty=true;
        if(show&&follow)logPinnedBottom=true;
        Arrange();
    }
    void ToggleFollow(){
        follow=!follow;if(follow)logPinnedBottom=true;InvalidateStage();
    }
    void CopyLog(){
        var sb=new System.Text.StringBuilder();
        foreach(var l in logLines)sb.Append(l.time).Append("   ").Append(l.text).Append("\r\n");
        string buffer=sb.ToString();
        try{
            if(buffer.Length>0)Clipboard.SetDataObject(buffer,true,0,0);
            logHeadingText=buffer.Length>0?"已复制日志":"暂无日志";logHeadingFlash=true;logFlashKind=buffer.Length>0?1:0;
        }catch(System.Runtime.InteropServices.ExternalException){
            logHeadingText="复制失败，请重试";logHeadingFlash=true;logFlashKind=2;
        }
        notice.Stop();notice.Start();InvalidateStage();
    }
    void ClearLog(){
        logLines.Clear();logRowsDirty=true;logScroll=0;logPinnedBottom=true;logHeadingText="运行日志";logHeadingFlash=false;
        InvalidateStage();
    }
    internal void ScrollBy(float dy){
        if(menuOpen){
            int max=Math.Max(0,presetRows.Count-menuVisible);
            int next=Math.Max(0,Math.Min(max,menuScroll+(dy<0?1:-1)));
            if(next!=menuScroll){menuScroll=next;LayoutMenu();InvalidateStage();}
            return;
        }
        if(showingLog){
            if(logPinnedBottom&&dy<0)logPinnedBottom=false;
            logScroll=Math.Max(0,Math.Min(logMaxScroll,logScroll+dy));
            InvalidateStage();return;
        }
        if(scrollable){
            scrollY=Math.Max(0,Math.Min(Math.Max(0,contentH-H+8f),scrollY+dy));
            LayoutMenu();InvalidateStage();
        }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct BoundsRect{public int left,top,right,bottom;}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x02E0 && stage!=null){
            var rect=(BoundsRect)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam,typeof(BoundsRect));
            scale=(m.WParam.ToInt32()&65535)/96f;
            Typo.Clear();CloseMenu();
            MinimumSize=new Size(Px(560),Px(420));
            SetBounds(rect.left,rect.top,rect.right-rect.left,rect.bottom-rect.top);
            Arrange();InvalidateStage();return;
        }
        base.WndProc(ref m);
    }
    void RestoreWindow(){
        Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
    }
    void CreateTray(){
        trayMenu=new ContextMenuStrip();
        trayMenu.Items.Add("打开窗口",null,(s,e)=>RestoreWindow());
        trayMenu.Items.Add("退出",null,(s,e)=>{
            if(exiting)return;
            if(live!=null&&!live.proc.HasExited){
                RestoreWindow();
                if(MessageBox.Show(this,"退出 Strata Monitor 将停止本窗口启动的服务。\n确认停止并退出吗？",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            }
            exiting=true;Close();
        });
        tray=new NotifyIcon{Text=Text,Icon=Icon,ContextMenuStrip=trayMenu,Visible=true};
        tray.MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left)RestoreWindow();};
    }
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(e.CloseReason==CloseReason.UserClosing&&!exiting){
            e.Cancel=true;Hide();return;
        }
        base.OnFormClosing(e);
    }
    protected override void OnFormClosed(FormClosedEventArgs e){
        exiting=true;timer.Stop();timer.Dispose();anim.Stop();anim.Dispose();tipDelay.Dispose();notice.Dispose();
        tray.Visible=false;tray.Dispose();trayMenu.Dispose();
        if(sampler!=null)sampler.Dispose();
        if(live!=null){
            try{StopOwned();live.proc.WaitForExit(3500);}
            finally{live.Dispose();}
        }
        Typo.Clear();
        base.OnFormClosed(e);
    }
}

class Hit {
    public string id,tip;
    public RectangleF rect;
    public bool enabled;
}

class StartupBar {
    readonly System.Diagnostics.Stopwatch clock=new System.Diagnostics.Stopwatch();
    public double shown,target,origin;
    public string elapsed="—",phase="等待启动";
    public bool complete,failed;
    public bool Animating{get{return clock.IsRunning;}}
    public void ResetFill(){clock.Reset();target=shown=0;}
    public void UpdateStage(double stage,bool ready,bool error,bool halted,string time,string text){
        double next=ready?1:Math.Min(.96,stage/10);
        if(halted){clock.Reset();target=shown;}
        else if(next>target){origin=shown;target=next;clock.Restart();}
        complete=ready;failed=error;elapsed=time;phase=text;
    }
    public void Step(){
        if(!clock.IsRunning)return;
        double t=Math.Min(1,clock.Elapsed.TotalSeconds/1.6);
        shown=origin+(target-origin)*t*(2-t);
        if(t>=1){shown=target;clock.Reset();}
    }
}
