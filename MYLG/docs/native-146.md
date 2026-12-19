# MYLG 1.4.6 原生面捕

## 启动器最小化后的整套应用占用

**六组配对运行的总工作集全部下降。** 均衡档平均减少 42.02 MiB（13.3%），精致档减少 44.49 MiB（14.1%）。整套应用的 CPU 均值分别变化 −0.034 和 +0.061 个百分点，各轮方向有差异，未测得稳定的 CPU 降幅。[12 次原始数据](application-146.csv)

| 指标 | 720p30 原版 1.4.5 | 720p30 新版 1.4.6 | 1080p60 原版 1.4.5 | 1080p60 新版 1.4.6 |
|---|---:|---:|---:|---:|
| 总工作集 MiB | 315.81 | 273.79 | 315.48 | 270.99 |
| 其中面捕进程 MiB | 107.08 | 67.54 | 107.41 | 67.60 |
| 其中角色进程 MiB | 177.34 | 174.24 | 179.07 | 173.55 |
| 其中托盘进程 MiB | 31.39 | 32.01 | 28.99 | 29.82 |
| 总私有提交量 MiB | 515.92 | 377.32 | 536.85 | 395.10 |
| 应用 CPU 占整机 | 1.868% | 1.834% | 2.336% | 2.398% |
| 面捕 CPU 毫秒/秒 | 228.53 | 229.40 | 246.08 | 260.26 |
| 角色 FPS | 30.00 | 29.99 | 59.98 | 59.98 |
| 接收面捕数据 Hz | 30.00 | 30.03 | 30.00 | 30.00 |

本组使用隔离桌面和同一个 640×480 MJPG 旋转人脸视频，角色窗口为标准宽度，两个输出档的面捕均为 30 Hz。两版分别编译测试入口，启动同一 Unity 播放器、真实面捕和托盘，确认 WPF 面板已释放。新版还检查发送进程确实加载了 libmediapipe.dll，且没有加载 Python 或自动回退。启动后等待 Unity 收到数据，预热 3 秒，采样约 11 秒。每档每版各 3 轮，交替顺序。总 CPU 取三个进程累计 CPU 时间差除以采样时长与逻辑处理器数。工作集按每进程采样起止读数的平均值相加，可能重复统计共享页。接收频率取播放器约第 6 至 15 秒间的包计数差。

本组包含视频文件读取与解码。1.4.5 使用 OpenCV，1.4.6 使用 Windows Media Foundation。两条路径解码同一个压缩文件时，像素数值和 CPU 开销会不同。日常连接摄像头使用 DirectShow。本组适合看整套应用在该回放下的占用。为单独比较相同输入像素下的面捕处理，下一组统一从内存中的 BGR 帧开始计时。

## 同一批未压缩画面的面捕进程对照

两档频率、每版每档各 4 轮，共 16 次独立启动。每轮预热 3 秒、测量 10 秒。下表为单轮统计量的算术平均值。各档 4 对测试中，工作集和延迟 P95 都有 4 对下降，CPU 与延迟中位数各有 3 对下降。[逐轮数据](sender-146.csv)

| 指标 | 30 Hz Python 1.4.5 | 30 Hz C++ 1.4.6 | 60 Hz Python 1.4.5 | 60 Hz C++ 1.4.6 |
|---|---:|---:|---:|---:|
| 实际接收频率 Hz | 30.00 | 30.00 | 60.00 | 60.00 |
| 面捕工作集 MiB | 99.55 | 53.77 | 99.47 | 55.08 |
| 面捕私有提交量 MiB | 170.20 | 37.07 | 169.99 | 38.31 |
| 面捕 CPU 占整机 | 1.328% | 1.279% | 2.581% | 2.332% |
| CPU 毫秒/秒 | 212.52 | 204.70 | 412.92 | 373.06 |
| 画面就绪至收到 UDP 包 P50 毫秒 | 6.066 | 5.979 | 5.899 | 5.623 |
| 画面就绪至收到 UDP 包 P95 毫秒 | 7.541 | 7.314 | 7.099 | 6.616 |
| 含文件读取至收到包 P50 毫秒 | 6.358 | 6.225 | 6.180 | 5.867 |
| 启动测试进程至首个有效包 毫秒 | 656.4 | 112.1 | 660.9 | 98.3 |

内存降幅最稳定。30 Hz 下工作集减少 45.77 MiB（46.0%），60 Hz 下减少 44.39 MiB（44.6%）。CPU 均值分别相对下降 3.68% 和 9.65%，折合整机约 0.049 和 0.249 个百分点。延迟中位数分别缩短约 0.09 和 0.28 毫秒。首包时间包含进程启动、加载库和模型以及首次推理，和连续跟踪延迟分开统计。

测试机为 Windows x64、16 个逻辑处理器、RTX 5060 Laptop。使用 [同帧测试脚本](../Tools/bench_capture146.py) 将 640×480 旋转人脸样片统一解码为 BGR24 后回放，按轮次交替启动顺序。Python 使用原版发布环境和采集脚本，在测试进程中替换文件读取器并记录收发时间。C++ 使用运行包中的发送程序及原始帧回放入口。两版都执行颜色转换、同一个 MediaPipe 模型的同步推理、表情映射、UDP 发送和接收确认。取景关闭，使用默认嘴巴幅度和临时空配置。CPU 取进程累计内核及用户时间差，工作集和私有提交量取采样时段内每秒一次共 11 个读数的平均值。表中只计发送进程。

