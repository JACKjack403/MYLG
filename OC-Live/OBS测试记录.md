# MYLG 本地录制测试

## A 版上身联动与服装光影 · 2026-12-15

[动作对照，左旧右新](diagnostics/body-A/A-compare.mp4) · [新版动作](diagnostics/body-A/A-body.mp4) · [一分钟 OBS 成片](diagnostics/recordings/2026-12-15%2013-43-57.mkv) · [OBS 抽帧](diagnostics/body-A/unity-sample.png)

固定动作回放共 330 帧。胸椎转动、侧倾和点头的峰值分别为 6.69°、3.44° 和 2.63°，头部目标角度误差小于 0.1°。耳坠挂点偏移小于 0.01 mm，摆角峰值约 11.9°。衣领避让、发束回弹和复位测试通过。

默认使用中央区域超采样，角色窗口 960×540，录制期间三秒统计窗口为 29.91～30.00 FPS。离线面捕输入约 14.93 Hz，OBS 使用 NVENC 录制 1080p60。抽查 239 帧未见大面积绿幕残留。OBS 记录渲染延迟 1 帧、编码延迟 1 帧。未使用真人摄像头、游戏和网络推流。

| 平均值 | 启动前 | 仅角色 | 角色、面捕与 OBS |
| --- | ---: | ---: | ---: |
| 整卡 GPU 利用率 | 7.17% | 10.57% | 14.40% |
| 整卡显存 | 2022 MiB | 2237 MiB | 2585 MiB |
| 整卡功耗 | 19.26 W | 20.20 W | 23.37 W |

录制阶段 55 个采样点，跨度 50.13 秒。Unity、面捕和 OBS 平均 CPU 占用依次为 1.07%、0.82% 和 0.63%，合计约 2.52%。整卡读数包含其他进程。本轮只测了默认画质，原生 540p 模式做了启动和画面检查。

[上身角度](diagnostics/body-A/body.csv) · [资源采样](diagnostics/body-A/unity-stats.csv) · [Unity 日志](diagnostics/body-A/unity-player.log) · [OBS 日志](diagnostics/body-A/unity-obs.log)

## A 版头发、耳坠及颈部光影（上身联动前） · 2026-12-15

[11 秒转头与急停测试](diagnostics/motion-A/A-motion.mp4) · [一分钟 OBS 成片](diagnostics/recordings/2026-12-15%2013-24-47.mkv) · [OBS 抽帧](diagnostics/motion-A/unity-sample.png)

固定动作回放共 330 帧，包含侧转、侧倾、低头、抬头、急停和复合动作。耳坠悬点偏移均小于 0.01 mm，摆角峰值约 11°。11 根发束骨骼均通过独立变形和复位检查。发束用简化碰撞形状避让，极端角度可能出现局部穿插。

OBS 使用离线面捕回放，输入约 14.93 Hz。角色 960×540，录制期间每三秒统计为 29.98～30.00 FPS。OBS 本地录制 1080p60 共 3597 帧。抽查 239 帧有头部运动，绿幕已抠除。日志未报告渲染或编码延迟丢帧。

| 平均值 | 启动前 | 仅角色 | 角色、面捕与 OBS |
| --- | ---: | ---: | ---: |
| 整卡 GPU 利用率 | 7.33% | 9.43% | 12.27% |
| 整卡显存 | 2046 MiB | 2246 MiB | 2447 MiB |
| 整卡功耗 | 19.46 W | 20.23 W | 23.36 W |

录制阶段 55 个采样点，跨度 50.02 秒。Unity、面捕和 OBS 平均 CPU 占用依次为 0.91%、0.80% 和 0.73%，合计约 2.44%，平均工作集合计约 948 MiB。显存比本轮启动前高 401 MiB，包含其他后台程序。不同轮次的整卡数据有波动，无法单独量出物理效果的成本。本次未开启摄像头、游戏或网络推流。

[动作数据](diagnostics/motion-A/motion.csv) · [资源数据](diagnostics/motion-A/unity-stats.csv) · [Unity 日志](diagnostics/motion-A/unity-player.log) · [OBS 日志](diagnostics/motion-A/unity-obs.log) · [面捕日志](diagnostics/motion-A/unity-capture.log)

## A 版原发与动态颈部光影（加入摆动之前） · 2026-12-15

[一分钟 OBS 成片](diagnostics/recordings/2026-12-15%2013-13-07.mkv) · [成片抽帧](diagnostics/model-A/unity-sample.png) · [正面](diagnostics/model-A/Portrait-0.png) · [打开角色](Build/Windows/MYLG.exe)

