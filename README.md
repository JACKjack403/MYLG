# MYLG VTuber Studio ｜ 一颗摄像头，让你的虚拟角色开播

## 免费开源的 VTuber 直播工具

只需要一台普通摄像头，就能驱动 3D 角色进行直播。MYLG 是一个免费使用、源码公开的 Windows VTuber Studio，支持面部捕捉、表情识别、动作跟随和 OBS 直播输出。无需订阅、无需付费授权，也不需要昂贵的专业设备。

## Free and Open VTuber Streaming Tool

Use a regular webcam to drive your 3D avatar and start streaming. MYLG is a free-to-use Windows VTuber Studio with publicly available source code. It supports face tracking, expression recognition, body motion following, and OBS streaming output—no subscription, paid license, or expensive professional equipment required.

**免费下载 / Free Download:** [下载最新版本 MYLG 1.4.8 / Download the latest MYLG 1.4.8](https://github.com/JACKjack403/MYLG/releases/latest)

- 完全免费使用 / Free to use
- 普通摄像头即可面捕 / Face tracking with a regular webcam
- 支持 OBS 直播和录制 / OBS streaming and recording support
- 多种性能模式，适合不同电脑 / Multiple performance modes for different PCs
- 适合直播、视频制作和个人虚拟形象展示 / Made for streaming, video creation, and virtual avatar presentation

用一台摄像头，免费开启你的虚拟直播。

Start your virtual streaming journey for free—with just one webcam.

[1.4.8 贴边绿幕](https://github.com/JACKjack403/MYLG/releases/tag/v1.4.8) · [1.4.7 游戏同开](https://github.com/JACKjack403/MYLG/releases/tag/v1.4.7) · [1.4.6 原生面捕](https://github.com/JACKjack403/MYLG/releases/tag/v1.4.6) · [1.4.5 托盘模式](https://github.com/JACKjack403/MYLG/releases/tag/v1.4.5)

**和大型游戏一起运行**　启动角色后，把启动器最小化到托盘。1.4.8 继续精简镜头外的服装网格，限制 D3D11 排队帧数，并调整原生面捕线程的调度。原有画质、帧率和 OBS 场景可以继续用。[画面对比、并发测试与限制](MYLG/docs/perf-148/README.md)

**减少 OBS 采集面积**　先停止角色，在「OBS 输出」选「贴边绿幕」，导入并切换到「MYLG 贴边绿幕」场景集合。重新启动角色，检查 OBS 预览。1080p 档的采集窗口从 1920 × 1080 缩至 952 × 1080，人物高度和内部渲染分辨率保持不变。自建场景请把左右裁切清零，按原中心对齐。切回原尺寸时请同时切回原场景。极限模式保留 400 × 384 特写。

高负载时若角色动作不稳，请先退出托盘，再运行 [Start-Standard.cmd](MYLG/Start-Standard.cmd) 恢复默认调度。要恢复原有渲染路径，可用 [Start-Original.cmd](MYLG/Start-Original.cmd)。

使用 `MYLG Launcher.exe` 启动。最小化后，托盘管理角色和面捕，图形界面释放内存。单击托盘图标或再次启动程序即可恢复界面。若想保留传统任务栏窗口，完全退出后双击 [Start-NoTray.cmd](MYLG/Start-NoTray.cmd)。

面捕优先使用 C++，保留 1.4.5 的模型、表情映射和校准文件。启动器会在原生面捕不可用时尝试 Python。查看面捕状态栏或托盘提示可以确认当前路径。要手动选回 Python，请退出托盘后双击 [Start-Python.cmd](MYLG/Start-Python.cmd)。[查看 1.4.6 原生面捕记录](MYLG/docs/native-146.md)

![MYLG 1.4.3 启动器与角色舞台](MYLG/docs/launcher.png)

- **先看效果**　关闭面捕，点「仅启动角色」。主页用 15 张预渲染帧表现眨眼和呼吸，切到其他窗口时暂停待机动画。
- **让角色跟着你动**　开启面捕并校准。MediaPipe 在本机处理摄像头画面，Unity 根据头部转动估算上身动作。
- **接入直播**　在「OBS 输出」中选择「导入 OBS 场景集合」，切换到与绿幕尺寸对应的场景集合并检查取景。已有同名集合会保留原设置。

## 从源码运行

准备 Windows x64、PowerShell、.NET Framework 4.x、Unity 6000.3.30f1（含 Windows 构建支持）、Python 3.12 及 LLVM-MinGW x86_64 UCRT 工具链。请先关闭打开此项目的 Unity 编辑器。在仓库根目录运行以下命令，将 Unity 和编译器路径换成本机安装位置。使用已解压的 Windows 运行包时无需自行编译。

~~~powershell
$app = ".\MYLG"
py -3.12 -m venv "$app\.venv"
& "$app\.venv\Scripts\python.exe" -m pip install -r MYLG/requirements.txt
& "$app\Build-Windows.ps1" -Editor 'D:\Unity\6000.3.30f1\Editor\Unity.exe'
& "$app\Tools\Build-Capture.ps1" -Compiler 'C:\llvm-mingw\bin\clang++.exe'
& "$app\Build-Launcher.ps1"
& "$app\MYLG Launcher.exe"
~~~

使用随附 FBX 即可构建。若要重新导出角色或生成独立预览程序，请安装 Blender 并按[开发与操作手册](MYLG/README.md)调整脚本路径。手册中部分历史测试链接指向本地诊断文件，公开源码包未收录这些记录。多个实例共用 UDP 39540，请一次只运行一个版本。

## 素材与致谢

- **角色模型**　示例模型由《原神》芙宁娜（Furina）模型修改而来。原角色设计归米哈游所有。本项目为非官方作品。

- 项目由 [JACKjack403](https://github.com/JACKjack403) 整理，基于 MYLG 1.4.3。随附角色的 [Blender 源文件](Model/A-Original.blend) 和 [Unity 模型](MYLG/Assets/OCLive/Avatar.fbx) 来自该版本工程。替换角色时需要适配骨骼和表情绑定。
- [启动器舞台](MYLG/Launcher/Stage/)使用角色离线渲染帧和 AI 生成的极光背景，附[背景提示词](MYLG/Launcher/Stage/Aurora.prompt.txt)。首页截图来自 1.4.3 发布包。
- 面捕使用 Google MediaPipe 的 [Face Landmarker 模型](https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task) 和 OpenCV。详见 [Python 依赖](MYLG/requirements.txt)与 [Unity 包清单](MYLG/Packages/manifest.json)。
- [上身跟随实现](MYLG/Assets/OCLive/UpperBodyFollow.cs)参考了 [Warudo 的身体联动说明](https://docs.warudo.app/docs/mocap/face-tracking)。直播场景适配 [OBS Studio](https://obsproject.com/)。

项目尚未指定统一许可证。第三方组件遵循各自许可，复用角色、贴图或代码前请向相应权利人确认授权。

