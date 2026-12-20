# MYLG 1.4.8 · 角色舞台

**和大型游戏一起运行**　启动角色后，把启动器最小化到托盘。1.4.8 继续精简镜头外的服装网格，限制 D3D11 排队帧数，并调整原生面捕线程的调度。原有画质、帧率和 OBS 场景可以继续用。[画面对比、并发测试与限制](docs/perf-148/README.md)

**减少 OBS 采集面积**　先停止角色，在「OBS 输出」选「贴边绿幕」，导入并切换到「MYLG 贴边绿幕」场景集合。重新启动角色，检查 OBS 预览。1080p 档的采集窗口从 1920 × 1080 缩至 952 × 1080，人物高度和内部渲染分辨率保持不变。自建场景请把左右裁切清零，按原中心对齐。切回原尺寸时请同时切回原场景。极限模式保留 400 × 384 特写。

高负载时若角色动作不稳，请先退出托盘，再运行 [Start-Standard.cmd](Start-Standard.cmd) 恢复默认调度。要恢复原有渲染路径，可用 [Start-Original.cmd](Start-Original.cmd)。

**原生面捕**　运行 [MYLG Launcher.exe](MYLG%20Launcher.exe)，打开「摄像头面捕」后启动角色。面捕状态栏和托盘提示会显示当前使用的 C++ 或 Python。使用原有摄像头时，已保存的七步校准仍然有效。原生程序缺失、无法初始化或运行异常退出时，启动器会尝试一次 Python 回退。

如需手动使用 Python 面捕，请完全退出托盘和角色后双击 [Start-Python.cmd](Start-Python.cmd)。两条路径共用同一个模型、MediaPipe 动态库和设备校准文件，请保留整个 .venv 目录。[查看 1.4.6 的实测与开发复测步骤](docs/native-146.md)。

**后台运行**　启动角色后，最小化启动器即可释放图形界面。单击系统托盘里的 MYLG 图标，或再次运行 [MYLG Launcher.exe](MYLG%20Launcher.exe)，可回到原会话。右键托盘图标可查看绿幕或退出。想保留任务栏窗口，请先完整退出，再用 [Start-NoTray.cmd](Start-NoTray.cmd) 启动。

Python 回退路径自动检查模型和依赖，匹配时省略未使用的关键点转换。原模型、识别频率和校准方式保持不变。程序根据相机和骨骼位置跳过画面下方的部分服装三角形，保留所有原始模型数据。参见 [1.4.4 与 1.4.5 对照、回退和复测方法](docs/background-145.md)。

## 1.4.4 运行优化记录

**运行优化版**　从 [MYLG Launcher.exe](MYLG%20Launcher.exe) 启动即可使用。均衡档在本机 30 Hz 面捕回放中，角色工作集从 430.38 降至 168.90 MiB，专用显存从 191.52 降至 79.40 MiB。计入启动器和面捕后，总工作集下降 39.4%。[实测范围与复测方法](docs/performance.md) · [恢复原版渲染启动一次](Start-Original.cmd)

[启动 MYLG](MYLG%20Launcher.exe) · [主界面](diagnostics/modes/Launcher-balanced.png) · [5 秒待机演示](diagnostics/v143/Stage.mp4) · [OBS 导入位置](diagnostics/v143/OBS.png)

先关闭其他版本的启动器和角色。底栏可以选性能模式、输出帧率、摄像头和面捕频率。要单独启动角色，先关掉「摄像头面捕」开关。打开启动器本身只枚举设备，选择「启动角色和面捕」才会开始采集。各版本共用摄像头校准、动作设置、性能偏好和 UDP 39540。

## 角色与 OBS

- **待机动画**　主页只保留正面视角。点击左下角背景名称（默认「极光湖畔」），可以换背景或关闭「待机动画」。偏好单独保存在本机。动画默认开启，独立于 Windows 界面动画设置。
- **导入场景**　从顶部「OBS 输出」选择标准或窄绿幕，点击「导入 OBS 场景集合」。极限模式自动选择头颈特写。已有同名集合时保留原设置。如 OBS 正在运行，使用结束后重启 OBS，再从「场景集合」选择对应的「MYLG」「MYLG 窄绿幕」或「MYLG 极限」。
- **面捕**　启动前在顶部「动作设置」切换 12 项动作。运行面捕后可查看取景或进行七步「表情校准」。按 Esc 退出当前面板。提前退出校准会取消本次未完成的步骤。

