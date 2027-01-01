# StrataMonitor v0.1

Windows x64 上给现有 Strata 用的轻量启动与监控面板。它读取已有的 Qwen4 q4-lite CUDA JSON，显示启动阶段、生成速度、硬件占用和运行日志。它与 Strata Manager 是两个独立项目。

## 使用

1. 先安装并配置 Strata，确认已有 Qwen4 q4-lite CUDA 模型配置能正常使用。
2. 从 Release 解压，双击 `StrataMonitor.exe`，选择已有的 JSON，点运行。引擎、模型和相关文件沿用 JSON 中的路径，程序不改写原 JSON。
3. 程序从现有 Strata 安装寻找 Control（含 Python），无需额外安装一套 Python。支持标准 Windows Strata 安装，也会查找配置或程序附近的 Strata 目录。运行数据、预设及随程序解出的界面组件保存在当前用户的本地应用数据目录中。

发布包仅含 `StrataMonitor.exe` 与 `README.md`。不附带 Strata Control、Python、推理引擎、CUDA 或模型。现阶段仅支持本机回环地址上的 Windows CUDA 配置。独立维护，非 Strata 官方产品。

## 从源码编译

需要 Windows、.NET Framework 4.8，以及 Visual Studio Build Tools 的 C++ 工具和 Windows SDK。在 x64 Native Tools 命令提示符中运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1`，输出位于 `build`。

内嵌的思源黑体派生字库和 Phosphor 图标附带各自许可，见 `ArenaAssets`。