在两版拿到 BGR 数据且尚未转成 RGB 时记录起点，另一个进程收到 88 字节本机 UDP 数据包时记录终点。使用同一 Windows [高精度计时器](https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps)。每版 30 Hz 计入 1,200 包，60 Hz 计入 2,400 包。P50 为中位数，P95 表示该轮约 95% 的包在对应时间内收到。该测试没有计入物理摄像头的曝光、设备传输、Unity 等待下一帧、显示器刷新或推流延迟。首包数据包含测试入口的开销，也不含物理摄像头启动。

## 一致性检查

| 检查内容 | 结果 |
|---|---|
| 真实模型推理，两版输入像素和时间戳相同 | 9 组配置，1,080 个有效包逐字节相同，198 个无人脸帧、重检与重新跟踪时机一致 |
| 直接输入姿态矩阵与表情系数 | 10,719 个有效包逐字节一致，876 个空帧一致，2,910 条 CAL 状态消息一致 |
| 设备校准 | 七步流程、可选单眼跳过、重试、接收中断暂停、保存、重读、取消、重置、异常文件和写入失败通过 |
| 视频和取景 | 使用文件源驱动 DirectShow 和 Media Foundation。640×480、1280×720 和 810×463 三组未压缩输入经颜色转换和缩放后与参考像素一致。镜像预览通过尺寸、方向和图像误差检查 |
| 角色接收端 | C# 接收端分别收到 C++ 和 Python 发来的 90 个有效包。人脸消失后恢复中性，越界值、坏包和超时检查通过 |
| 运行包 | 与 1.4.5 比较，141 个 Unity 播放器文件和 3,212 个运行环境文件的 SHA-256 全部相同。原有面捕模型、Python 发送代码和档位设置相同 |
| 回退保护 | 在测试副本内分别替换模型和动态库时，原生程序均返回回退信号。中文路径下仅放入原生程序、原库和模型，无解释器也能完成测试帧推理 |
| 启动器集成 | 使用最终解压包的播放器、面捕和依赖，在隔离桌面用视频代替摄像头。原生、模拟原生退出码 42 自动回退、手动 Python 均通过托盘与普通窗口测试。两次恢复期间角色和面捕进程未重启，取景、UDP 确认、面捕重启和正常退出通过 |

运行包 MYLG-Windows-1.4.6.7z 大小为 121,367,603 字节。为保留 Python 回退，压缩后比 1.4.5 增加 325,183 字节。SHA-256 为 `1c0bef1e9073b328e4276c039abc2390166adace651e39fc5245237245aaa31b`。[验收日志摘录](checks-146.txt)

这些结论针对上述测试输入。压缩视频经 Windows 和 OpenCV 的不同解码器会有像素差异，支持的文件格式和取景所用的 JPEG 编码器也不同。对宽度超过 640 的输入，原生程序的命令行预览亮度和对比度按缩放后的图像统计。需要复现旧的压缩文件解码行为时可继续使用 Tools/capture.py。真实摄像头的驱动、可用格式、帧间隔和曝光可能影响识别结果。未做真人摄像头或游戏与 OBS 并发测试。

## 启动和回退

1. 退出正在运行的旧版和托盘，再启动 [MYLG Launcher.exe](../MYLG%20Launcher.exe)。选好摄像头和面捕频率后点「启动角色和面捕」。状态栏或托盘提示会标明 C++、Python 或 Python 回退。
2. 选用之前的摄像头即可沿用设备校准。最小化后，托盘保留角色和面捕进程。取景、七步表情校准、调整嘴巴幅度和重置仍在启动器内进行。
3. 如遇摄像头驱动兼容问题，完全退出后双击 [Start-Python.cmd](../Start-Python.cmd) 即可在这次会话使用原来的 Python 面捕。命令行也可设置 `MYLG_CAPTURE_BACKEND=python`。为兼容旧版调试设置，显式设置 `MYLG_CAPTURE_COMPAT=1`、`MYLG_COMPACT_FACE=0` 或 `MYLG_COMPACT_FACE=1` 也会选择 Python。
4. 原生程序缺失、运行库不匹配、采集初始化失败或面捕异常退出时，启动器尝试一次 Python 回退。用户主动关闭面捕、关闭角色或退出时不会自动重启。意外中断时可能需要重新开始尚未完成的校准。两条路径共用模型、库和设备，文件都缺失或摄像头被独占时仍须解决相应问题。
5. 若要回到完整的 1.4.5，请退出所有实例再运行原目录中的程序。两个版本的程序文件各自独立，设备校准和本机偏好共用。修改或重置校准将影响两个版本。

## 实现与兼容性

