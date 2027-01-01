using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Globalization;

class Worker : IDisposable {
    [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr sa,string name);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job,int cls,IntPtr info,uint len);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public Process proc=new Process();
    public ConcurrentQueue<WorkerLine> lines=new ConcurrentQueue<WorkerLine>();
    public long ExitTimestamp;
    IntPtr job;
    public bool SaveOnSuccess;
    public Worker(string path,string id,bool run) {
#if STRATAMONITOR_RUNTIME
        string control=PortableRuntime.FindControl(path);
        string py=Path.Combine(control,@"python\python.exe");
        string script="\""+PortableRuntime.Adapter+"\"";
#else
        string py=Path.GetFullPath(@"..\Strata\control\python\python.exe");
        string script="adapter-wing.py";
#endif
        var si=new ProcessStartInfo(py,"-B -u "+script+" \""+path+"\" "+id+(run?" start live":" view")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            WorkingDirectory=Environment.CurrentDirectory};
        var env=si.EnvironmentVariables;
        foreach(var key in new[]{"STRATA_NO_HANDOVER","PYTHONHOME","PYTHONPATH"})env.Remove(key);
        env["PYTHONUTF8"]=env["PYTHONNOUSERSITE"]=env["STRATA_KEEP_LEFTOVERS"]=env["STRATA_NO_PRESET"]="1";
#if STRATAMONITOR_RUNTIME
        env["STRATAMONITOR_DATA_DIR"]=PortableRuntime.DataDir;
        env["STRATAMONITOR_CONTROL_DIR"]=control;
#endif
        proc.StartInfo=si;
        proc.OutputDataReceived+=(s,e)=>{if(e.Data!=null)lines.Enqueue(new WorkerLine{text=e.Data,timestamp=Stopwatch.GetTimestamp()});};
        proc.EnableRaisingEvents=true;
        proc.Exited+=(s,e)=>{ExitTimestamp=Stopwatch.GetTimestamp();};
        job=CreateJobObject(IntPtr.Zero,null);
        var info=Marshal.AllocHGlobal(144);
        try {
            Marshal.Copy(new byte[144],0,info,144);
            Marshal.WriteInt32(info,16,0x2000);
            if(job==IntPtr.Zero||!SetInformationJobObject(job,9,info,144))throw new Exception("无法建立独立进程组");
            proc.Start();
            if(!AssignProcessToJobObject(job,proc.Handle))throw new Exception("无法隔离进程，已取消启动");
            proc.BeginOutputReadLine();
            proc.StandardInput.WriteLine("GO");
        } catch {Dispose();throw;} finally {Marshal.FreeHGlobal(info);}
    }
    public void Dispose(){
        try {proc.StandardInput.Close();}catch{}
        if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}
        proc.Dispose();
    }
}
class Packet {
    public string phase {get;set;}
    public string kind {get;set;}
    public string text {get;set;}
    public string model {get;set;}
    public string summary {get;set;}
    public string stage {get;set;}
    public string tool {get;set;}
    public int? live_count {get;set;}
    public int? live_total {get;set;}
    public int? stage_count {get;set;}
    public int parallel {get;set;}
    public bool changed {get;set;}
    public int port {get;set;}
    public int pid {get;set;}
}
class Preset {
    public string name {get;set;}
    public string path {get;set;}
}
class WorkerLine {
    public string text;
    public long timestamp;
}
class LogLine {
    public string time,text;
}
class PresetRow {
    public string name,path;
    public bool exists,current;
}
class ResourceSnapshot {
    public double gpuUsedMiB=Double.NaN,gpuTotalMiB=Double.NaN,gpuUtil=Double.NaN,gpuTemp=Double.NaN;
    public string gpuName; public bool gpuWindows;
    public double ramUsed=Double.NaN,ramTotal=Double.NaN,cpu=Double.NaN,diskRead=Double.NaN,diskWrite=Double.NaN;
}
class DiskPoint {
    public double read,write;
    public DiskPoint(double r,double w){read=r;write=w;}
}
class ResourceSampler : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint low,high; }
    [StructLayout(LayoutKind.Sequential)] struct MemoryStatus {
        public uint length,load;
        public ulong totalPhysical,availablePhysical,totalPageFile,availablePageFile,totalVirtual,availableVirtual,availableExtendedVirtual;
    }
    [StructLayout(LayoutKind.Sequential)] struct CounterValue { public uint status; public double value; }
    [StructLayout(LayoutKind.Sequential)] struct GpuCounterItem {public IntPtr name; public CounterValue data;}
    [DllImport("pdh.dll",EntryPoint="PdhGetFormattedCounterArrayW",CharSet=CharSet.Unicode)]
    static extern uint PdhGetFormattedCounterArray(IntPtr counter,uint format,ref uint bytes,ref uint count,IntPtr items);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetSystemTimes(out FileTime idle,out FileTime kernel,out FileTime user);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source,IntPtr userData,out IntPtr query);
    [DllImport("pdh.dll",EntryPoint="PdhAddEnglishCounterW",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query,string path,uint userData,out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter,uint format,out uint type,out CounterValue value);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    const uint PdhFormatDouble=0x00000200;
    readonly System.Threading.Thread thread;
    readonly ConcurrentQueue<ResourceSnapshot> snapshots=new ConcurrentQueue<ResourceSnapshot>();
    readonly object gpuLock=new object();
    volatile bool disposed;
    Process gpuProcess;
    public ResourceSampler(){
        thread=new System.Threading.Thread(Run){IsBackground=true,Name="Strata machine resource sampler"};
        thread.Start();
    }
    public bool TryGetLatest(out ResourceSnapshot latest){
        latest=null;ResourceSnapshot next;
        while(snapshots.TryDequeue(out next))latest=next;
        return latest!=null;
    }
    void Run(){
        IntPtr query=IntPtr.Zero,readCounter=IntPtr.Zero,writeCounter=IntPtr.Zero,gpuCounter=IntPtr.Zero;
        bool diskPrimed=false,gpuWindowPrimed=false; string gpuLuid=null; try{gpuLuid=WindowsGpuLuid();}catch{}
        ulong prevIdle=0,prevKernel=0,prevUser=0;
        bool cpuPrimed=false;
        try{
            if(PdhOpenQuery(null,IntPtr.Zero,out query)==0){
                PdhAddEnglishCounter(query,@"\PhysicalDisk(_Total)\Disk Read Bytes/sec",0,out readCounter);
                PdhAddEnglishCounter(query,@"\PhysicalDisk(_Total)\Disk Write Bytes/sec",0,out writeCounter);
                PdhAddEnglishCounter(query,@"\GPU Engine(*)\Utilization Percentage",0,out gpuCounter);
                if(PdhCollectQueryData(query)==0)diskPrimed=true;
            }
            while(!disposed){
                var value=new ResourceSnapshot();
                try{ReadMemory(value);}catch{}
                try{ReadCpu(value,ref prevIdle,ref prevKernel,ref prevUser,ref cpuPrimed);}catch{}
                try{ReadDisk(value,query,readCounter,writeCounter,ref diskPrimed);}catch{}
                try{ReadGpu(value);}catch{}
                try{
                    double busy;
                    if(gpuWindowPrimed&&TryWindowsGpu(gpuCounter,gpuLuid,out busy)){value.gpuUtil=busy;value.gpuWindows=true;}
                }catch{}
                gpuWindowPrimed=true;
                snapshots.Enqueue(value);
                ResourceSnapshot discard;
                while(snapshots.Count>2&&snapshots.TryDequeue(out discard)){}
                for(int i=0;i<30&&!disposed;i++)System.Threading.Thread.Sleep(100);
            }
        }catch(System.Threading.ThreadInterruptedException){}
        finally{if(query!=IntPtr.Zero)try{PdhCloseQuery(query);}catch{}}
    }
    static void ReadMemory(ResourceSnapshot value){
        var memory=new MemoryStatus();memory.length=(uint)Marshal.SizeOf(typeof(MemoryStatus));
        if(GlobalMemoryStatusEx(ref memory)&&memory.totalPhysical>0){
            value.ramTotal=memory.totalPhysical;
            value.ramUsed=memory.totalPhysical-memory.availablePhysical;
        }
    }
    static ulong FileTimeValue(FileTime value){return ((ulong)value.high<<32)|value.low;}
    static void ReadCpu(ResourceSnapshot value,ref ulong prevIdle,ref ulong prevKernel,ref ulong prevUser,ref bool primed){
        FileTime idle,kernel,user;
        if(!GetSystemTimes(out idle,out kernel,out user))return;
        ulong i=FileTimeValue(idle),k=FileTimeValue(kernel),u=FileTimeValue(user);
        if(primed){
            ulong total=(k-prevKernel)+(u-prevUser),idleDelta=i-prevIdle;
            if(total>0&&idleDelta<=total)value.cpu=100.0*(total-idleDelta)/total;
        }
        prevIdle=i;prevKernel=k;prevUser=u;primed=true;
    }
    static void ReadDisk(ResourceSnapshot value,IntPtr query,IntPtr readCounter,IntPtr writeCounter,ref bool primed){
        if(query==IntPtr.Zero||PdhCollectQueryData(query)!=0)return;
        if(!primed){primed=true;return;}
        double rate;
        if(readCounter!=IntPtr.Zero&&TryCounter(readCounter,out rate))value.diskRead=rate/1000000.0;
        if(writeCounter!=IntPtr.Zero&&TryCounter(writeCounter,out rate))value.diskWrite=rate/1000000.0;
    }
    static bool TryCounter(IntPtr counter,out double result){
        result=Double.NaN;uint type;CounterValue value;
        if(PdhGetFormattedCounterValue(counter,PdhFormatDouble,out type,out value)!=0||value.status!=0||Double.IsNaN(value.value)||Double.IsInfinity(value.value))return false;
        result=Math.Max(0,value.value);return true;
    }

    // WDDM reports the processed share for each process on each physical GPU engine.
    // Sum processes of the same engine; adapter utilization is its busiest engine.

    // Resolve the hardware adapter identity instead of choosing an active/software LUID.
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct DxgiDesc1 {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
        public uint vendor,device,subsystem,revision;
        public UIntPtr dedicatedVideoMemory,dedicatedSystemMemory,sharedSystemMemory;
        public uint luidLow; public int luidHigh; public uint flags;
    }
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumDxgi(IntPtr self,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDxgiDesc(IntPtr self,out DxgiDesc1 details);
    static IntPtr Slot(IntPtr instance,int index){return Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),index*IntPtr.Size);}
    static string WindowsGpuLuid(){
        var id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        IntPtr factory;
        if(CreateDXGIFactory1(ref id,out factory)<0||factory==IntPtr.Zero)return null;
        try{
            var en=(EnumDxgi)Marshal.GetDelegateForFunctionPointer(Slot(factory,12),typeof(EnumDxgi));
            string found=null;
            for(uint i=0;i<32;i++){
                IntPtr adapter;
                if(en(factory,i,out adapter)<0||adapter==IntPtr.Zero)break;
                try{
                    var get=(GetDxgiDesc)Marshal.GetDelegateForFunctionPointer(Slot(adapter,10),typeof(GetDxgiDesc));
                    DxgiDesc1 d;
                    if(get(adapter,out d)<0||d.vendor!=0x10DE||(d.flags&2u)!=0)continue;
                    if(found!=null)return null; // NVIDIA index 0 may not match DXGI ordering on multi-NVIDIA systems
                    found=String.Format(CultureInfo.InvariantCulture,"_luid_0x{0:X8}_0x{1:X8}_phys_0",unchecked((uint)d.luidHigh),d.luidLow);
                }finally{Marshal.Release(adapter);}
            }
            return found;
        }finally{Marshal.Release(factory);}
    }

    static bool TryWindowsGpu(IntPtr counter,string gpuLuid,out double result){
        result=Double.NaN;
        if(counter==IntPtr.Zero||String.IsNullOrEmpty(gpuLuid))return false;
        uint bytes=0,count=0;
        var first=PdhGetFormattedCounterArray(counter,PdhFormatDouble,ref bytes,ref count,IntPtr.Zero);
        if(first!=0x800007D2u||bytes==0||bytes>8388608)return false;
        var buffer=Marshal.AllocHGlobal((int)bytes);
        try{
            if(PdhGetFormattedCounterArray(counter,PdhFormatDouble,ref bytes,ref count,buffer)!=0)return false;
            int stride=Marshal.SizeOf(typeof(GpuCounterItem));
            if(count>bytes/stride)return false;
            var engines=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);

            for(int i=0;i<(int)count;i++){
                var item=(GpuCounterItem)Marshal.PtrToStructure(IntPtr.Add(buffer,i*stride),typeof(GpuCounterItem));
                if(item.name==IntPtr.Zero)continue;
                string name=Marshal.PtrToStringUni(item.name);
                if(String.IsNullOrEmpty(name)||!name.StartsWith("pid_",StringComparison.OrdinalIgnoreCase))continue;
                int luid=name.IndexOf("_luid_",StringComparison.OrdinalIgnoreCase);
                int eng=name.IndexOf("_eng_",StringComparison.OrdinalIgnoreCase);
                int kind=name.IndexOf("_engtype_",StringComparison.OrdinalIgnoreCase);
                if(luid<0||eng<=luid||kind<=eng)continue;
                string adapter=name.Substring(luid,eng-luid);
                if(!String.Equals(adapter,gpuLuid,StringComparison.OrdinalIgnoreCase))continue;
                double val=item.data.value;
                if(item.data.status>1||Double.IsNaN(val)||Double.IsInfinity(val)||val<0)continue;
                string engine=name.Substring(luid,kind-luid);
                double sum;engines.TryGetValue(engine,out sum);engines[engine]=sum+val;
            }
            if(engines.Count==0)return false;
            result=Math.Min(100,engines.Values.Max());
            return true;
        }finally{Marshal.FreeHGlobal(buffer);}
    }

    static string FindNvidiaSmi(){
        var candidates=new List<string>{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"System32\nvidia-smi.exe"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVIDIA Corporation\NVSMI\nvidia-smi.exe")};
        string path=Environment.GetEnvironmentVariable("PATH")??"";
        foreach(string dir in path.Split(Path.PathSeparator))if(!String.IsNullOrWhiteSpace(dir))candidates.Add(Path.Combine(dir.Trim('"'),"nvidia-smi.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }
    static bool Number(string text,out double value){return Double.TryParse(text.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&!Double.IsNaN(value)&&!Double.IsInfinity(value)&&value>=0;}
    void ReadGpu(ResourceSnapshot value){
        if(disposed)return;
        string smi=FindNvidiaSmi();if(String.IsNullOrEmpty(smi))return;
        var process=new Process();
        process.StartInfo=new ProcessStartInfo(smi,"--query-gpu=index,memory.used,memory.total,utilization.gpu,temperature.gpu,name --format=csv,noheader,nounits"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,WorkingDirectory=Path.GetDirectoryName(smi)};
        lock(gpuLock){if(disposed){process.Dispose();return;}gpuProcess=process;}
        try{
            if(!process.Start()||!process.WaitForExit(2500)){try{if(!process.HasExited)process.Kill();}catch{}return;}
            string output=process.StandardOutput.ReadToEnd();
            string line=output.Split(new[]{"\r\n","\n"},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x=>x.TrimStart().StartsWith("0,"));
            if(String.IsNullOrWhiteSpace(line))return;
            string[] fields=line.Split(',');double used,total,util,temp;
            if(fields.Length>5)value.gpuName=String.Join(",",fields.Skip(5)).Trim();
            if(fields.Length>1&&Number(fields[1],out used))value.gpuUsedMiB=used;
            if(fields.Length>2&&Number(fields[2],out total))value.gpuTotalMiB=total;
            if(fields.Length>3&&Number(fields[3],out util)&&util<=100)value.gpuUtil=util;
            if(fields.Length>4&&Number(fields[4],out temp)&&temp<=150)value.gpuTemp=temp;
        }catch{}
        finally{
            lock(gpuLock){if(Object.ReferenceEquals(gpuProcess,process))gpuProcess=null;}
            process.Dispose();
        }
    }
    public void Dispose(){
        disposed=true;
        lock(gpuLock){try{if(gpuProcess!=null&&!gpuProcess.HasExited)gpuProcess.Kill();}catch{}}
    }
}

partial class MonitorForm {
    static Color C(string hex){return ColorTranslator.FromHtml("#"+hex);}

    // ---- display state painted by Stage (all strings are logical, data-driven) ----
    string dModel="准备启动",dStatus="未启动",dEndpoint="未选择配置",dSummary="",dBadge="",dPath="",dFooter="";
    Color dStatusColor=Pal.OnDarkMute;
    int dBadgeKind=0; // 0 none 1 ok 2 busy 3 error
    string dArena="—",dPin="",dPre="—",dDec="—",dPreState="暂无数据",dDecState="暂无数据",dPreNote="",dDecNote="";
    string dDevice="",dVram="—",dRam="—",dGpu="—",dCpu="—",dTemp="—";
    double fVram=Double.NaN,fRam=Double.NaN,fGpu=Double.NaN,fCpu=Double.NaN;
    bool canDetail,canStart,canStop;
    string tipPick="选择 JSON 配置文件",tipPresets="选择预设",tipDetail="",tipStart="",tipStop="";
    string tipCopy="复制日志",tipClear="清空日志显示",tipFollow="自动滚动到最新日志",tipNavDash="仪表盘",tipNavLogs="运行日志";
    readonly List<LogLine> logLines=new List<LogLine>();
    readonly List<double> preSamples=new List<double>(),decSamples=new List<double>();
    readonly List<DiskPoint> diskPoints=new List<DiskPoint>();
    readonly List<PresetRow> presetRows=new List<PresetRow>();
    bool follow=true,showingLog,menuOpen,exiting;
    int menuScroll;
    string logHeadingText="运行日志"; bool logHeadingFlash; int logFlashKind;
    bool logPinnedBottom=true;

    string lastPre="",lastDec="",lastPTime="",lastDTime="",phase="",speed="";
#if STRATAMONITOR_RUNTIME
    readonly string presetFile=Path.Combine(PortableRuntime.DataDir,"presets.json");
#else
    readonly string presetFile=Path.Combine(Path.GetDirectoryName(typeof(MonitorForm).Assembly.Location),"presets.json");
#endif
    Worker preview,live;
    Packet plan,actual;
    string headerKey,selected,active,id,runName,error;
    int port,enginePid;
    bool ready,stopping;
    DateTime began,deadline,stamp;
    long startupBegin,startupElapsed;
    bool startupStarted,startupFrozen,startupReady,startupFailed,startupCancelled;
    string startupPhase="等待启动";
    double milestone;
    JavaScriptSerializer json=new JavaScriptSerializer();
    Timer timer=new Timer{Interval=300};
    static string NewId(){return Guid.NewGuid().ToString("N");}

    void Note(string line){
        if(String.IsNullOrWhiteSpace(line))return;
        if(line.Contains(" engine started: "))line="引擎启动，完整命令见「查看启动参数」";
        logLines.Add(new LogLine{time=DateTime.Now.ToString("HH:mm:ss.fff"),text=line});
        if(logLines.Count>4000)logLines.RemoveRange(0,logLines.Count-3000);
        if(follow)logPinnedBottom=true;
        logHeadingText="运行日志";logHeadingFlash=false;
        InvalidateStage();
    }
    void Choose(){
        using(var d=new OpenFileDialog{Filter="Strata 配置 (*.json)|*.json",CheckFileExists=true,Multiselect=false,RestoreDirectory=true,Title="选择配置文件"}){
            d.InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"io.strata.manager\imports");
            if(File.Exists("last-dir.txt"))d.InitialDirectory=File.ReadAllText("last-dir.txt");
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            SelectConfig(d.FileName,true);
        }
    }
    void SelectConfig(string path,bool fromPicker){
        if(!File.Exists(path)){Note("找不到配置文件，请重新选择或删除失效预设  "+path);return;}
        selected=path;plan=null;error=null;id=NewId();
        if(preview!=null){preview.Dispose();preview=null;}
        presetsFileName=Path.GetFileName(selected);
        LoadPresets();choiceText="正在解析…";
        try{
            if(fromPicker)File.WriteAllText("last-dir.txt",Path.GetDirectoryName(selected));
            stamp=File.GetLastWriteTimeUtc(selected);
            preview=new Worker(selected,id,false){SaveOnSuccess=fromPicker};
        }catch(Exception ex){Fail(ex.Message);}
        TickUI();
    }
    string presetsFileName="",choiceText="";
    static bool LocalJson(string path){
        return !String.IsNullOrWhiteSpace(path) && Regex.IsMatch(path,@"^[a-zA-Z]:[\\/].*\.json$",RegexOptions.IgnoreCase);
    }
    List<Preset> ReadPresets(){
        try{
            if(!File.Exists(presetFile))return new List<Preset>();
            var items=json.Deserialize<List<Preset>>(File.ReadAllText(presetFile));
            if(items==null || items.Any(p=>p==null || String.IsNullOrWhiteSpace(p.name) || !LocalJson(p.path)))
                throw new InvalidDataException("预设格式错误");
            foreach(var item in items)Path.GetFullPath(item.path);
            return items;
        }catch(Exception ex){Note("读取预设失败  "+ex.Message);return null;}
    }
    void WritePresets(List<Preset> items,string message){
        string temp=presetFile+"."+NewId()+".tmp";
        try{
            File.WriteAllText(temp,json.Serialize(items));
            if(File.Exists(presetFile))File.Replace(temp,presetFile,null);
            else File.Move(temp,presetFile);
            Note(message);LoadPresets();
        }catch(Exception ex){Note("更新预设失败  "+ex.Message);}
        finally{try{File.Delete(temp);}catch(IOException){}}
    }
    static bool SamePath(string a,string b){
        return String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    }
    bool CanSavePreset(){
        return plan!=null && preview==null && error==null && LocalJson(selected) &&
            File.Exists(selected) && File.GetLastWriteTimeUtc(selected)==stamp;
    }
    void SavePreset(){
        if(!CanSavePreset())return;
        var items=ReadPresets();
        if(items==null)return;
        if(items.Any(p=>SamePath(p.path,selected)))return;
        string folder=new FileInfo(selected).Directory.Name;
        string name=String.IsNullOrWhiteSpace(plan.model)?folder:plan.model.Trim();
        var names=new HashSet<string>(items.Select(p=>p.name),StringComparer.OrdinalIgnoreCase);
        if(names.Contains(name) && name!=folder)name+=" · "+folder;
        string stem=name;
        for(int i=2;names.Contains(name);i++)name=stem+" ("+i+")";
        items.Add(new Preset{name=name,path=Path.GetFullPath(selected)});
        WritePresets(items,"已保存预设  "+name);
    }
    void LoadPresets(){
        presetRows.Clear();
        var items=ReadPresets();
        if(items!=null)foreach(var item in items){
            bool current=selected!=null&&SamePath(item.path,selected);
            presetRows.Add(new PresetRow{name=item.name,path=item.path,exists=File.Exists(item.path),current=current});
        }
        menuScroll=0;menuHover=-1;
        if(menuOpen){LayoutMenu();InvalidateStage();}
    }
    void RemovePreset(PresetRow entry){
        if(preview!=null && preview.SaveOnSuccess && SamePath(entry.path,selected))
            preview.SaveOnSuccess=false;
        var currentItems=ReadPresets();
        if(currentItems!=null && currentItems.RemoveAll(p=>p.path==entry.path && p.name==entry.name)>0)
            WritePresets(currentItems,"已删除预设  "+entry.name);
    }
    void Fail(string s){error=s;choiceText="配置不可用";Note(s);InvalidateStage();}
    bool Busy(int p){
        try{return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(a=>a.Port==p);}
        catch{return true;}
    }
    void FreezeStartup(long at){
        if(startupStarted&&!startupFrozen){startupElapsed=Math.Max(0,at-startupBegin);startupFrozen=true;}
    }
    void RefreshStartupBar(){
        string elapsed="—";
        if(startupStarted){
            long ticks=startupFrozen?startupElapsed:Math.Max(0,Stopwatch.GetTimestamp()-startupBegin);
            long seconds=ticks/Stopwatch.Frequency;
            elapsed=(startupFailed?"失败 ":startupCancelled?"已停止 ":"启动 ")+seconds.ToString(CultureInfo.InvariantCulture)+" s";
        }
        startupBar.UpdateStage(milestone,startupReady,startupFailed,stopping||startupFailed||startupCancelled,elapsed,startupPhase);
    }
    static string Gib(double bytes){return Double.IsNaN(bytes)?"—":(bytes/1073741824.0).ToString("0.0",CultureInfo.InvariantCulture);}
    static string GpuGib(double mib){return Double.IsNaN(mib)?"—":(mib/1024.0).ToString("0.0",CultureInfo.InvariantCulture);}
    static string Percent(double value){return Double.IsNaN(value)?"—":value.ToString("0.0",CultureInfo.InvariantCulture)+"%";}
    void UpdateResources(){
        ResourceSnapshot value;
        if(sampler==null||!sampler.TryGetLatest(out value))return;
        dDevice=String.IsNullOrEmpty(value.gpuName)?"GPU 信息不可用":value.gpuName;
        dVram=GpuGib(value.gpuUsedMiB)+" / "+GpuGib(value.gpuTotalMiB)+" GiB";
        dRam=Gib(value.ramUsed)+" / "+Gib(value.ramTotal)+" GiB";
        dGpu=Percent(value.gpuUtil);
        dCpu=Percent(value.cpu);
        dTemp=Double.IsNaN(value.gpuTemp)?"—":value.gpuTemp.ToString("0.0",CultureInfo.InvariantCulture)+" °C";
        diskPoints.Add(new DiskPoint(value.diskRead,value.diskWrite));
        if(diskPoints.Count>60)diskPoints.RemoveAt(0);
        fVram=Double.IsNaN(value.gpuUsedMiB)||Double.IsNaN(value.gpuTotalMiB)||value.gpuTotalMiB<=0?Double.NaN:value.gpuUsedMiB/value.gpuTotalMiB;
        fRam=Double.IsNaN(value.ramUsed)||Double.IsNaN(value.ramTotal)||value.ramTotal<=0?Double.NaN:value.ramUsed/value.ramTotal;
        fGpu=Double.IsNaN(value.gpuUtil)?Double.NaN:value.gpuUtil/100;
        fCpu=Double.IsNaN(value.cpu)?Double.NaN:value.cpu/100;
    }
    void Launch(){
        if(live!=null||preview!=null||error!=null||plan==null||Busy(plan.port))return;
        if(File.GetLastWriteTimeUtc(selected)!=stamp){MessageBox.Show("配置已改变，请重新选择。");return;}
        startupBegin=Stopwatch.GetTimestamp();startupElapsed=0;startupStarted=true;startupFrozen=startupReady=startupFailed=startupCancelled=false;
        startupBar.ResetFill();milestone=1;startupPhase="启动请求已提交";RefreshStartupBar();
        try{
            live=new Worker(selected,id,true);active=selected;port=plan.port;runName=plan.model;
            began=DateTime.Now;logLines.Clear();Note("启动  "+active);TickUI();
        }catch(Exception ex){FreezeStartup(Stopwatch.GetTimestamp());startupFailed=true;startupPhase="启动失败 · 本地启动器未能运行";Note(ex.Message);RefreshStartupBar();}
    }
    void StopOwned(){
        if(live==null||stopping)return;
        stopping=true;deadline=DateTime.Now.AddSeconds(10);
        startupPhase="已发送停止请求 · 等待服务进程退出";
        try{live.proc.StandardInput.WriteLine("STOP");}catch{}
        canStop=false;tipStop="正在停止，请等待服务退出";Note("正在停止本窗口的服务");RefreshStartupBar();
    }
    static string Tokens(int n){return n.ToString("N0",CultureInfo.InvariantCulture);}
    static string WorkName(string stage,string tool){
        switch(stage){
            case "prefill":return "正在读上下文";
            case "thinking":return "思考中";
            case "answering":return "回答中";
            case "tool":return String.IsNullOrEmpty(tool)?"写工具调用":"写工具调用："+tool;
            case "tool_ready":return "工具调用已生成";
            default:return "生成中";
        }
    }
    void ShowSpeeds(){
        bool reading=workPhase=="prefill",writing=workPhase=="decode";
        bool fresh=!String.IsNullOrEmpty(speed)&&speed!="—"&&phase==workPhase;
        dPreState=reading?"实时":lastPre==""?"暂无数据":"上次请求";
        dDecState=writing?"实时":lastDec==""?"暂无数据":"上次请求";
        dPre=reading?(fresh?speed:"—"):lastPre==""?"—":lastPre;
        dDec=writing?(fresh?speed:"—"):lastDec==""?"—":lastDec;
        dPreNote=JoinNote(lastPTime);
        dDecNote=JoinNote(lastDTime);
        if(reading){
            string detail=workCount.HasValue
                ? (workTotal.HasValue?Tokens(workCount.Value)+" / "+Tokens(workTotal.Value)+" tokens":"已处理 "+Tokens(workCount.Value)+" tokens")
                : (workParallel>1?"并发读入：无分请求进度":workTotal.HasValue?"上下文 "+Tokens(workTotal.Value)+" tokens":"正在等待读取进度");
            dPreNote=WorkName(workStage,workTool)+(workCount.HasValue&&workTotal.HasValue?"（含缓存）":"")+"\n"+detail;
        }
        if(writing){
            string title=WorkName(workStage,workTool);
            if(workStageCount.HasValue&&workStageCount.Value>0&&workStage!="tool")
                title+=" · 约 "+Tokens(workStageCount.Value);
            dDecNote=title+"\n"+(workCount.HasValue?"本请求已生成 "+Tokens(workCount.Value)+" tokens":"等待生成进度");
        }
    }
    static string JoinNote(string s){
        if(String.IsNullOrEmpty(s))return "";
        return s.Replace("\r","").Replace(" · ","\n");
    }

    string workPhase="",workStage="",workTool="";
    int? workCount,workTotal,workStageCount;
    int workParallel;
    void ResetCards(){
        workPhase=workStage=workTool="";workCount=workTotal=workStageCount=null;workParallel=0;
        dArena="—";dPin="";lastPre=lastDec=lastPTime=lastDTime=phase=speed="";
        preSamples.Clear();decSamples.Clear();
        ShowSpeeds();
    }
    double stageValue;
    void Stage(double step,string text){
        if(!startupStarted||startupFrozen||startupReady||stopping)return;
        if(step<milestone)return;
        milestone=step;startupPhase=text;
    }
    void ReadLine(string s){
        var slots=Regex.Match(s,@"^strata generate: pre-filled (\d+) of (\d+) slots");
        int done,total;
        if(s.Contains(" engine started: "))Stage(3,"引擎已启动");
        else if(s.StartsWith("strata generate: memory guard:"))Stage(3.5,"检查可用内存");
        else if(Regex.IsMatch(s,@"^strata generate: \d+ native projection matrices"))Stage(4,"投影矩阵已加载");
        else if(s.StartsWith("strata generate: expert arena read "))Stage(5,"读取专家权重");
        else if(s.StartsWith("strata generate: experts via mmap"))Stage(6,"专家文件使用 mmap");
        else if(s.Contains("expert arena: cudaHostRegister PORTABLE ok"))Stage(6,"Arena 整块锁页成功");
        else if(Regex.IsMatch(s,@"\d+ slices pinned \([^)]+\)"))Stage(6,"Arena 分段锁页");
        else if(s.StartsWith("strata generate: loaded "))Stage(6.5,"模型数据已加载");
        else if(s.StartsWith("strata prefill: warmed "))Stage(7,"GPU 预热完成");
        else if(s.StartsWith("strata generate: expert cache "))Stage(7.5,"配置专家缓存");
        else if(slots.Success&&Int32.TryParse(slots.Groups[1].Value,out done)&&Int32.TryParse(slots.Groups[2].Value,out total)&&total>0&&done<=total)
            Stage(7.5+done/(double)total,"专家缓存已填充  "+done+" / "+total+" 槽");
        else if(s.StartsWith("strata generate: session is up"))Stage(9,"引擎会话已建立");
        else if(s.StartsWith("strata serve: conversation cache:"))Stage(9.5,"会话缓存已配置");
        Note(s);
        if(s.Contains(" engine started: ")){
            if(!startupReady&&milestone<=3)ResetCards();
            return;
        }
        var a=Regex.Match(s,@"^strata generate: loaded ([\d.]+) GiB at [\d.]+ GiB/s");
        if(a.Success)dArena=a.Groups[1].Value+" GiB";
        if(s.StartsWith("strata generate: experts via mmap")){dArena="mmap";dPin="文件映射";}
        if(s.Contains("expert arena: cudaHostRegister PORTABLE ok"))dPin="整块锁页成功";
        var b=Regex.Match(s,@"(\d+) slices pinned \(([^)]+)\)");
        if(b.Success)dPin="分段锁页   "+b.Groups[1].Value+" 段  ·  "+b.Groups[2].Value;
        var result=Regex.Match(s,@"^strata serve: prompt .*?(\d+) read in (\d+) ms \(([\d.]+) tok\/s\), (\d+) generated in (\d+) ms \(([\d.]+) tok\/s\)");
        if(result.Success){
            var g=result.Groups;
            lastPre=g[3].Value+" tok/s";lastDec=g[6].Value+" tok/s";
            lastPTime="新读 "+g[1].Value+" tokens · "+g[2].Value+" ms";
            lastDTime="生成 "+g[4].Value+" tokens · "+g[5].Value+" ms";
            ShowSpeeds();
        }
    }
    void AddSpeedSample(string p,string text){
        double v;
        if(text==null||!Double.TryParse(text.Replace(" tok/s","").Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out v)||Double.IsNaN(v)||v<0)return;
        var list=p=="decode"?decSamples:preSamples;
        list.Add(v);
        if(list.Count>48)list.RemoveAt(0);
    }
    void Drain(Worker w,bool running){
        WorkerLine line;
        for(int i=0;i<250&&w.lines.TryDequeue(out line);i++){
            Packet p;
            try{p=json.Deserialize<Packet>(line.text);}catch{continue;}
            if(p==null)continue;
            if(p.kind=="plan"){
                plan=p;choiceText=live==null?"已载入配置":"下次启动  "+p.model;
                tipPresets=p.model+"\n"+selected;
            } else if(p.kind=="error"){
                if(running){Note(p.text);if(startupStarted&&!startupFrozen&&!startupReady&&!stopping)startupPhase="服务报告启动错误 · "+p.text;}else {error=p.text;choiceText="配置不可用";Note(p.text);}
            } else if(running){
                if(p.kind=="actual"){
                    actual=p;dSummary=(p.summary??"").Replace("     ·     ","  ·  ");enginePid=p.pid;
                    Stage(2,"引擎进程已创建");
                }
                if(p.kind=="ended" && p.pid==enginePid){
                    ready=false;enginePid=0;actual=null;dSummary="";dModel="";ResetCards();
                    if(startupStarted&&!startupFrozen&&!startupReady&&!stopping)startupPhase="引擎进程已退出 · 等待服务结果";
                }
                if(p.kind=="ready"&&!stopping&&!startupFailed&&!startupCancelled){
                    ready=true;startupReady=true;startupFailed=startupCancelled=false;FreezeStartup(line.timestamp);
                    startupPhase="服务已就绪 · "+p.model;dModel=p.model;Note("服务已就绪  "+p.model);
                }
                if(p.kind=="log")ReadLine(p.text);
                if(p.kind=="work" && enginePid!=0){
                    string wp=p.phase??"";
                    string ws=p.stage??"";
                    string wt=p.tool??"";
                    if(wp!=""&&(p.changed||wp!=workPhase||ws!=workStage||wt!=workTool)){
                        if(workPhase=="decode" && workStageCount.HasValue && workStageCount.Value>0)
                            Note("模型阶段 · "+WorkName(workStage,workTool)+" · 此段约 "+Tokens(workStageCount.Value)+" tokens");
                        Note("模型阶段 · "+WorkName(ws,wt));
                    }
                    if(wp==""&&workPhase=="decode"&&workStageCount.HasValue&&workStageCount.Value>0)
                        Note("模型阶段 · "+WorkName(workStage,workTool)+" · 此段约 "+Tokens(workStageCount.Value)+" tokens");
                    workPhase=wp;workStage=ws;workTool=wt;workCount=p.live_count;workTotal=p.live_total;
                    workStageCount=p.stage_count;workParallel=p.parallel;
                    ShowSpeeds();
                }

                if(p.kind=="speed" && enginePid!=0){
                    string np=p.phase??"";
                    if(np=="" && phase!=""){preSamples.Clear();decSamples.Clear();}
                    phase=np;speed=p.text??"";
                    if(phase=="prefill")AddSpeedSample("prefill",speed);
                    else if(phase=="decode")AddSpeedSample("decode",speed);
                    ShowSpeeds();
                }
            }
        }
    }
    void TickUI(){
        if(preview!=null){
            Drain(preview,false);
            if(preview.proc.HasExited){
                preview.proc.WaitForExit();Drain(preview,false);
                bool save=preview.SaveOnSuccess && preview.proc.ExitCode==0;
                preview.Dispose();preview=null;
                if(plan==null)Fail(error??"无法解析配置，请核对本机 Terminal 路径和字段。");
                else if(save)SavePreset();
            }
        }
        if(live!=null){
            Drain(live,true);
            if(live.proc.HasExited || (stopping&&DateTime.Now>deadline)){
                bool exited=live.proc.HasExited;
                long endedAt=live.ExitTimestamp;
                if(exited){live.proc.WaitForExit();Drain(live,true);Note("服务进程已退出  "+live.proc.ExitCode);if(endedAt==0)endedAt=Stopwatch.GetTimestamp();}
                else {endedAt=Stopwatch.GetTimestamp();Note("停止超时，关闭本窗口的进程组");}
                if(!startupFrozen){FreezeStartup(endedAt);if(stopping){startupCancelled=!startupReady;startupPhase=startupReady?"服务已停止":"启动已停止 · 服务进程已退出";}else{startupFailed=!startupReady;startupPhase=startupReady?"服务进程已退出":"启动失败 · 服务进程已退出";}}
                else if(stopping)startupPhase=startupReady?"服务已停止":"启动已停止";
                else startupPhase=startupReady?"服务进程已退出":"启动失败 · 服务进程已退出";
                live.Dispose();live=null;ready=stopping=false;actual=null;enginePid=0;
                dModel="";dSummary="";ResetCards();
                if(active==selected && plan!=null && preview==null){
                    id=NewId();plan=null;error=null;choiceText="正在更新参数…";
                    try{
                        stamp=File.GetLastWriteTimeUtc(selected);
                        preview=new Worker(selected,id,false);
                    }catch(Exception ex){Fail(ex.Message);}
                }
            }
        }
        bool busy=live==null&&plan!=null&&Busy(plan.port);
        dStatus=live==null?(startupFailed?"启动失败":busy?"端口占用":"未启动"):stopping?"正在停止":ready?"服务已就绪":"正在加载";
        dStatusColor=startupFailed?C("FF98A6"):busy||stopping||live!=null&&!ready?Pal.Amber:ready?Pal.Mint:Pal.OnDarkMute;
        dEndpoint=live!=null?"127.0.0.1:"+port:plan!=null?"目标  127.0.0.1:"+plan.port:selected==null?"未选择配置":preview!=null?"解析中":"配置不可用";
        string reason=preview!=null?"正在解析配置，请稍候":error!=null?"配置不可用，请重新选择":
            plan==null?"请先选择 JSON 文件或预设":null;
        string blocked=live!=null?"本窗口已有服务，请先停止":reason??(busy?"端口 "+plan.port+" 已占用":null);
        canDetail=actual!=null||reason==null;
        tipDetail=actual!=null?(plan!=null?"查看运行中和预计启动参数":"查看运行中的启动参数"):
            reason==null?"查看预计启动参数":"启动参数 · "+reason;
        canStart=blocked==null;
        tipStart=blocked==null?"启动所选配置":"启动 · "+blocked;
        canStop=live!=null&&!stopping;
        tipStop=live==null?"停止 · 本窗口没有启动服务":stopping?"正在停止，请等待服务退出":
            "停止本窗口启动的服务";
        if(actual==null)dSummary=live!=null?"等待引擎报告实际参数":selected==null?
            "选择 JSON 文件或已保存的预设":reason!=null?reason:
            "预计参数   "+(String.IsNullOrWhiteSpace(plan.summary)?"点击滑杆查看详情":plan.summary.Replace("     ·     ","  ·  "));
        if(!ready)dModel=live!=null?"启动配置 · "+runName:plan==null?"准备启动":plan.model;
        dPath=(live==null?selected:active)??"";
        dFooter=live==null?(busy?"未接管外部进程，指标留空":plan==null?"选择配置后，可查看启动参数":"配置路径"):
            "运行 "+(DateTime.Now-began).ToString(@"hh\:mm\:ss")+"     ·     服务 PID "+live.proc.Id+"     ·     "+runName;
        if(error!=null){dBadge="配置不可用";dBadgeKind=3;}
        else if(preview!=null){dBadge="正在解析…";dBadgeKind=2;}
        else if(live!=null){dBadge=choiceText;dBadgeKind=1;}
        else if(plan!=null){dBadge="已载入配置";dBadgeKind=1;}
        else if(selected==null){dBadge="";dBadgeKind=0;}
        else {dBadge=choiceText;dBadgeKind=0;}
        UpdateResources();RefreshStartupBar();KickMeters();
        if(startupBar.Animating)EnsureAnim();
        if(StateChanged())InvalidateStage();
    }
    string lastSig="";
    bool StateChanged(){
        var sb=new System.Text.StringBuilder(320);
        sb.Append(dModel).Append('|').Append(dStatus).Append('|').Append(dStatusColor.ToArgb()).Append('|').Append(dEndpoint).Append('|').Append(dSummary).Append('|').Append(dBadge).Append('|').Append(dBadgeKind).Append('|').Append(dPath).Append('|').Append(dFooter).Append('|');
        sb.Append(dArena).Append('|').Append(dPin).Append('|').Append(dPre).Append('|').Append(dDec).Append('|').Append(dPreState).Append('|').Append(dDecState).Append('|').Append(dPreNote).Append('|').Append(dDecNote).Append('|');
        sb.Append(dDevice).Append('|').Append(dVram).Append('|').Append(dRam).Append('|').Append(dGpu).Append('|').Append(dCpu).Append('|').Append(dTemp).Append('|');
        sb.Append(fVram.ToString("0.###")).Append('|').Append(fRam.ToString("0.###")).Append('|').Append(fGpu.ToString("0.###")).Append('|').Append(fCpu.ToString("0.###")).Append('|');
        sb.Append(startupBar.phase).Append('|').Append(startupBar.elapsed).Append('|').Append(startupBar.target.ToString("0.###")).Append('|').Append(startupBar.complete).Append('|').Append(startupBar.failed).Append('|');
        sb.Append(canDetail).Append('|').Append(canStart).Append('|').Append(canStop).Append('|').Append(tipDetail).Append('|').Append(tipStart).Append('|').Append(tipStop).Append('|');
        sb.Append(follow).Append('|').Append(logLines.Count).Append('|').Append(logHeadingText).Append('|').Append(logHeadingFlash).Append('|').Append(showingLog).Append('|').Append(diskPoints.Count).Append('|').Append(preSamples.Count).Append('|').Append(decSamples.Count).Append('|');
        if(diskPoints.Count>0){var d=diskPoints[diskPoints.Count-1];sb.Append(d.read.ToString("0.##")).Append('|').Append(d.write.ToString("0.##"));}
        if(preSamples.Count>0)sb.Append('|').Append(preSamples[preSamples.Count-1].ToString("0.#"));
        if(decSamples.Count>0)sb.Append('|').Append(decSamples[decSamples.Count-1].ToString("0.#"));
        string sig=sb.ToString();
        if(sig==lastSig)return false;
        lastSig=sig;return true;
    }

    // ---- details dialog (launch parameters) ----
    void Details(){
        if(plan==null&&actual==null)return;
        using(var f=new DetailForm(this,plan,actual,enginePid))f.ShowDialog(this);
    }
    [STAThread] static void Main(){
        DedupeEnvironment();
        Environment.CurrentDirectory=AppDomain.CurrentDomain.BaseDirectory;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Acquire before creating a tray icon, timer or resource sampler.
        bool owns;
        string mutexName=@"Local\StrataMonitor.Studio.Desktop";
        using(var gate=new System.Threading.Mutex(true,mutexName,out owns)){
            if(!owns){
                ShowAlreadyOpen();
                return;
            }
            try{
                if(OtherStudioInThisFolder()){
                    ShowAlreadyOpen();
                    return;
                }
#if STRATAMONITOR_RUNTIME
                try{
                    PortableRuntime.Initialize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"StrataMonitor"));
                    Environment.CurrentDirectory=PortableRuntime.DataDir;
                }catch(Exception ex){
                    MessageBox.Show("无法准备内置运行环境："+ex.Message,"Strata Monitor",MessageBoxButtons.OK,MessageBoxIcon.Error);
                    return;
                }
#endif
                Application.Run(new MonitorForm());
            }finally{gate.ReleaseMutex();}
        }
    }
    static void ShowAlreadyOpen(){
        MessageBox.Show("Strata Monitor 已在运行。如果没看到窗口，可以从系统托盘打开。","Strata Monitor 已打开",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }
    delegate bool WindowVisitor(IntPtr hwnd,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor,IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,System.Text.StringBuilder text,int cap);
    static bool HasStudioWindow(int pid){
        bool found=false;
        EnumWindows(delegate(IntPtr hwnd,IntPtr unused){
            uint owner;GetWindowThreadProcessId(hwnd,out owner);
            if(owner!=pid)return true;
            var title=new System.Text.StringBuilder(96);
            GetWindowText(hwnd,title,title.Capacity);
            if(title.ToString()!="Strata Monitor")return true;
            found=true;return false;
        },IntPtr.Zero);
        return found;
    }
    static bool OtherStudioInThisFolder(){
        string home=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        using(var current=Process.GetCurrentProcess()){
            foreach(var p in Process.GetProcesses()){
                using(p){
                    try{
                        if(p.Id==current.Id||p.SessionId!=current.SessionId||
                            !p.ProcessName.StartsWith("StrataMonitor-Studio",StringComparison.OrdinalIgnoreCase))continue;
                        string location=p.MainModule.FileName;
                        if(!File.Exists(location))continue; // retired archives that were moved while running
                        if(String.Equals(Path.GetDirectoryName(location),home,StringComparison.OrdinalIgnoreCase)&&HasStudioWindow(p.Id))return true;
                    }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
            }
        }
        return false;
    }
    // Windows can expose both HTTPS_PROXY and https_proxy. .NET Framework's
    // ProcessStartInfo.EnvironmentVariables getter copies the block into a
    // case-insensitive StringDictionary and throws on such duplicates, which
    // used to make every preset fail with "已添加项". Keep one spelling.
    static void DedupeEnvironment(){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drop=new List<string>();
        foreach(DictionaryEntry e in Environment.GetEnvironmentVariables()){
            string key=(string)e.Key;
            if(!seen.Add(key))drop.Add(key);
        }
        foreach(string key in drop){
            try{Environment.SetEnvironmentVariable(key,null,EnvironmentVariableTarget.Process);}catch{}
        }
    }
}
