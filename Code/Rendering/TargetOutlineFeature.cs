using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RendererUtils;

public sealed class TargetOutlineFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public sealed class Settings
    {
        [Header("Selection Filter (Rendering Layers)")]
        public uint renderingLayerMask = 1u << 23; // must match TargetableVisuals bit

        [Header("Materials")]
        public Material maskMaterial;      // Riviana/TargetOutlineMask
        public Material compositeMaterial; // Riviana/TargetOutlineComposite

        [Header("Mask RT")]
        [Range(0.25f, 1f)] public float maskScale = 0.5f;

        [Header("Composite")]
        [Range(1, 12)] public int thicknessPx = 4;
        [Range(0f, 4f)] public float intensity = 1.0f;

        [Header("Events")]
        public RenderPassEvent maskEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        public RenderPassEvent compositeEvent = RenderPassEvent.BeforeRenderingPostProcessing;
    }

    [SerializeField] private Settings settings = new();

    private MaskPass _maskPass;
    private CompositePass _compositePass;

    // -------- Runtime knobs (driven by TargetableVisuals) --------
    private static int _runtimeThicknessPx = -1;
    private static float _runtimeMaskScale = 1f;

    public static int RuntimeThicknessPx => _runtimeThicknessPx;
    public static float RuntimeMaskScale => _runtimeMaskScale;

    public static void SetRuntimeThicknessPx(int px)
    {
        _runtimeThicknessPx = Mathf.Clamp(px, 1, 64);
    }

    public override void Create()
    {
        _runtimeMaskScale = Mathf.Clamp(settings.maskScale, 0.25f, 1f);

        // Default runtime thickness to inspector thickness (until a target overrides it)
        if (_runtimeThicknessPx <= 0)
            _runtimeThicknessPx = Mathf.Clamp(settings.thicknessPx, 1, 64);

        _maskPass = new MaskPass(settings) { renderPassEvent = settings.maskEvent };
        _compositePass = new CompositePass(settings) { renderPassEvent = settings.compositeEvent };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!settings.maskMaterial || !settings.compositeMaterial)
            return;

        // Keep in sync if user changes maskScale in inspector
        _runtimeMaskScale = Mathf.Clamp(settings.maskScale, 0.25f, 1f);

        renderer.EnqueuePass(_maskPass);
        renderer.EnqueuePass(_compositePass);
    }

    // ---------------- Mask Pass ----------------
    private sealed class MaskPass : ScriptableRenderPass
    {
        private readonly Settings _s;
        private static readonly int MaskTexId = Shader.PropertyToID("_TargetOutlineMask");

        private sealed class PassData
        {
            public TextureHandle maskTexture;
            public TextureHandle depthTexture;
            public RendererListHandle rendererList;
        }

        public MaskPass(Settings s) => _s = s;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!_s.maskMaterial)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var resourceData = frameData.Get<UniversalResourceData>();
            var renderingData = frameData.Get<UniversalRenderingData>();

            if (!resourceData.cameraColor.IsValid())
                return;

            var desc = cameraData.cameraTargetDescriptor;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            desc.graphicsFormat = GraphicsFormat.R8G8B8A8_UNorm;

            desc.width = Mathf.Max(1, Mathf.RoundToInt(desc.width * _s.maskScale));
            desc.height = Mathf.Max(1, Mathf.RoundToInt(desc.height * _s.maskScale));

            TextureHandle maskTex = UniversalRenderer.CreateRenderGraphTexture(
                renderGraph, desc, "_TargetOutlineMaskRT", clear: true);

            TextureHandle depthTex = resourceData.activeDepthTexture.IsValid()
                ? resourceData.activeDepthTexture
                : resourceData.cameraDepth;

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("TargetOutlineMask", out var passData))
            {
                passData.maskTexture = maskTex;
                passData.depthTexture = depthTex;

                builder.SetRenderAttachment(passData.maskTexture, 0, AccessFlags.Write);

                // Only attach depth when same dimensions (maskScale==1) to avoid RG fragment-dimension mismatch
                bool canUseDepth = Mathf.Approximately(_s.maskScale, 1f);
                if (canUseDepth && passData.depthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(passData.depthTexture, AccessFlags.Read);

                builder.SetGlobalTextureAfterPass(passData.maskTexture, MaskTexId);

                var shaderTags = new[]
                {
                    new ShaderTagId("UniversalForward"),
                    new ShaderTagId("UniversalForwardOnly"),
                    new ShaderTagId("SRPDefaultUnlit")
                };

                var rld = new RendererListDesc(shaderTags, renderingData.cullResults, cameraData.camera)
                {
                    renderQueueRange = RenderQueueRange.all,
                    sortingCriteria = cameraData.defaultOpaqueSortFlags,
                    layerMask = -1,
                    renderingLayerMask = _s.renderingLayerMask,
                    overrideMaterial = _s.maskMaterial,
                    overrideMaterialPassIndex = 0
                };

                passData.rendererList = renderGraph.CreateRendererList(rld);
                builder.UseRendererList(passData.rendererList);

                builder.AllowPassCulling(false);

                builder.SetRenderFunc((PassData data, RasterGraphContext ctx) =>
                {
                    ctx.cmd.ClearRenderTarget(clearDepth: false, clearColor: true, backgroundColor: Color.clear);
                    ctx.cmd.DrawRendererList(data.rendererList);
                });
            }
        }
    }

    // ---------------- Composite Pass ----------------
    private sealed class CompositePass : ScriptableRenderPass
    {
        private readonly Settings _s;

        private static readonly int ThicknessId = Shader.PropertyToID("_ThicknessPx");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        public CompositePass(Settings s) => _s = s;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!_s.compositeMaterial)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (!resourceData.cameraColor.IsValid())
                return;

            TextureHandle cameraColor = resourceData.cameraColor;

            // Temp where we composite
            var tempDesc = renderGraph.GetTextureDesc(cameraColor);
            tempDesc.name = "_TargetOutlineCompositeTemp";
            tempDesc.clearBuffer = false;
            TextureHandle temp = renderGraph.CreateTexture(tempDesc);

            // Runtime thickness (adaptive) falls back to inspector thickness if never set
            int thickness = (_runtimeThicknessPx > 0)
                ? _runtimeThicknessPx
                : Mathf.Clamp(_s.thicknessPx, 1, 64);

            _s.compositeMaterial.SetInt(ThicknessId, thickness);          // <-- FIX: use runtime thickness
            _s.compositeMaterial.SetFloat(IntensityId, _s.intensity);

            // 1) Composite into temp using composite material
            var compositeParams = new RenderGraphUtils.BlitMaterialParameters(cameraColor, temp, _s.compositeMaterial, 0);
            RenderGraphUtils.AddBlitPass(renderGraph, compositeParams, "TargetOutlineComposite");

            // 2) Copy temp back into cameraColor
            using (var builder = renderGraph.AddRasterRenderPass<CopyBackPassData>("TargetOutlineCopyBack", out var passData))
            {
                passData.source = temp;
                passData.destination = cameraColor;
                passData.viewportScale = Vector2.one;

                builder.SetRenderAttachment(passData.destination, 0, AccessFlags.Write);
                builder.UseTexture(passData.source, AccessFlags.Read);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc((CopyBackPassData data, RasterGraphContext ctx) =>
                {
                    Blitter.BlitTexture(ctx.cmd, data.source, data.viewportScale, 0, false);
                });
            }
        }

        private sealed class CopyBackPassData
        {
            public TextureHandle source;
            public TextureHandle destination;
            public Vector2 viewportScale;
        }
    }
}
