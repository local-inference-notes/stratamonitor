"""Small adapter for the installed Strata Control. stdout is reserved for WinForms."""
import _thread, copy, hashlib, json, os, re, subprocess, sys, threading, time
from pathlib import Path

home = Path(os.environ["STRATAMONITOR_DATA_DIR"])
terminal = Path(os.environ["STRATAMONITOR_CONTROL_DIR"])
source = Path(sys.argv[1])
session = home / "runs" / sys.argv[2]
wire = sys.stdout
mutex = threading.Lock()
sensitive = re.compile(r"(?i)api[-_ ]?key|passw(or)?d|secret|authorization|bearer|credential|access[-_]?token|auth[-_]?token|private[-_]?key|\bsk-[\w-]{8,}|(?:^|[-_ ])(?:token|auth|key|cookie|password|passwd)(?:$|[= :])")

def send(kind, **fields):
    with mutex:
        print(json.dumps(dict(kind=kind, **fields)), file=wire, flush=True)

def require(ok, why):
    if not ok:
        send("error", text=why)
        raise SystemExit(2)

def check(c):
    require(isinstance(c, dict), "需要 Manager 导出的 JSON 对象")
    for k in ("arch","backend","exe","cwd","tokenizer","model_name","args","host","port"):
        require(c.get(k), "缺少字段 " + k)
    require(c["arch"] == "qwen4exp_q4_lite" and c["backend"] == "cuda", "仅支持 Qwen4 q4_lite CUDA 导入配置")
    require(c["host"] == "127.0.0.1" and type(c["port"]) is int and 1 <= c["port"] <= 65535, "需要本机 127.0.0.1 和有效端口")
    allowed = set("api_key arch args backend cwd drafting effort env exe expert_profile_save expert_profile_save_every gpu gpus_asked host lib_dirs log model_name mtp open_browser port qwen4_mtp qwen4_mtp_mode qwen4_mtp_spec reasoning_budget_tokens thinking tokenizer user_args vision".split())
    require(not (set(c)-allowed), "包含未支持的配置字段，无法安全启动 " + ", ".join(sorted(set(c)-allowed))[:100])
    engine = Path(c["exe"])
    require(engine.name.lower()=="strata.exe" and engine.is_absolute() and engine.is_file(), "找不到 strata.exe")
    require(Path(c["cwd"]).is_dir() and Path(c["tokenizer"]).is_dir(), "模型目录或 tokenizer 目录不存在")
    vis = c.get("vision") or {}
    if vis:
        require(isinstance(vis,dict) and Path(vis.get("exe","")).resolve()==engine.resolve().with_name("strata-vision.exe") and Path(vis["exe"]).is_file(), "需要同包 strata-vision.exe")
    require(isinstance(c.get("env",{}),dict), "env 必须为对象")
    for k,v in c.get("env",{}).items():
        require(re.fullmatch("[A-Za-z_][A-Za-z_0-9]*",k) and isinstance(v,(str,int,float)) and not sensitive.search(k), "不支持凭证或格式异常的 env 项")
    for name in ("args","user_args"):
        a = c.get(name,[])
        require(isinstance(a,list) and all(isinstance(x,str) and not re.search(r"[\0\r\n]",x) for x in a), name+" 必须为字符串数组")
        require(not any(sensitive.search(x) for x in a), "拒绝可能写入引擎日志的凭证参数")
    require("--pack" in c["args"] and "--native" in c["args"], "需要 --pack 和 --native 模型参数")

def isolate(c):
    # Keep model files, Manager logs, and the BAT's cache untouched.
    state = home/"state"/hashlib.sha256(str(source.resolve()).lower().encode()).hexdigest()[:16]
    c["log"] = str(session/"engine.log")
    if c.get("expert_profile_save"):
        c["expert_profile_save"] = str(state/"learned.bin")
    for name in ("args","user_args"):
        a = c.get(name,[])
        for i,x in enumerate(a):
            for flag,dest in (("--conversation-spill-dir",state/"spill"),("--expert-profile-save",state/"learned.bin")):
                if x == flag:
                    require(i+1<len(a), flag+" 缺少路径")
                    a[i+1]=str(dest)
                elif x.startswith(flag+"="):
                    a[i]=flag+"="+str(dest)
    return state

