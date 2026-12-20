r"""Build a relocatable Windows x64 MYLG runtime with native and Python capture.

Run with a 64-bit CPython 3.12 installation or its venv, for example
    .venv\Scripts\python.exe Tools\Package-Runtime.py Build\MYLG-Windows.7z
The destination and its .sha256 sidecar must be new files.
"""
import argparse
import hashlib
import importlib.metadata
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import sys
import tempfile


APP = Path(__file__).resolve().parents[1]
PLAYER = APP / "Build/Windows"
UNITY_7Z = Path(r"D:\Unity\6000.3.30f1\Editor\Data\Tools\7z.exe")
PYTHON = Path(".venv/Scripts")


def copy(source, dest):
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, dest)


def copy_player(root):
    target = root / "Build/Windows"
    for name in ("MYLG.exe", "UnityPlayer.dll", "UnityCrashHandler64.exe"):
        copy(PLAYER / name, target / name)
    # Copy player data only. Reviews and performance tests write to the same folder.
    data = Path("MYLG_Data")
    for folder in (Path("MonoBleedingEdge"), Path("D3D12"), data / "Managed",
                   data / "Resources", data / "Plugins", data / "UnitySubsystems"):
        if (PLAYER / folder).is_dir():
            shutil.copytree(PLAYER / folder, target / folder)
    for file in (PLAYER / data).iterdir():
        if file.is_file() and (file.name in {"app.info", "boot.config", "globalgamemanagers",
                "RuntimeInitializeOnLoads.json", "ScriptingAssemblies.json", "level0"}
                or file.suffix in {".assets", ".resS", ".resource"}):
            copy(file, target / data / file.name)
    for name in ("MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll", "MYLG_Data/boot.config",
                 "MYLG_Data/Managed/Assembly-CSharp.dll", "MYLG_Data/Resources/unity_builtin_extra",
                 "MYLG_Data/level0", "MYLG_Data/sharedassets0.assets"):
        if not (target / name).is_file():
            raise FileNotFoundError(PLAYER / name)


def normalized(name):
    return re.sub(r"[-_.]+", "-", name).lower()


def copy_dependencies(venv, target):
    # Use the pinned wheels' manifests so unrelated packages and local .pth
    # startup hooks in the developer's environment cannot enter the release.
    site = (venv / "Lib/site-packages").resolve()
    installed = {normalized(d.name): d for d in importlib.metadata.distributions(path=[str(site)])}
    for line in (APP / "requirements.txt").read_text(encoding="utf-8-sig").splitlines():
        line = line.partition("#")[0].strip()
        if not line:
            continue
        name, version = line.split("==")
        dist = installed.get(normalized(name))
        if not dist or dist.version != version or not dist.files:
            raise RuntimeError(f"Install {line} in {venv} before packaging")
        for entry in dist.files:
            relative = Path(entry)
            if relative.anchor or ".." in relative.parts:  # pip's command-line wrappers
                continue
            if ("__pycache__" in relative.parts or relative.suffix in {".pyc", ".pyo"}
                    or relative.name == "direct_url.json"):
                continue
            if {"tests", "test"} & set(relative.parts) and not re.search(
                    "license|copying|notice", relative.name, re.I):
                continue
            source = site / relative
            if not source.resolve().is_relative_to(site):
                raise ValueError(f"Unexpected dependency location: {source}")
            copy(source, target / relative)


def copy_python(root, venv):
    # Use the actual interpreter in the launcher's expected location. A venv
    # redirector and pyvenv.cfg would still require the build machine's Python.
    base = Path(sys.base_prefix)
    target = root / PYTHON
    for name in ("python.exe", "python3.dll", "python312.dll", "LICENSE.txt",
                 "vcruntime140.dll", "vcruntime140_1.dll"):
        copy(base / name, target / name)
    shutil.copytree(base / "DLLs", target / "DLLs", ignore=shutil.ignore_patterns(
        "_test*", "*_test.pyd", "_tkinter.pyd", "tk*.dll", "tcl*.dll", "*.pdb"))
    shutil.copytree(base / "Lib", target / "Lib", ignore=shutil.ignore_patterns(
        "__pycache__", "*.pyc", "site-packages", "ensurepip", "idlelib", "test",
        "tkinter", "turtledemo", "venv"))
    copy_dependencies(venv, target / "Lib/site-packages")
    # Isolate imports from PYTHONHOME, PYTHONPATH, user site and the registry.
    (target / "python312._pth").write_text(
        ".\nDLLs\nLib\nLib/site-packages\n../../Tools\n", encoding="ascii")


