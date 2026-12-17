using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCLive
{
    static class EcoScene
    {
        const string Model = "Assets/OCLive/Avatar.fbx";
        const string Scene = "Assets/OCLive/Eco.unity";

        // Original swatches from OC-study/knit.py. Shader vectors are linear
        // even when the built-in renderer runs in gamma mode.
        static Color Swatch(string hex)
        {
            if (!ColorUtility.TryParseHtmlString("#"+hex,out var color))
                throw new System.Exception("Invalid swatch "+hex);
            return color;
        }

        static void SetRamp(Material mat,string palette,string ink,float width)
        {
            string[] colors=palette.Split(' ');
            for (int i=0;i<colors.Length;i++) mat.SetVector("_Ramp"+i, Swatch(colors[i]).linear);
            mat.SetColor("_Ink",Swatch(ink));
            mat.SetFloat("_Width",width);
            EditorUtility.SetDirty(mat);
        }

        static void VerifyLayers(SkinnedMeshRenderer renderer)
        {
            var mesh=renderer.sharedMesh;
            if (!mesh.HasVertexAttribute(VertexAttribute.Normal) ||
                !mesh.HasVertexAttribute(VertexAttribute.Color) ||
                !mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
                throw new System.Exception("Missing body lighting data on "+renderer.name);
            float min=1,max=0;
            foreach (var v in mesh.uv) min=Mathf.Min(min,v.y);
            foreach (var v in mesh.uv2) max=Mathf.Max(max,v.y);
            Debug.Log($"OC fit {renderer.name} shadowG={min:F3} fill={max:F3}");
            if (min>=.99f || min<=0 || (renderer.name.Contains("内搭") && max<.35f))
                throw new System.Exception("Invalid body lighting data on "+renderer.name);
        }

        static Material Cloth(string source, Renderer r)
        {
            string id=source.Split(' ')[0], palette, ink="715b65";
            float width=.00064f;
            switch (id)
            {
                case "Cotton":
                    VerifyLayers((SkinnedMeshRenderer)r);
                    palette="b7a9b4 cbbdc6 d9cfd4 e9dfe1 f5eeed fbf7f6 fffdfb";
                    ink="8a6e71"; width=.00048f; break;
                case "Binding":
                    palette="988590 b4a6b1 cec0c4 e5d8d7 f4ebe9 fff8f2 ffffff";
                    ink="8a6e71"; width=.00045f; break;
                case "Alpaca":
                    ink="000000"; width=.00096f;
                    palette="ab95a0 bca8ac d7c6c4 ebdad0 f5e8da fff6eb fffcf6"; break;
                case "Rib":
                    palette="a08a92 bda4a4 d2beb7 e6d3c6 f5e4d4 fff2e1 fff9ec";
                    width=.00032f; break;
                case "Thread":
                    palette="a88e92 b89694 c6ada5 e5cec1 f2ddce f7eadb fff8ee";
                    width=.00022f; break;
                case "Leather" when source.Contains("海军蓝"):
                    palette="121931 192541 24304e 293e61 38517a 435f8c 57739b";
                    ink="19243b"; break;
                case "Silver":
                    palette="363e54 465068 818ca0 9da7b8 d8d7d8 fff6e8 ffffff";
                    ink="363e54"; width=.00035f; break;
                default: return null;
            }
            var path="Assets/OCLive/Portrait-"+id+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat=new Material(Shader.Find("OCLive/PortraitCloth"));
                AssetDatabase.CreateAsset(mat,path);
            }
            if (id=="Silver") mat.EnableKeyword("OC_SILVER");
            if (id=="Leather") mat.EnableKeyword("OC_LEATHER");
            if (id=="Cotton") mat.EnableKeyword("OC_COTTON");
            if (id=="Alpaca") mat.EnableKeyword("OC_WOOL");
            mat.SetFloat("_SilhouetteOnly",id=="Alpaca" ? 1f : 0f);
            if (id=="Binding") mat.EnableKeyword("OC_COLLAR");
            SetRamp(mat,palette,ink,width);
            return mat;
        }

        // Apply the source model's alpha test only to the masked face layers.
        static void SetTexturedMaterials(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var source = materials[i];
                if (!source) throw new System.Exception("Missing material on " + renderer.name);
                var atlas = source.name.StartsWith("08") || source.name.StartsWith("19") ? "tex20"
                    : renderer.name.StartsWith("02 • 短发") ? "tex22" : "tex19";
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/OCLive/" + atlas + ".png");
                if (!texture) throw new FileNotFoundException(atlas);
                Debug.Log($"OC atlas {renderer.name} {source.name} -> {atlas}");
                bool clip = source.name.StartsWith("01") || source.name.StartsWith("02")
                    || source.name.StartsWith("03") || source.name.StartsWith("06")
                    || source.name.StartsWith("09");
                bool brow = source.name.StartsWith("06") && renderer.name.StartsWith("01 • 面部");
                bool faceSkin = source.name.StartsWith("00") && renderer.name.StartsWith("01 • 面部");
                bool jaw = source.name.StartsWith("19") && renderer.name.StartsWith("03 • 耳与");
                bool iris = source.name.StartsWith("08") && renderer.name.StartsWith("01 • 面部");
                bool hair = renderer.name.StartsWith("02 • 短发");
                var shader = Shader.Find(faceSkin || jaw ? "OCLive/PortraitFace" :
                    iris ? "OCLive/Iris" : hair ? "OCLive/Hair" :
                    brow ? "OCLive/PortraitBrow" : clip ? "OCLive/PortraitMask" : "Unlit/Texture");
                if (!shader) throw new System.Exception("Missing shader for " + source.name);
                var path = brow ? "Assets/OCLive/PortraitBrow.mat" : faceSkin ? "Assets/OCLive/PortraitFace.mat" : jaw ? "Assets/OCLive/PortraitJaw.mat" :
                    iris ? "Assets/OCLive/Iris.mat" : hair ? "Assets/OCLive/Hair.mat" :
                    $"Assets/OCLive/{atlas}-{(clip ? "Mask" : "Base")}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!mat)
                {
                    mat = new Material(shader) { mainTexture = texture };
                    if (jaw) mat.SetFloat("_Underside",1);
                    if (clip) mat.SetFloat("_Cutoff", .42f);
                    AssetDatabase.CreateAsset(mat, path);
                }
                if (mat.shader!=shader) { mat.shader=shader; EditorUtility.SetDirty(mat); }
                materials[i] = mat;
            }
            renderer.sharedMaterials = materials;
        }

        [MenuItem("MYLG/Create Eco Scene")]
        static void Create()
        {
            CreateScene(false);
        }

        static void CreateScene(bool regenerate)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            if (!prefab)
            {
                EditorUtility.DisplayDialog("MYLG", "请先导入 " + Model, "确定");
                return;
            }
            if (File.Exists(Scene) && !regenerate)
            {
                EditorUtility.DisplayDialog("MYLG", "已存在 Eco.unity，请直接打开或先将旧场景改名。", "确定");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            if (!System.Array.Exists(root.GetComponentsInChildren<SkinnedMeshRenderer>(),
                r => r.name.StartsWith("EcoLocks") && r.sharedMesh && r.sharedMesh.HasVertexAttribute(VertexAttribute.Color)))
                throw new System.Exception("Expected A-Original hair with Silk colors. Re-export Avatar.fbx.");
            root.transform.rotation = Quaternion.Euler(0,180,0) * root.transform.rotation;
            PrefabUtility.RecordPrefabInstancePropertyModifications(root.transform);
            var animator = root.GetComponent<Animator>();
            if (animator)
            {
                animator.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            }
            bool first = true, hasCotton=false, hasJacket=false;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (r.name.StartsWith("01 • 面部") || r.name.StartsWith("02 • 短发")
                    || r.name.StartsWith("03 • 耳与")) SetTexturedMaterials(r);
                else if (r.name.Contains("肩颈与锁骨") && r is SkinnedMeshRenderer neck)
                {
                    const string path = "Assets/OCLive/PortraitSkin.mat";
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (!mat)
                    {
                        mat = new Material(Shader.Find("OCLive/PortraitSkin"));
                        AssetDatabase.CreateAsset(mat,path);
                    }
                    VerifyLayers(neck);
                    SetRamp(mat,"cb8882 e6aba3 f2c0b6 f8d1c8 ffe0d4 ffeee6 fff4ed","6b3737",.00048f);
                    var colors = neck.sharedMesh.colors;
                    float minG = 1, maxG = 0;
                    foreach (Color c in colors) { minG = Mathf.Min(c.g,minG); maxG = Mathf.Max(c.g,maxG); }
                    Debug.Log($"OC neck color samples={colors.Length}, green range={minG:F3}..{maxG:F3}");
                    if (colors.Length == 0 || minG >= maxG)
                        throw new System.Exception("Shoulder mesh is missing Tone colors");
                    r.sharedMaterial = mat;
                }
                else if (r.name.StartsWith("EcoLocks") && Shader.Find("OCLive/Silk") is Shader silk)
                {
                    const string path = "Assets/OCLive/Silk.mat";
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (!mat)
                    {
                        mat = new Material(silk);
                        AssetDatabase.CreateAsset(mat, path);
                    }
                    r.sharedMaterial = mat;
                }
                else
                {
                    var mats = r.sharedMaterials;
                    for (int i=0; i<mats.Length; i++)
                    {
                        var source = mats[i];
                        if (!source || !source.HasProperty("_Color") || source.color.a < .01f) continue;
                        var cloth=Cloth(source.name,r);
                        if (cloth)
                        {
                            mats[i]=cloth;
                            hasCotton |= cloth.IsKeywordEnabled("OC_COTTON");
                            hasJacket |= cloth.IsKeywordEnabled("OC_WOOL");
                            continue;
                        }
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long id);
                        string path = $"Assets/OCLive/Matte-{id}.mat";
                        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                        if (!mat)
                        {
                            mat = new Material(Shader.Find("OCLive/Matte")) { color = source.color };
                            AssetDatabase.CreateAsset(mat,path);
                        }
                        if (source.name.StartsWith("Peach"))
                        {
                            mat.color = new Color(.95f,.878f,.84f);
                            mat.SetFloat("_Skin",0f);
                            EditorUtility.SetDirty(mat);
                        }
                        mats[i] = mat;
                    }
                    r.sharedMaterials = mats;
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                first = false;
            }
            if (first)
            {
                Debug.LogError("FBX 没有可见网格，未保存场景。");
                return;
            }
            if (!hasCotton || !hasJacket) throw new System.Exception("Missing original clothing materials");
            var cam = new GameObject("OBS Output").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            // Match the A-Original Peek camera, including its slight downward tilt.
            cam.orthographicSize = .5104f/2;
            float distance = 2;
            cam.transform.position = new Vector3(0,.3884f,-distance);
            cam.transform.rotation = Quaternion.Euler(.009f*Mathf.Rad2Deg,0,0);
            cam.nearClipPlane = .001f;
            cam.farClipPlane = distance * 2 + 1;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.green;
            cam.allowHDR = cam.allowMSAA = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.52f, .52f, .55f);
            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = .42f;
            light.shadows = LightShadows.None;
            light.transform.rotation = Quaternion.Euler(25, -25, 0);
            var driver = cam.gameObject.AddComponent<EcoAvatar>();
            driver.output = cam;
            driver.avatar = root.transform;
            EditorSceneManager.SaveScene(scene, Scene);
            Selection.activeGameObject = cam.gameObject;
        }

        [MenuItem("MYLG/Build Windows Eco")]
        static void Build()
        {
            if (!File.Exists(Scene))
            {
                Debug.LogError("请先创建 Eco 场景。");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var path = EditorUtility.SaveFilePanel("保存至独立空目录", "", "MYLG.exe", "exe");
            if (path.Length == 0) return;
            if (Directory.GetFileSystemEntries(Path.GetDirectoryName(path)).Length != 0)
            {
                Debug.LogError("请为构建选择独立空目录，避免覆盖已有文件。");
                return;
            }
            var report = BuildPipeline.BuildPlayer(new[] { Scene }, path,
                BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("MYLG 构建结果 " + report.summary.result);
        }

        public static void BuildWindows()
        {
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(Model))
                throw new FileNotFoundException("FBX import failed", Model);
            var importer = (ModelImporter)AssetImporter.GetAtPath(Model);
            if (importer.importTangents!=ModelImporterTangents.None)
            {
                importer.importTangents=ModelImporterTangents.None;
                importer.SaveAndReimport();
            }
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-regenerateEco") >= 0)
                CreateScene(true);
            else if (!File.Exists(Scene)) Create();
            if (!File.Exists(Scene)) throw new IOException("Cannot save " + Scene);
            BuildHairBounds.Write(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
            PlayerSettings.bundleVersion = "1.4.3";
            PlayerSettings.meshDeformation = MeshDeformation.GPUBatched;
            PlayerSettings.productName = "MYLG";
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.defaultScreenWidth = 960;
            PlayerSettings.defaultScreenHeight = 540;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.runInBackground = true;
            Directory.CreateDirectory("Build/Windows");
            var report = BuildPipeline.BuildPlayer(new[] { Scene }, "Build/Windows/MYLG.exe",
                BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new System.Exception("Build result " + report.summary.result);
        }
    }
}