角色窗口 960×540，录制时约 30 FPS。使用离线照片回放进行面捕，14.93 Hz。OBS 使用 NVENC 本地录制 1080p60，共 3597 帧。抽查 239 帧确认头部移动和绿幕抠除，OBS 日志未报告渲染或编码延迟丢帧。没有打开摄像头、游戏或网络推流。

| 平均值 | 启动前 | 仅角色 | 角色、面捕和 OBS 录制 |
| --- | ---: | ---: | ---: |
| 整卡 GPU 利用率 | 7.17% | 9.00% | 11.96% |
| 整卡显存 | 2069 MiB | 2262 MiB | 2405 MiB |
| 整卡功耗 | 19.55 W | 20.15 W | 23.44 W |

录制阶段共采样 55 次，跨度 49.84 秒。按 16 个逻辑处理器归一化，角色、面捕和 OBS 平均 CPU 占用分别为 0.94%、0.76% 和 0.63%，合计约 2.33%，平均工作集合计约 946 MiB。整卡数据包含其他后台程序。

[采样表](diagnostics/model-A/unity-stats.csv) · [Unity 日志](diagnostics/model-A/unity-player.log) · [OBS 日志](diagnostics/model-A/unity-obs.log) · [面捕日志](diagnostics/model-A/unity-capture.log)

---

以下历史数据来自更换角色之前的构建，只保留性能数据与日志供查阅。

## 历史测试 · 动态下颌光影 · 2026-12-15

[打开角色](Build/Windows/MYLG.exe) · [当前模型](diagnostics/model-A/Portrait-0.png) · [OBS 场景](MYLG-Unity.json)

肩颈网格的 14,608 个顶点均有颜色数据，绿色分量范围为 0.588～1.000，与 FBX 的 Tone 通道吻合。C 版从中恢复锁骨与颈侧明暗，在下巴附近减弱原有静态遮蔽，改用头骨带动的三个下颌定位点计算柔和投影。脸部和下颌底部单独处理肤色过渡，发丝附近加入少量冷色。未启用实时阴影贴图。阴影按当前正交直播机位设计，属于近似效果。

用 6 个固定姿势检查了正视、低头、抬头、歪头、侧转及侧转并歪头。下表为同一套离线回放在不同时间的短测，均使用 960×540 角色和 NVENC 1080p60 本地录制，未运行游戏或开启真人摄像头。

| 录制阶段 | 旧版 | C 版 |
|---|---:|---:|
| 整卡 GPU 平均利用率 | 11.76% | 12.18% |
| 显存相对本轮启动前增量 | 335 MiB | 397 MiB |
| Unity 进程平均 CPU | 1.01% | 1.11% |
| Unity 进程平均工作集 | 468 MiB | 457 MiB |
| 三个进程合计平均 CPU | 2.54% | 2.66% |
| 面捕频率 | 14.93 Hz | 14.93 Hz |

C 版录像中角色大多接近 30 FPS，3 秒统计窗口最低 28.32 FPS，之后恢复到 30 FPS。OBS 未报告渲染或编码延迟丢帧。抽查 239 帧确认绿幕抠除和头部运动。背景进程与整卡负载会波动，无法仅凭两次短测判断光影功能的独立成本。

[资源采样](diagnostics/portrait-C/unity-stats.csv) · [OBS 日志](diagnostics/portrait-C/unity-obs.log) · [Unity 帧率](diagnostics/portrait-C/unity-player.log) · [面捕数据](diagnostics/portrait-C/unity-capture.log)

## 旧版 Unity 构建 · 2026-12-15

[启动面捕](Start-Capture.cmd) · [可导入的 OBS 场景](MYLG-Unity.json)

使用 Unity 6000.3.30f1、Windows x64、RTX 5060 Laptop、OBS Studio 33.0.3。电源已接通。单独运行角色窗口时输出 960×540，目标 30 FPS。OBS 使用 WGC 采集窗口，按绿色色度键合成，左右各裁掉 230 像素，隐藏性能浮窗。黑色画布内只有角色，没有游戏源。编码使用 NVENC H.264、CBR 6000 kbps、P5、1920×1080、60 FPS。

| 平均值 | 测试启动前 | 仅 Unity | Unity + 面捕 + OBS |
| --- | ---: | ---: | ---: |
| 整卡 GPU 利用率 | 7.17% | 9.71% | 11.76% |
| NVENC 利用率 | 0% | 0% | 19.62% |
| 整卡显存 | 1836 MiB | 2156 MiB | 2171 MiB |
| 整卡功耗 | 17.45 W | 18.84 W | 21.30 W |

录制期间显卡利用率峰值 14%，显存峰值 2223 MiB。与本轮启动前相比，平均 GPU 利用率增加 4.59 个百分点，显存增加约 335 MiB，显卡功耗增加 3.85 W。整卡数据受其他进程影响，NVENC 利用率不可与 GPU 利用率相加。对照空闲和单独 Unity 分别采样 6 次和 7 次，录制期间采样 55 次，跨度约 49.74 秒。