## 原版 1.4.3 启动器资源占用

用原模型离线渲染 15 张透明帧，按动作节奏显示眨眼和呼吸。主页无需启动 Unity、面捕或视频解码进程。失焦、最小化、查看取景或校准时暂停，暂停约 1.5 秒后释放闲置帧。此功能只影响主页，直播输出和面捕仍按所选帧率工作。

| 启动器状态 | 采样时长 | 动画更新 | CPU 占整机 | 进程工作集 |
| --- | ---: | ---: | ---: | ---: |
| 前台 | 6 秒 | 31 | 0.1302% | 169.83 MiB |
| 失焦 | 10 秒 | 0 | 0.0098% | 138.45 MiB |
| 最小化 | 约 10 秒 | 0 | 0.0098% | 120.76 MiB |

本机 16 个逻辑处理器，使用隔离桌面加载启动器窗口。工作集为每段结束时的值。短时测量受计时精度影响，不包含直播、OBS 或摄像头。恢复窗口后动画已重新播放。[原始测量](diagnostics/v143/idle.csv) · [交互检查](diagnostics/v143/launcher.log) · [隔离 OBS 导入](diagnostics/v143/scenes.log) · [样例视频与模拟表情校准](diagnostics/v143/calibration.log)

## 旧版记录

以下为历史界面和性能说明，操作入口以本页上方的 1.4.3 说明为准。

### MYLG 1.4.2 实验版 · 启动器更新

[动作设置](diagnostics/v142/motion.png) · [校准过程](diagnostics/v142/cal-speech.png)

先退出其他版本的角色和启动器。选择性能模式，再点「仅启动角色」或「启动角色和面捕」。本版沿用 1.4.1 的四档性能模式、OBS 场景和本机偏好。不同版本共用摄像头校准和动作设置，在一个版本里保存的修改会影响另一个版本。

- **预览角度**　点击画像底部的缩略图直接选择角度，也可使用两侧箭头。预览使用实机静帧。运行面捕后，点「查看取景」才能看到本机镜头画面。
- **动作设置**　角色停止时，打开「动作设置」调整 12 个开关。修改自动保存，点「返回」或按 Esc 回到性能模式。
- **摄像头面捕**　启动前打开开关会显示「随角色启动」。运行时显示连接或跟踪状态。更换设备或频率前请先关闭面捕。按 Esc 可先关闭取景，再退出设置。退出表情校准会取消尚未完成的步骤。

本版验证记录包括[启动器交互](diagnostics/v142/launcher.log)、[校准联调](diagnostics/v142/calibration.log)及 [OBS 场景与配置兼容性](diagnostics/v142/scenes.log)。联调使用样例视频和模拟表情输入。下文的性能数据属于各自标注的历史版本。

## 1.4.1 实验版 · 新增极限模式

[启动 MYLG](MYLG%20Launcher.exe) · [查看四档占用和头发测试](diagnostics/v141/README.md) · [查看 11 秒动作演示](diagnostics/v141/Extreme.mp4)

先关闭其他版本的角色和启动器。选择第四档「极限模式」后点击「启动角色和面捕」。使用原本的口型、校准、表情和动作设置。极限模式首次默认为 30 FPS、面捕 30 Hz，可选 60 FPS 和 15、20、30、60 Hz 面捕。单独记住这一档的偏好。原来的精致、均衡、省资源和窄绿幕选项都保留。

- **预览**　点击画像下方的箭头，切换六张 Unity 实机静帧。启动后输出 400×384 绿幕，头部像素密度以 540p 省资源档为基准。保持两倍超采样。转头或探身时，镜头会随接近画框的发丝小幅移动，发梢无法同时放下时略微拉远。
- **OBS**　停止角色，点「OBS · 极限」，导入「MYLG 极限」场景集合。如果 OBS 正在运行，结束手头录制后重开。选用新集合并启动角色。自建窗口采集请保持四边裁切均为 0，勿套用旧版左右裁切。头部适合按原始像素显示，放很大时建议用精致档。
- **切换**　停止角色后再切回其他模式。OBS 请同时切回对应的「MYLG」或「MYLG 窄绿幕」。三个集合分别保存，导入不会覆盖现有场景。

