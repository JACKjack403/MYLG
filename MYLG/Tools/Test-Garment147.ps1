# Build an instrumented player in diagnostics only. Force a wider camera
# for several actual rendering frames, then return to the original lens.
param([ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Name='garment147')
$ErrorActionPreference='Stop'
$app=Split-Path $PSScriptRoot
$scratch=Join-Path $app "diagnostics\$Name"
if (Test-Path -LiteralPath $scratch) {throw 'Use a fresh name'}
& "$PSScriptRoot\Assert-GameIdle147.ps1"
if (Get-Process MYLG,obs64 -ErrorAction Ignore) {throw 'A player or recording is running'}
[void](New-Item -ItemType Directory -Path "$scratch\Assets\OCLive","$scratch\Tools","$scratch\Build")
Copy-Item "$app\Assets\OCLive\*.cs" -Destination "$scratch\Assets\OCLive"
Copy-Item -LiteralPath "$PSScriptRoot\Build-PlayerScripts.ps1" -Destination "$scratch\Tools"
Copy-Item -LiteralPath "$app\Build\Windows" -Destination "$scratch\Build" -Recurse
$file="$scratch\Assets\OCLive\EcoAvatar.cs"
$code=[IO.File]::ReadAllText($file)
$marker='if (!Application.isEditor && !original && !stageReview && Array.IndexOf(args,"--full-geometry")<0)'
if (!$code.Contains($marker)) { throw 'Player changed, update test harness' }
$probe=@'
            var originalMeshes=Array.ConvertAll(renderers,r=>r.sharedMesh);
            var counts=Array.ConvertAll(originalMeshes,m=>m ? m.GetIndexCount(0) : 0u);
            var size=output.orthographicSize;
            inspect=()=>{
                var n=Time.frameCount;
                if (n==30) output.orthographicSize=2;
                if (n==60) output.orthographicSize=size;
                if (n!=25 && n!=50 && n!=80) return;
                int packed=0,trimmed=0;
                for (int i=0;i<renderers.Length;i++)
                {
                    var mesh=renderers[i].sharedMesh;
                    if (mesh!=originalMeshes[i]) packed++;
                    if (mesh && mesh.GetIndexCount(0)!=counts[i]) trimmed++;
                }
                if (packed!=(n==50?0:6) || trimmed!=(n==50?0:14))
                    throw new InvalidOperationException($"Unexpected garment state {n} {packed} {trimmed}");
                Debug.Log($"PASS garment {n} replacements={packed} changed={trimmed}");
            };
'@
$code=$code.Replace($marker,$probe+[Environment]::NewLine+$marker)
$code=$code.Replace('void LateUpdate()', 'Action inspect; void LateUpdate() { inspect(); DriveFrame(); } void DriveFrame()')
[IO.File]::WriteAllText($file,$code)
& "$scratch\Tools\Build-PlayerScripts.ps1" | Out-Null
$dir="$scratch\Build\Windows"
$log="$scratch\guard.log"
$flags="--mode quality --lighting-review -force-d3d11 -force-gfx-st -job-worker-count 1 -screen-fullscreen 0 -logFile ""$log"""
& "$PSScriptRoot\Start-IsolatedDesktop13.ps1" -FilePath "$dir\MYLG.exe" -WorkingDirectory $dir -Arguments $flags -TimeoutSeconds 65
$lines=Get-Content -LiteralPath $log
if ($LASTEXITCODE -or ($lines -match 'Exception|Error') -or ($lines -match '^PASS garment').Count -ne 3 -or
    !($lines -match 'garment range switches=3$')) {throw "Garment restore check failed. See $log"}
$lines -match '^PASS garment'