def describe(argv, env):
    diff = []
    for k,v in sorted(env.items()):
        if (os.environ.get(k)==v and k not in cfg.get("env",{})) or sensitive.search(k):
            continue
        if k.upper()=="PATH" and os.environ.get("PATH"):
            v=v.replace(os.environ["PATH"],"%PATH%")
        diff.append(k+"="+str(v))
    command = subprocess.list2cmdline(argv)
    def value(key):
        return argv[argv.index(key)+1] if argv.count(key)==1 and argv.index(key)+1<len(argv) else ""
    parts = [(n,value(k)) for n,k in [("上下文","--max-context"),("Prefill","--prefill"),("KV","--kv"),("预测步数","--spec"),("PLE I/O","--ple-io"),("显存预留 MiB","--vram-reserve-mib")]]
    summary="     ·     ".join(n+"  "+v for n,v in parts if v)
    launcher = subprocess.list2cmdline([sys.executable,"-B","-u",Path(__file__).name,str(source),session.name,"start"])
    info = (str(source)+"\n\n启动器  "+launcher+"\n\n服务入口  "+str(server.__file__)+"\n"+subprocess.list2cmdline(options)+
            "\n\n工作目录  "+cfg["cwd"]+"\n引擎命令\n"+command+
            "\n\n启动器环境\n清除 STRATA_NO_HANDOVER、PYTHONHOME、PYTHONPATH\nPYTHONUTF8=1  PYTHONNOUSERSITE=1  STRATA_KEEP_LEFTOVERS=1  STRATA_NO_PRESET=1"+
            "\n\n引擎环境差异（含 JSON 显式值）\n"+"\n".join(diff)+
            "\n\n本次日志  "+cfg["log"])
    return dict(text=info, summary=summary)

def follow():
    path=Path(cfg["log"])
    while not path.exists():
        time.sleep(.12)
    with path.open(encoding="utf-8",errors="replace") as f:
        partial=""
        while True:
            line=f.readline()
            if not line:
                time.sleep(.15)
                continue
            partial+=line
            if partial.endswith("\n"):
                if not sensitive.search(partial):
                    send("log",text=partial.strip()[:4096])
                partial=""

def watch_speed(svc):
    # Same counters as 0.1.89's Monitor. PP positions include the cached
    # prefix, so only subtract positions observed within this request.
    key = previous_pp = ignored_pp = base = None
    last_stage = None
    last_emit = 0.0
    stage_base = None
    while True:
        time.sleep(.1)
        with svc.status_lock:
            states = svc.live_reqs
            st = next(reversed(states.values()))[0] if states else svc.status
            active = st.get("busy") and st.get("generated") is not None
            phase = ("decode" if st.get("first_token") is not None else "prefill") if active else ""
            request = st.get("started") if active else None
            pp = getattr(svc.engine, "progress", None)
            count = st.get("generated") if phase == "decode" else None
            raw_stage = st.get("phase") or ""
            raw_tool = st.get("tool") or ""
            prompt_total = st.get("prompt_tokens") if active else None
            parallel = max(len(states), 1 if active else 0)
            if phase == "prefill" and pp and not getattr(svc.engine, "batch", 0) and parallel <= 1:
                count = pp[0]
            now = time.monotonic()
        current = (request, phase)
        if key != current:
            # GEN replaces the previous prompt's PP tuple after its first chunk.
            ignored_pp = previous_pp
        if phase == "prefill" and pp is ignored_pp:
            count = None
        if phase == "prefill":
            stage, tool = "prefill", ""
            if count is not None and pp:
                prompt_total = pp[1]
        elif phase == "decode":
            tool = ""
            if raw_stage == "thinking":
                stage = "thinking"
            elif raw_stage == "answering":
                stage = "answering"
            elif raw_stage.startswith("writing a tool call:"):
                stage = "tool"
                if re.fullmatch(r"[A-Za-z0-9_.:/-]{1,48}", raw_tool):
                    tool = raw_tool
            elif raw_stage == "tool call complete":
                stage = "tool_ready"
            else:
                stage = "decode"
        else:
            stage, tool = "", ""
        stage_key = (current, stage, tool)
        two_valid_counts = type(count) is int and count >= 0 and type(stage_base) is int and count >= stage_base
        changed = stage_key != last_stage
        if changed:
            stage_base = count if phase == "decode" else None
            two_valid_counts = phase == "decode" and type(count) is int and count >= 0
        if changed or (phase and now-last_emit >= .45):
            send("work", phase=phase, stage=stage, tool=tool, live_count=count,
                 live_total=prompt_total if phase == "prefill" else None,
                 stage_count=count-stage_base if phase == "decode" and two_valid_counts else None,
                 parallel=parallel, changed=changed)
            last_stage, last_emit = stage_key, now
        if key != current:
            key, base, start, due = current, count, now, now + 3
            send("speed", phase=phase, text="—")
        elif phase:
            if count is None or base is None or count < base:
                base, start = count, now
            if now >= due:
                value = "—"
                if base is not None and count > base:
                    value = f"{(count-base)/(now-start):.1f} tok/s"
                send("speed", phase=phase, text=value)
                base, start, due = count, now, now + 3
        previous_pp = pp