## 旧版说明

下方内容是 1.4 及更早版本的历史记录，原版另存于各自的发布目录。

# MYLG 1.4 实验版 · Make You Live Again

**[启动 1.4 实验版](MYLG%20Launcher.exe) · [1.3 与 1.4 的测试记录](diagnostics/v14/README.md) · [录制并发数据](diagnostics/v14/game-finalrace-summary.csv)**

请先退出其他版本的角色和启动器。1.4 继续使用已保存的校准、动作和帧率设置。标准窗口仍是 16∶9，已有的 OBS 场景可继续用。应用不依赖测试用的 OBS 或竞速程序。

## 试用窄绿幕

1. 停止角色，点击启动器右下角的 **OBS · 标准**，选择 **窄绿幕（实验）**。窗口仅移除左右部分绿幕，角色本身、画幅高度、输出帧率和面捕频率都保留原值。
2. 从同一菜单选 **导入场景集合「MYLG 窄绿幕」**。如果 OBS 正在运行，结束当前录制后重开。选择对应集合，启动角色并检查预览。原有「MYLG」场景保留。自建场景请将左右裁切改为 0，按原人物高度和中心重新定位。
3. 本机测试录制中，系统显卡监控信息会出现在窗口左上方。窄窗口中它更靠近人物。直播前先看一眼 OBS 预览，有遮挡时关闭该窗口的性能浮窗，或回到标准模式。
4. 切回时，先停止角色，点 **OBS · 窄绿幕**，选择 **标准绿幕**，同时在 OBS 选择原场景集合。启动器单独记住窗口选项，不会改写 1.3 的 OBS 布局。

## 试用精简面捕

默认仍走标准解析。只有经测试的模型和依赖组合可启用精简解析，首次识别会自动核对输出。运行下方脚本可以用精简模式启动一次，关闭该实例并从常规启动器重新打开即可恢复。无需重做校准。

[使用精简面捕启动](Start-Compact.cmd)

下文保留各版历史文档。1.4 的 OBS 菜单和测试结果以上方说明为准。

# MYLG 1.3 · Make You Live Again

**[启动 MYLG 1.3](MYLG%20Launcher.exe) · [1.2 与 1.3 资源对比及质量验收](diagnostics/v13/README.md) · [逐轮采样](diagnostics/v13/comparison.csv)**

1.3 延续 1.2 的模型、面捕校准、动作开关、窗口尺寸和帧率选项。请先退出旧版角色与启动器，再打开本目录的启动器。原有 OBS 窗口采集仍使用 MYLG。最小化启动器即可在后台运行，用「收起绿幕」管理角色窗口。无需重新导入 OBS 或重新校准。

新版让面捕进程按需加载绘图组件，取景编码独立于动作发送。启动器通过窗口与进程事件处理状态变化。Unity 保留原始双倍超采样和输出尺寸，将人物区域与两侧背景分开合成，复用同一帧的上身变换，并将部分诊断计算留给回归测试。

排查显示兼容问题时，直接启动 Unity 可传 `--full-resolve` 使用全幅合成。若需排查 Python 依赖兼容性，可在启动面捕前仅为本次进程设置 `MYLG_CAPTURE_COMPAT=1`，选择 Python 并恢复绘图依赖预加载和原 OpenBLAS 设置。两个选项均不改变模型。下文保留已有动作演示和历史测试，当前版本的性能见 [1.4.8 实测](docs/perf-148/README.md)。

**[1.2 动作演示](diagnostics/v12/MYLG-1.2.mp4) · [三档性能及验证记录](diagnostics/v12/README.md) · [启动器](MYLG%20Launcher.exe)**

打开启动器，选择平时用的摄像头，点「启动角色和面捕」。开始后约一秒正视镜头并放松眉眼，系统会估计本次探身中心。感受口型可依次说「啊、衣、乌、诶、哦」，再笑着说一句话、单侧挑眉、左右探身。五种唇形由摄像头连续混合，无需麦克风。旧校准继续有效，重做原七步校准可以把当前设备的眉眼和唇形中性值一起保存。