def verify_capture(root):
    # Feed both senders a single black frame, never a camera or personal
    # calibration. Keep the clip and any generated caches outside the archive.
    env = {**os.environ, "MPLCONFIGDIR": str(root.parent / "mpl"), "MPLBACKEND": "Agg",
           "OPENCV_OPENCL_RUNTIME": "disabled"}
    python = root / PYTHON / "python.exe"
    subprocess.run([python, "-B", "-c", """
from pathlib import Path
import sys
assert sys.flags.isolated and all(Path(p).resolve().is_relative_to(Path.cwd()) for p in sys.path)
import mediapipe, cv2, numpy as np
frame = np.zeros((480, 640, 3), dtype=np.uint8)
assert cv2.imencode('.jpg', frame)[0]
out = cv2.VideoWriter('../check.avi', cv2.VideoWriter_fourcc(*'MJPG'), 30, (640, 480))
assert out.isOpened()
out.write(frame)
out.release()
print('Runtime versions', sys.version.split()[0], mediapipe.__version__, cv2.__version__)
"""], cwd=root, env=env, check=True, timeout=90)
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as receiver:
        receiver.bind(("127.0.0.1", 0))
        args = ["--video", "../check.avi", "--studio", "--port", str(receiver.getsockname()[1])]
        subprocess.run([root / "Tools/MYLG Capture.exe", *args], cwd=root, env=env, check=True, timeout=90)
        subprocess.run([python, "-B", "Tools/capture.py", *args], cwd=root, env=env, check=True, timeout=90)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--venv", type=Path, default=APP / ".venv")
    parser.add_argument("--launcher", type=Path, default=APP / "MYLG Launcher.exe")
    parser.add_argument("--seven-zip", type=Path, default=shutil.which("7z") or UNITY_7Z)
    args = parser.parse_args()
    if sys.platform != "win32" or sys.version_info[:2] != (3, 12) or sys.maxsize <= 2**32:
        parser.error("Run this script with Windows x64 CPython 3.12")
    archive = args.archive.resolve()
    checksum = archive.with_suffix(".7z.sha256")
    if archive.suffix.lower() != ".7z" or archive.exists() or checksum.exists():
        parser.error("Choose a new .7z archive name")
    if not args.seven_zip.is_file():
        parser.error("Specify the 7-Zip executable using --seven-zip")
    if archive.is_relative_to(PLAYER.resolve()):
        parser.error("Choose a destination outside Build/Windows")
    archive.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=archive.parent, prefix="mylg-") as temp:
        root = Path(temp) / "MYLG"
        copy(args.launcher, root / "MYLG Launcher.exe")
        for name in ("MYLG-Modes.json", "Start-Capture.cmd", "Start-Compact.cmd", "Start-NoTray.cmd",
                     "Start-Python.cmd", "Start-Standard.cmd", "Tools/MYLG Capture.exe", "Tools/NativeNotices.txt",
                     "Start-Native540.cmd", "Start-Original.cmd", "requirements.txt", "Tools/capture.py",
                     "Tools/capture_runtime.py", "Tools/capture_compact.py", "Tools/capture_preview.py",
                     "Tools/calibration.py", "Tools/studio.py", "Tools/face_landmarker.task"):
            copy(APP / name, root / name)
        copy_player(root)
        copy_python(root, args.venv)
        (root / "README.txt").write_text("""MYLG VTuber Studio 1.4.8 · Windows x64

完整解压后运行 MYLG Launcher.exe。请保留 .venv、Build 和 Tools 的相对位置。
运行需要 .NET Framework 4.x。包内包含 C++ 面捕和 Python 面捕，两者共用 .venv 中的 MediaPipe 及同一模型。
先关闭旧版角色和启动器。关掉「摄像头面捕」可仅启动角色。
打游戏时可以沿用原画质、面捕频率和 OBS 场景。开启角色后直接最小化启动器。
想减少绿幕采集面积，可先停止角色，在「OBS 输出」中选择「贴边绿幕」，导入并切换到「MYLG 贴边绿幕」场景集合。
1080p 档的窗口为 952 × 1080，保持角色高度和超采样。使用自己的 OBS 场景时请清零左右裁切，按原中心对齐。
需要恢复旧场景时，先停止角色，切回原来的标准或窄绿幕，再在 OBS 选择原场景集合。
启动器会尝试将角色与面捕的 CPU 调度和角色的图形调度降一级，仅影响本次启动的子进程。
若高负载时角色动画不稳，请退出托盘，双击 Start-Standard.cmd 使用系统默认调度。
最小化启动器后，界面会退出以节省内存，托盘图标继续管理角色、绿幕和面捕。
单击任务栏通知区域的 MYLG 图标或再次启动 MYLG Launcher.exe 即可恢复界面。
请用启动器的「收起绿幕」保持 OBS 采集。右键托盘可显示绿幕或退出 MYLG。
如需保留最小化窗口，请完全退出后双击 Start-NoTray.cmd，本次启动不使用托盘。
开启面捕后可在「表情校准」中校准。四档输出均可在启动器中选择。
默认优先启动 C++ 面捕。程序缺失、启动失败或异常退出时，启动器会尝试一次 Python 回退。
可在面捕状态栏或托盘图标提示中查看当前使用的面捕程序。回退后已保存的校准和嘴巴幅度仍然生效。
如需直接使用 Python，请完整退出启动器和托盘后双击 Start-Python.cmd。此设置仅对本次启动有效。
环境变量 MYLG_CAPTURE_BACKEND=python 可强制选择 Python。MYLG_COMPACT_FACE=0 可使用 Python 标准解析。
通过「OBS 输出」导入对应场景集合。切换到极限模式时也请切换 OBS 场景。
如需恢复原版 Unity 图形接口选择、全精度和逐帧绘制，请先退出启动器和角色。
双击 Start-Original.cmd 可使用兼容渲染。完整回退到 1.4.7 请退出托盘并改用原版目录。

本项目为非官方作品。示例角色由《原神》芙宁娜模型修改而来，原角色设计归米哈游所有。
项目由 JACKjack403 整理。面捕使用 Google MediaPipe Face Landmarker，Python 路径还使用 OpenCV。
原生组件的许可和声明见 Tools/NativeNotices.txt。
Python 许可位于 .venv/Scripts/LICENSE.txt。依赖版本见 requirements.txt，
各组件的许可和声明随附在 .venv/Scripts/Lib/site-packages 目录内。
""", encoding="utf-8-sig")
        verify_capture(root)
        files = [p for p in root.rglob("*") if p.is_file()]
        print("Runtime files", len(files), "bytes", sum(p.stat().st_size for p in files), flush=True)
        packed = Path(temp) / "runtime.7z"
        seven = args.seven_zip.resolve()
        subprocess.run([seven, "a", "-t7z", "-m0=LZMA2", "-mx=7", "-ms=on",
                        "-mmt=2", "-bsp0", packed, root.name], cwd=temp, check=True)
        subprocess.run([seven, "t", "-mmt=2", "-bsp0", packed], cwd=temp, check=True)
        with packed.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        packed.rename(archive)
        with checksum.open("x", encoding="utf-8") as stream:
            stream.write(f"{digest}  {archive.name}\n")
        print("Verified", archive, archive.stat().st_size, "bytes", digest)


if __name__ == "__main__":
    main()