- [C++ 采集和取景](../native/Video.cpp) 使用与原有设备列表对应的 DirectShow 序号，优先选择 640×480。通过 [Sample Grabber](https://learn.microsoft.com/en-us/windows/win32/directshow/using-the-sample-grabber) 接收 RGB24 画面，只在用户打开取景时启用异步镜像 JPEG 编码。文件回放支持 [Media Foundation Source Reader](https://learn.microsoft.com/en-us/windows/win32/medfound/processing-media-data-with-the-source-reader) 和用于复测的 640×480 顶向下 BGR24 原始帧。
- [检测器](../native/Detector.cpp) 使用 [MediaPipe Face Landmarker C 接口](https://github.com/google-ai-edge/mediapipe/blob/master/mediapipe/tasks/c/vision/face_landmarker/face_landmarker.h)。实际二进制布局按 1.4.5 所带 MediaPipe 1.4.0 Windows x64 绑定核对，使用前验证 DLL 和模型的 SHA-256。保持单人 VIDEO 模式、CPU 推理、原置信度、52 个表情系数和 4×4 姿态矩阵。模型和库未更换。
- [表情与校准](../native/Mapping.cpp) 保留眼球、独立眨眼、眉毛和微表情、五种唇形混合、头部角度及躯干跟随、七步校准和旧版设备配置。控制管道保留 0～8 档嘴巴幅度、查看取景、取消、跳过可选单眼步骤和重置。
- [发送端](../native/Capture.cpp) 保留 15、20、30、60 Hz，28、36、88 字节三种 UDP 包、接收确认、无人脸重检、启动器和角色退出监视以及管道关闭释放摄像头。只允许本机回环通信。测试选项 `--trace` 和 `--fixed-clock` 仅可搭配文件回放。
- 启动器未更换模型、贴图、相机、渲染配置、输出帧率或 Unity 播放器。为保留 [Python 回退](../Tools/capture.py)，运行包仍包含解释器及依赖。原生进程加载 .venv 中的 MediaPipe DLL，不启动 Python。请保留完整的 .venv、Build 和 Tools 目录。[第三方声明](../Tools/NativeNotices.txt)

## 复测方法

从已构建的 MYLG 项目目录使用 Windows x64 PowerShell 7。编译工具链采用 [LLVM-MinGW UCRT x86_64](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261215) 20261215，编译器为 Clang 23.1.8。该工具链压缩包 SHA-256 为 `3a8a99a53ba23f48e8f9c41214e3170a97aeb1b0b7d9dd2eb4e2c514669a2797`。将工具链的 bin、include 等目录放在 diagnostics/toolchain 下。开发环境依赖见 [requirements.txt](../requirements.txt)。

原版工作树应保留已构建的启动器和播放器。将 1.4.5 发布包解压至 diagnostics/reference145，使其包含 MYLG/.venv/Scripts/python312._pth。测试使用本地样片和临时设备文件。运行整套应用测量前先关闭其他 MYLG 角色。首次暂存使用空目录，重复测试时可在同一版本组合下给 Stage-Bench14.ps1 加上 -Refresh，测量名称每次更换。

~~~powershell
$old = (Resolve-Path ..\..\MYLG-1.4.5\MYLG).Path
$env145 = (Resolve-Path .\diagnostics\reference145\MYLG\.venv).Path
$py = '.\.venv\Scripts\python.exe'
.\Tools\Build-Capture.ps1
.\Build-Launcher.ps1
& .\diagnostics\toolchain\bin\clang++.exe -std=c++20 -static -DUNICODE -D_UNICODE -DNOMINMAX -ffp-contract=off -O2 -shared native\tests\MappingTest.cpp native\Mapping.cpp -o diagnostics\MappingTest.dll
& $py -B Tools\test_mapping146.py
& $py -B native\tests\video_check.py
& $py -B Tools\test_native146.py $old
.\Tools\test_receiver.ps1
.\Tools\test_receiver.ps1 -Native
.\Tools\Stage-Bench14.ps1 -Reference $old -PortablePython $env145
& $py -B Tools\bench_capture146.py sender146 --hz 30 60 --warmup 3 --duration 10 --rounds 4
.\Tools\Measure-Bench14.ps1 -Name paired146 -Rounds 3 -Warmup 3 -Samples 11 -Modes balanced,quality -Cases 146,145
& $py -B Tools\summarize14.py paired146
~~~

打包和复测新发布包时，先选择不存在的压缩包文件名，然后把生成的文件解压到空目录。给测试脚本传入解压后的 MYLG 目录。

~~~powershell
& $py -B Tools\Package-Runtime.py Build\MYLG-Windows-1.4.6.7z
# 解压到 diagnostics\final146 后继续
$runtime = (Resolve-Path .\diagnostics\final146\MYLG).Path
& $py -B Tools\check_package146.py (Split-Path $env145) $runtime
& $py -B Tools\test_native146.py $old --exe "$runtime\Tools\MYLG Capture.exe"
.\Tools\Test-LauncherTray.ps1 -Runtime $runtime -Backend Native
.\Tools\Test-LauncherTray.ps1 -Runtime $runtime -Backend Python
.\Tools\Test-LauncherTray.ps1 -Runtime $runtime -Backend Backup
~~~