| 录制期间 | 平均 CPU（按全机 16 逻辑处理器归一化） | 平均工作集 |
| --- | ---: | ---: |
| Unity 角色 | 1.01% | 468 MiB |
| 面捕回放及识别 | 0.79% | 206 MiB |
| OBS 主进程 | 0.74% | 323 MiB |
| 合计 | 2.54% | 约 997 MiB |

Unity 已绑定头骨和 4 个表情通道。录制时每 3 秒统计帧率，结果为 29.99～30.00 FPS。面捕使用 640×480 离线旋转照片，识别速度 14.93 Hz，单次推理耗时中位数 5.74 ms，95 分位 7.65 ms。抽查 239 个视频帧，确认头部移动、背景抠除及没有性能浮窗。未验证真人口型、眨眼准确度、游戏帧率、长时间运行和网络推流。

首次启动立即录制，OBS 报告约 0.2% 渲染延迟和 0.2% 编码延迟。调整裁剪并预热 5 秒后复测一分钟，OBS 日志未报告这两类延迟丢帧。日常开播可先启动角色及面捕，等待画面稳定再开始录制或推流。测试使用便携副本，未改动日常 OBS 配置。

[原始采样](diagnostics/before-C/unity-stats.csv) · [OBS 日志](diagnostics/before-C/unity-obs.log) · [Unity 帧率日志](diagnostics/before-C/unity-player.log) · [识别日志](diagnostics/before-C/unity-capture.log) · [首次测试](diagnostics/first-unity)

## 早期 OpenGL 预览版

2026-12-14，RTX 5060 Laptop，接通电源。以下运行数据来自 [Windows 独立预览程序](Build/Preview/MYLGPreview.exe)。它使用 OpenGL、原始 FBX 的几何数据及四个表情，复用 Unity 工程的 C# 接收器。头部做刚性跟随，忽略了精细蒙皮。此版本和 Unity 渲染性能分开统计。

## 实测结果

OBS Studio 33.0.3，窗口采集 BitBlt，绿色色度键，角色 960×540、30 FPS，OBS 输出 1920×1080、60 FPS，NVENC H.264、CBR 6000 kbps、P5。空场景只叠加角色，未打开游戏、摄像头或推流。面捕使用本机 Matplotlib 样例照片的旋转回放。

| 项目 | 空闲 | 仅预览 | 预览、面捕及 OBS 录制 |
| --- | ---: | ---: | ---: |
| NVIDIA GPU 平均利用率 | 0% | 10.43% | 10.76% |
| NVIDIA GPU 峰值利用率 | 0% | 12% | 14% |
| NVENC 平均利用率 | 0% | 0% | 21.29% |
| 整卡显存 | 1308 MiB | 1370 MiB | 1569 MiB |
| 整卡平均功耗 | 6.72 W | 9.39 W | 11.61 W |

录制阶段按 16 个逻辑处理器归一化，预览程序平均使用 0.87% CPU、176 MiB 工作集，面捕 0.81%、206 MiB，OBS 主进程 0.82%、310 MiB。合计约 2.5% CPU、692 MiB 工作集。GPU 数据是整张显卡的读数，包含其它程序。编码器利用率与 GPU 利用率分开计量。数据来自 21 个采样点，跨度 18.37 秒，属于短时测试。预览单独运行和合成时受 GPU 频率、后台任务和采样时间影响，不能据此判断开启 OBS 会降低负载。

录制文件含 1731 帧。检查通过，画面中角色头部随回放移动，未见绿底。转动样本测试无法衡量真人口型准确度、游戏帧率影响或长时稳定性。早期 WGC 白屏测试已排除。

[资源采样](diagnostics/preview-stats.csv) · [面捕日志](diagnostics/preview-capture.log)

## 本机使用

1. 打开 Build/Preview/MYLGPreview.exe，保持窗口可见。贴图与 model.bin 需和程序放在一起。
2. OBS 场景集合可导入根目录的 MYLG-Preview.json，或将窗口采集添加到已有场景，选 MYLG Preview、BitBlt、捕获客户区，关闭光标。添加色度键，选择绿色，相似度 350，平滑度 70，溢出抑制 80。位置和大小可按需要调整。
3. 要启动真人面捕，在 OC-Live 目录执行 `.\.venv\Scripts\python.exe Tools\capture.py --camera 0`。按 Ctrl+C 停止摄像头。仅启动预览程序不会打开摄像头。
4. diagnostics/obs-portable 仅供测试，内含自动停止录制的脚本，不要将其配置复制到日常 OBS。根目录导出的场景集合不含脚本。