1.2 新增八个独立开关。五口型、眉毛追踪、微表情、眼睛光效与缩瞳、刘海投影、头发微风、探身与肩颈、衣物惯性均默认开启。关闭眼球追踪仍可驱动眉毛和嘴。惊讶缩瞳由微表情触发，同时需要开启眼睛光效。头发微风复用现有发束，关闭上层头发物理后保留发尾微风。未添加独立碎发和手部追踪。

直接启动 Unity 时可用 `--no-visemes`、`--no-brows`、`--no-micro`、`--no-eyes`、`--no-fringe-shadow`、`--no-wind`、`--no-lean`、`--no-cloth` 分别关闭上述功能。

打开 [MYLG 启动器](MYLG%20Launcher.exe)，点右上角「动作设置」可修改上述功能及 1.1 的上层头发物理、呼吸、自动待机和眼球追踪。请先停止角色。设置单独保存在 `%LOCALAPPDATA%\OC Live\Launcher.motion`。点「仅启动角色」即可观察呼吸与待机，摄像头保持关闭。

**1.1 动作预览**　[刘海分束前后对比](diagnostics/v11/fringe-split/MYLG-Fringe.mp4) · [上层发束对比，左 1.0、右 1.1](diagnostics/v11/A-compare.mp4) · [视线、呼吸、待机及真人接管模拟](diagnostics/v11/Gaze-idle.mp4) · [验证记录](diagnostics/v11/README.md)

## 一次校准，后续自动加载

**已经校准过的用户可以直接启动。** MYLG 沿用原有摄像头配置。打开「表情校准」面板，在「嘴巴幅度」处边说边调，向右拖动能放大小幅张嘴。范围 1.0 至 5.0，默认 3.0，每次调整 0.5。设置按摄像头另存为 `.mouth` 文件，不改变闭嘴阈值。可看[同一段模拟说话的口型对比，左旧版、右 MYLG](diagnostics/v11/mylg/Mouth-compare.mp4)。

1. 选好平常使用的摄像头，点启动器顶部「表情校准」→「开启面捕并开始校准」。已经开启面捕时直接点「开始校准」。仅打开校准面板不会开摄像头。
2. 按平时坐姿正视镜头，放松并合上嘴唇。按提示眨眼三次，分别闭左眼和右眼，然后正常说话、张大嘴、笑着说话。顺利完成约需 21 秒。单眼动作可跳过，程序沿用双眼眨眼时分别测得的闭合幅度。
3. 看见「校准完成，已自动保存」即可直接使用。之后照常点「启动角色和面捕」，状态栏显示「已应用校准」。同一台摄像头换画质、换采集频率、重启电脑或更新工作工程都能复用。只有更换摄像头、设备标识改变，或坐姿与机位改变导致效果不合适时，才需要考虑重新校准。

校准过程中四条数值显示摄像头检测到的表情强度，完成后显示映射给角色的数值，范围为 0 到 100。未检测到脸或 Unity 未确认接收时会暂停。眨眼次数不足时可以补眨，其他动作不明显时会重试当前步骤。返回、取消、最小化或停止面捕会放弃未完成的校准，保留已有配置。取消校准后面捕可以继续运行，关闭摄像头请使用面捕开关。

校准文件位于 `%LOCALAPPDATA%\OC Live\Calibration`，按 DirectShow 设备标识分开保存，使用同一 Windows 账户。只保存头姿和视线中心、表情阈值、有效幅度和正常说话的张嘴幅度，不保存画面或声音。重新校准成功后才替换原文件。「恢复默认」经确认后仅清除当前摄像头的校准。

没有保存配置时，正视镜头约一秒，程序会自动估计本次头姿和视线中心。向左右看最多约 8°，上下约 5°，下看时眼睑略降。眨眼时暂时保持视线。

## 动作设置

呼吸周期 4.8 秒，胸椎上下总行程约 1.6 毫米。持续 0.35 秒未收到有效数据时逐渐回正，约 3 秒后进入自动待机，不会自动说话。首次启动且尚无输入时直接进入待机。恢复跟踪时在约 0.3 秒内交还控制。关闭眼球追踪会同时关闭待机眼神偏移。