def launch():
    session.mkdir(parents=True,exist_ok=False)
    (state/"spill").mkdir(parents=True,exist_ok=True)
    # Only a disposable path is exposed to the settings writer. Keep auth in memory.
    shadow.write_text("{}",encoding="utf8")
    server.parse_config_text=lambda text,path: copy.deepcopy(cfg)
    server.refresh_qwen4_gguf_profile=lambda *a: None
    original=server.popen
    def observe(what,args,role="engine",**kw):
        p=original(what,args,role=role,**kw)
        if role=="engine":
            send("actual",pid=p.pid,**describe(args,kw["env"]))
            def watch_exit():
                p.wait()
                send("ended",pid=p.pid)
            threading.Thread(target=watch_exit,daemon=True).start()
        return p
    server.popen=observe
    if sys.argv[4:] == ["live"]:
        class MonitoredService(server.Service):
            def __init__(self, *args, **kwargs):
                super().__init__(*args, **kwargs)
                threading.Thread(target=watch_speed, args=(self,), daemon=True).start()
        server.Service = MonitoredService
    def stop():
        sys.stdin.readline()
        _thread.interrupt_main()
    threading.Thread(target=stop,daemon=True).start()
    threading.Thread(target=follow,daemon=True).start()
    def lifecycle(kind,data):
        if kind=="ready" and data["model_state"]=="ready":
            send("ready",model=data["model_id"],port=data["bound_port"])
    return server.main(options,lifecycle_event=lifecycle)

class Console:
    encoding="utf-8"
    def flush(self): pass
    def isatty(self): return False
    def write(self,s):
        if s.strip() and not sensitive.search(s) and re.search("error|failed|warning|loading|drafting|stopping|exception",s,re.I):
            send("log",text=s.strip()[:800])
        return len(s)

if __name__=="__main__":
    if sys.stdin.readline().strip()!="GO":
        sys.exit(1)
    sys.stdout=sys.stderr=Console()
    try:
        require(source.suffix.lower()==".json" and source.is_file(), "请选择已有的 .json 文件")
        require(source.stat().st_size<1024*1024,"配置大于 1 MiB")
        cfg=json.loads(source.read_text(encoding="utf-8-sig"))
        check(cfg)
        state=isolate(cfg)
        shadow=session/"runtime.json"
        options=["--engine","strata","--config",str(shadow),"--host",cfg["host"],"--port",str(cfg["port"]),"--offline"]
        require((terminal/"serve/server.py").is_file(),"找不到现有 Strata Control 的服务代码")
        sys.path.insert(0,str(terminal))
        from serve import server
        if sys.argv[3]=="start":
            sys.exit(launch())
        shaped=server.vision_policy(server.apply_vision_defaults(server.with_component_engine(copy.deepcopy(cfg))))
        argv=[cfg["exe"],"--serve",*server.engine_args(shaped,cfg["exe"],announce=False)]
        env=server.child_env(shaped,offline=True)
        server.configure_batch_telemetry_env(env,shaped,None)
        send("plan",model=cfg["model_name"],port=cfg["port"],**describe(argv,env))
    except json.JSONDecodeError as exc:
        send("error",text="JSON 格式错误，第 %d 行第 %d 列"%(exc.lineno,exc.colno))
        sys.exit(2)
    except Exception as exc:
        send("error",text=type(exc).__name__+" · "+str(exc)[:300] if not sensitive.search(str(exc)) else "配置或服务异常，敏感信息已隐藏")
        sys.exit(2)
