# Lantern Run 离屏并发基准

这是用于 MYLG A/B 测试的原创 3D 滑行模拟。固定路线的驾驶逻辑每秒更新 120 次，控制横移、速度和碰撞。Direct3D 11 在 GPU 上计算车辆、弯道闸门、路面、护栏、光照与抗锯齿。每帧读回一个像素等待 GPU 完成，最多有一帧在途。没有交换链和可见窗口，结果无法代替具体商业游戏的实测帧率或输入延迟。

在 `MYLG-1.4/OC-Live` 下使用 Windows PowerShell 或 PowerShell 7。编译使用 Windows 自带的 .NET Framework x64 C# 编译器。着色器嵌入可执行文件，由系统的 D3DCompiler_47 编译。

~~~powershell
& .\Tools\Game14\Build.ps1
$exe=(Resolve-Path .\diagnostics\v14\Game14.exe).Path
$run='trial-'+(Get-Date -Format yyyyMMdd-HHmmss)
$p=Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -ArgumentList "--seconds 15 --warmup 3 --fps 144 --width 1920 --height 1080 --samples 2 --name $run"
$p.Id
if (!$p.WaitForExit(55000)) { throw 'Unexpected timeout' }
Get-Content -LiteralPath ".\diagnostics\v14\game-$run.txt"
if ($p.ExitCode) { throw "Game14 exited $($p.ExitCode)" }
~~~

每次运行需换用新的 `--name`。省略时用进程号。每次分别创建 `game-名称.txt` 启动及汇总日志和 `game-名称.csv` 逐帧记录。启动后可根据日志的 `ready` 行对齐采样，CSV 在测试结束后写出。正式计时前先完成一次渲染。独立看门狗到达预热加正式时间再加 30 秒时退出，退出码 124。

| 参数 | 规则 |
| --- | --- |
| `--seconds` | 正式时长 1–300 秒，默认 20 |
| `--warmup` | 预热时长 0–30 秒，默认 3 |
| `--fps` | 上限 15–500，默认 144。0 表示不限帧 |
| `--width`、`--height` | 默认 1920 × 1080，建议保持 16∶9 |
| `--samples` | 每像素 1–8 条采样光线，默认 2。总量上限 2000 万条光线每帧 |
| `--adapter` | DXGI 适配器编号，默认 -1 选择专用显存最大的硬件适配器 |

建议先短测，观察系统 GPU 计数器和帧时间，调整采样数或分辨率。正式比较时保持游戏参数、供电模式、OBS 和 MYLG 的输入一致。预热时长会影响进入正式测试时的路线位置，需在各组保持相同。

## 数据定义

- `unix_ms` 和 `qpc` 标记限帧等待完成后的时刻。前者通过启动 UTC 时间与单调时钟的增量换算，后者为原始性能计数器，频率见日志。`elapsed_ms` 包含预热。
- 排除 `warmup=1` 的帧。切片时保留整个区间都在窗口内的帧，即 `unix_ms - frame_ms` 不早于起点，`unix_ms` 不晚于终点。
- `frame_ms` 包含帧率上限引入的等待。`render_ms` 包含 CPU 模拟、提交和 GPU 完成等待。`gpu_ms` 是 GPU 时间戳的绘制区间，可能受调度影响，-1 表示计时无效。用进程 GPU 引擎计数器或独立显卡监测工具确认 GPU 负载。
- 平均帧率等于 1000 除以平均帧间隔。1% low 等于 1000 除以最慢 1% 帧间隔的算术平均数，样本数向上取整。P99 帧间隔使用升序最邻近秩。恒定限帧时同时比较 `render_ms` 与超预算帧比例，避免帧率上限掩盖变化。
- `sim_tick` 是模拟步号。`pixel` 是离屏目标中一个位置的原始颜色值，测试期间始终不变时返回失败。日志中的 `score` 和 `hits` 含预热阶段。