直接启动 Unity 可使用 `--no-upper-hair`、`--no-breath`、`--no-idle`、`--no-gaze`，可组合使用。

打开 [MYLG Launcher.exe](MYLG%20Launcher.exe) 选择性能模式。左侧箭头切换 A 版的六张 Unity 实机预览。启动器按 DirectShow 设备标识记住摄像头，并分别保存各模式的面捕频率和角色输出帧率。每次打开时摄像头默认关闭。

选择均衡或省资源模式后，在摄像头名称右侧分别选择「面捕」和「输出」。例如，可用 30 Hz 面捕搭配 60 FPS 角色输出。模式卡片会显示当前选择。调整输出前请先停止角色，调整面捕频率只需关闭面捕。输出选项控制 MYLG 角色窗口，OBS 的直播和录制帧率仍由 OBS 设置。命令行启动示例为 `MYLG.exe --mode balanced --output-fps 60`，面捕脚本使用 `--hz 30`。

| 模式 | 输出 | 面捕目标 | 1.1 离线面捕回放 | 适用场景 |
| --- | --- | --- | --- | --- |
| [精致](diagnostics/modes/quality.png) | 1920×1080 · 60 FPS | 30 或 60 Hz | [59.94 FPS](diagnostics/v11/quality.log) | 纯聊天 |
| [均衡](diagnostics/modes/balanced.png) | 1280×720 · 30 或 60 FPS | 30 或 60 Hz | [29.98 FPS](diagnostics/v11/balanced.log) | 日常游戏 |
| [省资源](diagnostics/modes/eco.png) | 960×540 · 30 或 60 FPS | 15、20、30 或 60 Hz | [29.99 FPS](diagnostics/v11/eco.log) | 大型 3A 游戏 |

实测值取启动后第 3 至 6 秒的平均帧率。面捕使用本地视频回放测试，实拍速度还取决于摄像头、光照和电脑负载。需要切换模式时先停止角色再启动，切换期间 OBS 中的角色会短暂消失。

直播模型固定使用 [A-Original.blend](../Model/A-Original.blend)。[上身联动历史对照](diagnostics/body-A/A-compare.mp4) · [开衫局部对比](diagnostics/sleeve-fit-A/compare.html) · [当前 11 秒动作回放](diagnostics/v12/A-body.mp4)

[正面](Launcher/Poses/Portrait-0.png) · [低头](Launcher/Poses/Portrait-1.png) · [抬头](Launcher/Poses/Portrait-2.png) · [歪头](Launcher/Poses/Portrait-3.png) · [侧转](Launcher/Poses/Portrait-4.png) · [侧转并歪头](Launcher/Poses/Portrait-5.png) · [黑色外描边调整前](diagnostics/soft-shadow-A/Portrait-0.png)

## 上身动作与画面

