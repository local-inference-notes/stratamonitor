
#if STRATAMONITOR_RUNTIME
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

static class PortableRuntime {
    public static string DataDir { get; private set; }
    public static string BundleDir { get; private set; }
    public static string FindControl(string config) {
        var choices=new System.Collections.Generic.List<string>();
        foreach(var origin in new[]{Path.GetDirectoryName(Path.GetFullPath(config)),AppDomain.CurrentDomain.BaseDirectory}) {
            for(var d=new DirectoryInfo(origin);d!=null;d=d.Parent) {
                choices.Add(Path.Combine(d.FullName,"control"));
                choices.Add(Path.Combine(d.FullName,"Strata","control"));
            }
        }
        string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Strata\components\control");
        if(Directory.Exists(installed)) {
            try {
                var js=new System.Web.Script.Serialization.JavaScriptSerializer();
                var active=js.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(Path.Combine(installed,"active.json")));
                var folder=Convert.ToString(active["folder"]);
                if(Path.GetFileName(folder)==folder)choices.Add(Path.Combine(installed,folder));
            }catch{}
            var versions=new System.Collections.Generic.List<DirectoryInfo>(new DirectoryInfo(installed).GetDirectories());
            versions.Sort((a,b)=>{ Version av,bv; if(!Version.TryParse(a.Name,out av))av=new Version(0,0); if(!Version.TryParse(b.Name,out bv))bv=new Version(0,0); return bv.CompareTo(av); });
            foreach(var d in versions)choices.Add(d.FullName);
        }
        foreach(string dir in choices)
            if(File.Exists(Path.Combine(dir,@"python\python.exe"))&&File.Exists(Path.Combine(dir,@"serve\server.py")))return dir;
        throw new FileNotFoundException("找不到 Strata Control。请先通过 Strata 启动一次模型，让它准备好运行环境。");
    }
    public static string Adapter { get { return Path.Combine(BundleDir,"adapter-wing.py"); } }
    public static string Assets { get { return Path.Combine(BundleDir,"ArenaAssets"); } }

    [DllImport("kernel32.dll", EntryPoint="LoadLibraryExW", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string fullPath,IntPtr file,uint flags);

    static readonly string[] Required = {

        @"ArenaAssets\MonitorHanSans-Regular.ttf","adapter-wing.py","Studio.DirectText.Native.dll"
    };
    static bool Ready(string path) {
        if(!File.Exists(Path.Combine(path,".ready")))return false;
        foreach(string name in Required)if(!File.Exists(Path.Combine(path,name)))return false;
        return true;
    }

    public static void Initialize(string root) {
        root=Path.GetFullPath(root);
        DataDir=Path.Combine(root,"data");
        Directory.CreateDirectory(DataDir);
        string store=Path.Combine(root,"runtime");
        Directory.CreateDirectory(store);
        using(Stream payload=typeof(PortableRuntime).Assembly.GetManifestResourceStream("StrataMonitor.Runtime.zip")){
            if(payload==null)throw new InvalidDataException("缺少内置运行环境。");
            string id;
            using(var hash=SHA256.Create())
                id=BitConverter.ToString(hash.ComputeHash(payload)).Replace("-","").Substring(0,24).ToLowerInvariant();
            string dest=Path.Combine(store,id);
            if(!Ready(dest)){
                string stage=Path.Combine(store,".s-"+Guid.NewGuid().ToString("N").Substring(0,8));
                Directory.CreateDirectory(stage);
                string prefix=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
                payload.Position=0;
                using(var zip=new ZipArchive(payload,ZipArchiveMode.Read,true)){
                    foreach(var entry in zip.Entries){
                        string target=Path.GetFullPath(Path.Combine(stage,entry.FullName.Replace('/',Path.DirectorySeparatorChar)));
                        if(!target.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("运行环境包含无效路径。");
                        if(String.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(target);continue;}
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using(var input=entry.Open())
                        using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            input.CopyTo(output);
                    }
                }
                foreach(string name in Required)
                    if(!File.Exists(Path.Combine(stage,name)))throw new InvalidDataException("内置运行环境不完整。");
                File.WriteAllText(Path.Combine(stage,".ready"),id);
                if(Directory.Exists(dest))Directory.Move(dest,dest+".incomplete-"+Guid.NewGuid().ToString("N"));
                Directory.Move(stage,dest);
            }
            BundleDir=dest;
        }
        if(LoadLibraryEx(Path.Combine(BundleDir,"Studio.DirectText.Native.dll"),IntPtr.Zero,0x900)==IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"无法加载内置 DirectWrite 组件。");
    }
}
#endif

