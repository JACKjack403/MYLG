using System;
using UnityEngine;

namespace OCLive
{
    // Headless windows may skip rendering. Explicitly draw the production
    // camera and the same downsample target in both benchmark builds.
    [DefaultExecutionOrder(800)]
    internal sealed class OfflineBenchmark : MonoBehaviour
    {
        Camera view;
        RenderTexture target;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (!Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(),"--draw-test")>=0)
                new GameObject("Offscreen test").AddComponent<OfflineBenchmark>();
        }
        void Start()
        {
            view=Camera.main;
            var m=PerformanceMode.FromArgs(Environment.GetCommandLineArgs());
            target=new RenderTexture(m.WindowWidth(Environment.GetCommandLineArgs()),m.Height,0,RenderTextureFormat.ARGB32);
            foreach (var camera in Camera.allCameras) camera.enabled=false;
        }
        void LateUpdate()
        {
            var prev=RenderTexture.active;
            var src=view.targetTexture;
            view.Render();
            PortraitOutput.Resolve(src,target);
            if (Time.frameCount==26)
            {
                RenderTexture.active=target;
                var check=new Texture2D(1,1,TextureFormat.RGB24,false);
                check.ReadPixels(new Rect(target.width/2,target.height/2,1,1),0,0,false);
                var c=check.GetPixel(0,0);
                if (c.r<.2f || c.b<.1f) throw new InvalidOperationException("Blank offscreen draw");
                Debug.Log($"MYLG verified draw {src.width}x{src.height} to {target.width}x{target.height} pixel={c}");
                Destroy(check);
            }
            RenderTexture.active=prev;
        }
        void OnDestroy() { if(target) { target.Release(); Destroy(target); } }
    }
}