[上身跟随](Assets/OCLive/UpperBodyFollow.cs)参考了 [Warudo 面捕中的身体联动](https://docs.warudo.app/docs/mocap/face-tracking)。角色通过头部转角估算上身姿态，只需原有面捕数据。为减少小幅抖动，身体忽略最初 0.8° 的偏移，以约 0.17 秒的平滑时间跟随。转头时胸椎跟随剩余角度的 29%，侧倾跟随 15.5%，点头跟随 13%。头骨保留面捕目标方向。Unity 的 OBS Output 对象上，Eco Avatar 的 Body Follow 默认为 1，调到 0 可关闭身体跟随。保存场景后构建即可生效。

胸前皮肤及内搭沿用 A 版原本的几何形状。导出时仅对开衫衣身两侧的褶皱做局部平滑，保留胸前宽度和袖子外形。FBX 测试检查左右转身 7° 范围内两边腋下的轮廓是否只有一道弧线。导出时保留 Tone 顶点色，把 GarmentShadow 和 Fill 写入空闲的两组 UV。Unity 用原稿的七档色阶、材质法线与针织纹理着色，加上衣领缝线和外轮廓。镜头对齐 Blender 的 Peek 机位。颈部沿用动态光影，发梢避让和下颌投影随胸椎一起运动。

三档均对中央角色区域进行两倍超采样，减少细线闪烁。需要进一步节约 GPU 时，关闭角色后用 [原生 540p 启动](Start-Native540.cmd) 或启动参数 `--native-540` 关闭超采样。单独启动 Unity 可用 `--mode quality`、`--mode balanced`、`--mode eco`。不传参数沿用原来的省资源档。

在 Unity 材质 PortraitSkin 中，胸前中央阴影的强度 Chest shadow strength 设为 0.60，范围 Chest shadow size 设为 0.75。Moving shadow 调节下巴阴影强度，Shadow softness 调整边缘过渡，Baked details 控制颈部保留的静态明暗。用 `--lighting-review` 参数启动角色会自动渲染六个固定角度后退出，不接入摄像头。画面存放在 MYLG_Data 目录中。

2026-12-15 已完成 Unity 6.3 LTS Windows 构建。编辑器安装在 D 盘的 Unity/6000.3.30f1 目录。工程根目录就是 MYLG。没有随系统启动的任务。

## 日常使用

如果已经配置了旧版 OBS 场景，启动角色后打开原「窗口采集」的属性，把窗口重新选为「[MYLG.exe] MYLG」。只需设置一次，原有布局和滤镜可以保留。

1. 选择模式和频率，确认设备为「ASUS FHD webcam」，点蓝色「启动角色和面捕」后正视镜头。只想看模型可选「仅启动角色」，稍后点「开启面捕」。关闭面捕后可更换设备或频率。每次启动角色，启动器都会自动收起绿幕，保持 OBS 窗口采集。点「导入 OBS」旁的「显示绿幕」查看实际动作，再点「收起绿幕」返回后台。启动器可最小化。直接关闭绿幕窗口会停止角色。
2. 首次使用点「导入 OBS」。启动器会按照当前画布大小在标准 Windows 用户目录添加独立场景集合「MYLG」，保留已有集合。若 OBS 正在运行，下次重启 OBS 后从「场景集合」中选择「MYLG」。便携版可手动导入 [MYLG-Modes.json](MYLG-Modes.json)，模板按 1920×1080 画布设计。
3. OBS 已配置窗口采集和绿色色度键。角色默认居中靠下。添加游戏画面后，把游戏源拖到角色下层。OBS 无需再次打开摄像头。启动器不负责推流或录制。[三档本地录制日志](diagnostics/modes/obs.log)
4. [查看 OBS 本地录制测试记录](diagnostics/v11/README.md)。Build/Preview 子目录是前期 OpenGL 对照程序，和 Unity 版共用本机端口，请勿同时运行。旧预览程序如需接入采集，请给采集脚本加 `--legacy`。

如果角色一直静止，查看「摄像头面捕」旁的提示。「已关闭」时点「开启面捕」。「寻找人脸」时点「查看取景」，确认整张脸在镜头中间、光照充足。取景仅在启动器内临时显示，不存盘，关闭取景或最小化启动器会隐藏画面。分享整个桌面时请勿打开取景。「无画面」或连接失败时先关闭面捕，检查摄像头权限、设备和占用情况，再重新开启。ToDesk Camera 和 OBS Virtual Camera 属于虚拟摄像头，只有在对应软件提供人脸画面时才能用于跟踪。看到「跟踪中」后可转头或眨眼确认。

重新构建时先启动 Unity Hub 并确保许可证有效，关闭同一工程的 Unity 编辑器，在本目录执行 `.\Build-Windows.ps1`，然后关闭启动器并执行 `.\Build-Launcher.ps1`。两者共用 [PerformanceMode.cs](Assets/OCLive/PerformanceMode.cs)。启动器嵌入 Launcher/Poses 里的六张静态预览和 OBS 模板。平时会保留现有场景。仅当需要按脚本重建场景时才加 `-RegenerateEco`，这会重置 Eco.unity 中的手动修改。

## 头发与耳坠

[上身角度](diagnostics/body-A/body.csv) · [逐帧物理检查](diagnostics/body-A/motion.csv) · [侧倾](diagnostics/body-A/frame-096.png) · [低头侧转](diagnostics/body-A/frame-241.png)

在蓝色启动器的「动作设置」里开启「上层头发物理」即可使用分束刘海。中央长束、左侧刘海、眉上短束、上翘发束和浮丝各自跟随转头、点头和侧倾，短束先回弹，长束稍晚复位。关闭后恢复 1.0 的整体运动。导出的副本共增加 20 根发束骨骼，保留原始 Blender 文件。耳坠的悬点每帧对齐耳钉，坠子跟随水平转向，在重力作用下摆动并逐渐静止。

调节参数在 [PortraitMotion.cs](Assets/OCLive/PortraitMotion.cs) 的 Add 调用中。各发束的末五个参数依次控制频率、阻尼、惯性、重力偏移和最大弹性位移。接触衣领时会单独修正位置。脸颊、颈部和肩部用简化形状做避让，大幅度同时低头、侧转时仍可能出现局部穿插或遮挡。

复测时关闭正在使用的角色窗口，在 vr 目录执行以下命令。固定动作回放不使用摄像头或面捕端口。测试脚本检查悬点偏移、摆动、回弹和复位，再把 Unity 的 330 帧截图编码为视频。

~~~powershell
$dir=(Resolve-Path '.\MYLG\Build\Windows').Path
foreach ($name in 'motion','expression') {
    $p=Start-Process -FilePath "$dir\MYLG.exe" -WorkingDirectory $dir -WindowStyle Hidden -ArgumentList "--$name-review",'-screen-width','960','-screen-height','540','-logFile',"$name.log" -PassThru -Wait
    if ($p.ExitCode) { throw "Review failed" }
}
& 'D:\application_addition\Blender\blender-5.2.5-windows-x64\blender.exe' --background --factory-startup --disable-autoexec --python-exit-code 1 -P .\MYLG\Tools\test_motion.py
~~~

## A 版验证记录（2026-12-15）

- 导出时读取 09 轻卷补发集合，将 12 束原发合并成 EcoLocks。回读 [Avatar.fbx](Assets/OCLive/Avatar.fbx) 得到 46 个网格、252112 个三角形和 3 张嵌入贴图。头发跟随、20 个面部形态键和 6 根衣物辅助骨独立变形及复位通过。[回读日志](diagnostics/v12/test_fbx.log)
- [静止](neutral.png) 和 [转头眨眼](wink.png) 是 Blender 回读 FBX 的检查图。Unity 另有冰蓝眼睛、银发、轮廓和颈部着色器。实际效果以顶部六张程序截图为准。
- 离线回放发送和接收均为 90 帧人脸数据，另有 22 帧空画面。测试包含头部侧倾、丢脸复位、无效数据包、限幅和超时。[接收日志](diagnostics/v12/receiver.log)

在 vr 目录用 PowerShell 7 复测，无需打开摄像头。回放会使用本机临时端口，FBX 测试会重新生成两张预览。

~~~powershell
.\MYLG\Tools\test_receiver.ps1
& .\MYLG\.venv\Scripts\python.exe .\MYLG\Tools\test_gaze.py
& .\MYLG\.venv\Scripts\python.exe .\MYLG\Tools\test_calibration.py
& 'D:\application_addition\Blender\blender-5.2.5-windows-x64\blender.exe' --background --factory-startup --disable-autoexec --python-exit-code 1 -P .\MYLG\Tools\test_fbx.py
~~~

## 设计目标

| 环节 | 初始设置 |
| --- | --- |
| Unity 独立窗口 | 540p、720p 或 1080p，游戏在前台时继续渲染 |
| 摄像头 | 请求 640 × 480，设备可能采用不同采集参数 |
| 识别 | 单脸，目标 15、20、30 或 60 Hz |
| 驱动 | 转头、视线、左右眨眼、五口型、微笑、眉眼、探身、呼吸和自动待机 |
| 渲染 | 正交相机、单灯、无实时阴影、无 HDR、无 MSAA |
| OBS | 绿幕色度键。直播画布和游戏仍可独立设为 1080p60 |

摄像头画面在本机处理。UDP 39540 使用小端浮点数，原有 7 个值后追加水平和垂直视线，范围 −1 到 1，正方向对应角色窗口的右方和上方。Unity 接受 28、36 或 88 字节。1.2 的 `--studio` 模式在 36 字节后追加圆唇、撅唇、横展、闭唇、内眉、左右外眉、左右压眉、眯眼、睁大、横移和前后倾。关闭眼球追踪时可通过 `--no-gaze` 仅清零视线。`--legacy` 优先发送 28 字节旧包。启动器开启的采集会随角色退出。若使用 [手动面捕脚本](Start-Capture.cmd)，需要单独按 Ctrl+C 停止。

## Unity 构建与真人面捕

1. 在 vr 目录运行以下命令重新导出。脚本固定读取 A-Original.blend。使用 --stage 先输出到 MYLG/diagnostics/Avatar-A.fbx，回读成功后再替换项目模型。脚本会拒绝覆盖已有暂存文件，且不会写入源模型。

~~~powershell
& 'D:\application_addition\Blender\blender-5.2.5-windows-x64\blender.exe' --background --factory-startup --disable-autoexec --python-exit-code 1 -P .\MYLG\Tools\export_eco.py -- --stage
if ($LASTEXITCODE) { throw "Export failed" }
& 'D:\application_addition\Blender\blender-5.2.5-windows-x64\blender.exe' --background --factory-startup --disable-autoexec --python-exit-code 1 -P .\MYLG\Tools\test_fbx.py -- --stage
if ($LASTEXITCODE) { throw "FBX check failed" }
Move-Item -LiteralPath .\MYLG\diagnostics\Avatar-A.fbx -Destination .\MYLG\Assets\OCLive\Avatar.fbx -Force
.\MYLG\Build-Preview.ps1
.\MYLG\Build-Windows.ps1 -RegenerateEco
~~~

2. 如需手动调整，用 Unity Hub 添加并打开现有 MYLG 工程，使用 6000.3.30f1 和 Built-in Render Pipeline。不要把原始 blend 放进 Unity 工程。
3. 打开 Assets/OCLive/Eco.unity。项目使用单独的 tex19、tex20、tex22 贴图和发丝顶点色。若需微调构图，选中 OBS Output 调整相机高度和 Orthographic Size，保存场景。
4. 点击 **MYLG → Build Windows Eco**，选择独立空文件夹。运行生成的 EXE。限帧与窗口大小仅在独立程序生效。关闭 Unity 编辑器和 Blender 后再评估游戏负载。
5. 本机已在 `MYLG/.venv` 安装 Python 3.12 环境和依赖，[MediaPipe Face Landmarker 模型](https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task) 已就位于 `Tools/face_landmarker.task`。在 `MYLG` 目录运行下方命令会开启真实摄像头。

~~~powershell
& '.\Tools\MYLG Capture.exe' --camera 0 --studio
~~~

手动运行采集脚本时，裸设备序号不会自动关联启动器的校准文件，可用 `--profile "校准文件完整路径"` 指定已有配置。未指定时，首个检测到的姿态作为本次中位。按 Ctrl+C 释放摄像头。转动方向不对时，在 OBS Output 的 Eco Avatar 组件中将 Rotation Gain 对应轴改为 -1。眨眼左右颠倒时启用 Swap Blinks。修改后保存并重新构建。

## OBS 合成

把游戏源放到底层。在上面添加「窗口采集」，指定 MYLG 窗口，使用 Windows 图形捕获（WGC）。给角色源添加「色度键」滤镜，绿色，相似度 350，平滑度 70，溢出抑制 80。左右各裁掉 230 像素以排除性能浮窗，再放到画面角落。用启动器管理绿幕即可，无需另开收起工具。OBS 无需添加真实摄像头源。

## 未验证的部分

导出会把下巴和发型调整融入静态基础网格，保留 20 个动态形态键。540p 下细线可能出现锯齿。目前尚未用真人验证五口型区分、眉眼灵敏度、探身方向和不同光照下的稳定性，输出仍为绿幕。

首次验收先看静态角色，再启动采集，最后加入游戏和 OBS。用同一游戏场景对比开关 MYLG 前后的游戏帧率、显存与 OBS 统计里的渲染延迟和编码延迟。


