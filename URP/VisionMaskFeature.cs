using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Fixer33.VisionCone.URP
{
    /// <summary>
    /// URP renderer feature (RenderGraph): darkens and desaturates everything outside the visible area of
    /// <see cref="Source"/>. Two passes: the source's <see cref="VisionSource.VisibleAreaMesh"/> (plus <see cref="ExtraAreaMesh"/>) is drawn into a
    /// TOP-DOWN R8 mask (an orthographic view straight down over the part of the area the camera can see; 1 inside, 0 outside, bilinear so the
    /// edge is soft), then a full-screen blit rebuilds each pixel's world position from the camera depth, moves it <see cref="WallBias"/> metres
    /// along its surface normal (horizontal part only) and keeps the colour where that ground footprint lies in the mask; elsewhere it applies
    /// <see cref="OutsideBrightness"/> and <see cref="OutsideSaturation"/> and swaps the camera colour. So a wall face at the edge of the area is lit
    /// like the ground in front of it and the far side of a wall stays dark, for any camera angle.
    /// Needs the camera depth texture (requested through <c>ConfigureInput(Depth)</c>); transparent surfaces take the footprint of what is behind them.
    /// Does nothing while <see cref="Source"/> is null, the mesh is empty, or for preview / reflection cameras.
    /// Only compiled when com.unity.render-pipelines.universal 17.0+ is installed.
    /// </summary>
    public sealed class VisionMaskFeature : ScriptableRendererFeature
    {
        /// <summary>Shader used by the feature (mask pass 0, composite pass 1).</summary>
        public const string ShaderName = "Hidden/Fixer33/VisionCone/VisionMask";

        /// <summary>Brightness outside the visible area (0 = black, 1 = unchanged).</summary>
        [Range(0f, 1f)] public float OutsideBrightness = 0.15f;

        /// <summary>Saturation outside the visible area (0 = grey, 1 = unchanged).</summary>
        [Range(0f, 1f)] public float OutsideSaturation = 0.1f;

        /// <summary>When the pass runs.</summary>
        public RenderPassEvent PassEvent = RenderPassEvent.BeforeRenderingPostProcessing;

        /// <summary>Texels of the top-down mask along its longer side (square texels). Higher is sharper; the mask pass is one small mesh draw either way.</summary>
        [Range(128, 4096)] public int MaskResolution = 1024;

        /// <summary>Metres a pixel is moved along its surface normal (horizontal part) before the mask test, so a wall face lying on the area edge counts as inside.</summary>
        [Range(0f, 2f)] public float WallBias = 0.3f;

        /// <summary>Metres added around the ground the camera sees when the top-down mask region is picked (tall things near the screen edge stand on ground beyond it).</summary>
        [Min(0f)] public float FootprintMargin = 6f;

        [SerializeField, HideInInspector] private Shader _shader;

        private Material _material;
        private VisionMaskPass _pass;

        /// <summary>The viewer whose visible area is masked. Set by game code at runtime (scene objects cannot live in a renderer asset). Null = the pass does nothing.</summary>
        public static VisionSource Source { get; set; }

        /// <summary>Optional extra visible area (world-space triangles, drawn with an identity matrix, e.g. light pools of lanterns and torches) that keeps its colour like the visible area. Set by game code; null = none. Only drawn while <see cref="Source"/> is set.</summary>
        public static Mesh ExtraAreaMesh { get; set; }

        /// <inheritdoc />
        public override void Create()
        {
            if (_shader == null)
                _shader = Shader.Find(ShaderName);
            if (_material == null && _shader != null)
                _material = CoreUtils.CreateEngineMaterial(_shader);
            _pass ??= new VisionMaskPass();
            _pass.renderPassEvent = PassEvent;
        }

        /// <inheritdoc />
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var source = Source;
            if (source == null || _material == null || _pass == null)
                return;
            var mesh = source.VisibleAreaMesh;
            if (mesh == null || mesh.vertexCount == 0)
                return;

            _pass.renderPassEvent = PassEvent;
            _pass.ConfigureInput(ScriptableRenderPassInput.Depth);
            _pass.Setup(_material, mesh, ExtraAreaMesh, source.transform.position.y,
                new Vector4(OutsideBrightness, OutsideSaturation, WallBias, 0f), MaskResolution, FootprintMargin);
            renderer.EnqueuePass(_pass);
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_material);
            _material = null;
        }

        private sealed class VisionMaskPass : ScriptableRenderPass
        {
            private const int MaxMaskSize = 4096;
            private const int PaddingTexels = 2;

            private static readonly int MaskId = Shader.PropertyToID("_VisionMask");
            private static readonly int DepthId = Shader.PropertyToID("_VisionDepth");
            private static readonly int MaskViewProjectionId = Shader.PropertyToID("_VisionMaskVP");
            private static readonly int InverseViewProjectionId = Shader.PropertyToID("_VisionInvVP");
            private static readonly int CameraPositionId = Shader.PropertyToID("_VisionCameraPos");
            private static readonly int DepthSizeId = Shader.PropertyToID("_VisionDepthSize");
            private static readonly int ParamsId = Shader.PropertyToID("_VisionParams");

            private static readonly Vector2[] ViewportCorners = { new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f) };

            private Material _material;
            private Mesh _mesh;
            private Mesh _extraMesh;
            private float _groundY;
            private Vector4 _params;
            private int _resolution;
            private float _margin;

            private sealed class MaskData
            {
                public Mesh Mesh;
                public Mesh ExtraMesh;
                public Material Material;
                public Matrix4x4 MaskViewProjection;
            }

            private sealed class CompositeData
            {
                public TextureHandle Color;
                public TextureHandle Mask;
                public TextureHandle Depth;
                public Material Material;
                public Matrix4x4 MaskViewProjection;
                public Matrix4x4 InverseViewProjection;
                public Vector4 CameraPosition;
                public Vector4 DepthSize;
                public Vector4 Params;
            }

            public VisionMaskPass()
            {
                profilingSampler = new ProfilingSampler("VisionMask");
                requiresIntermediateTexture = true;
            }

            public void Setup(Material material, Mesh mesh, Mesh extraMesh, float groundY, Vector4 parameters, int resolution, float margin)
            {
                _material = material;
                _mesh = mesh;
                _extraMesh = extraMesh;
                _groundY = groundY;
                _params = parameters;
                _resolution = Mathf.Clamp(resolution, 1, MaxMaskSize);
                _margin = margin;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();
                var cameraData = frameData.Get<UniversalCameraData>();
                if (_material == null || _mesh == null || resourceData.isActiveTargetBackBuffer)
                    return;
                if (cameraData.cameraType == CameraType.Preview || cameraData.cameraType == CameraType.Reflection)
                    return;
                var depth = resourceData.cameraDepthTexture;
                if (!depth.IsValid())
                    return;

                var extra = _extraMesh != null && _extraMesh.vertexCount > 0 ? _extraMesh : null;
                var maskViewProjection = TopDownViewProjection(cameraData.camera, extra, out var width, out var height);

                var color = resourceData.activeColorTexture;
                var colorDesc = renderGraph.GetTextureDesc(color);
                var depthDesc = renderGraph.GetTextureDesc(depth);

                // Pass 1: the visible area into a top-down R8 mask.
                var maskDesc = new TextureDesc(width, height)
                {
                    name = "_VisionMask",
                    format = SystemInfo.IsFormatSupported(GraphicsFormat.R8_UNorm, GraphicsFormatUsage.Render)
                        ? GraphicsFormat.R8_UNorm
                        : GraphicsFormat.R8G8B8A8_UNorm,
                    msaaSamples = MSAASamples.None,
                    useMipMap = false,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = Color.clear,
                };
                var mask = renderGraph.CreateTexture(maskDesc);

                using (var builder = renderGraph.AddRasterRenderPass<MaskData>("VisionMask.Mask", out var data, profilingSampler))
                {
                    data.Mesh = _mesh;
                    data.ExtraMesh = extra;
                    data.Material = _material;
                    data.MaskViewProjection = maskViewProjection;
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (MaskData d, RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalMatrix(MaskViewProjectionId, d.MaskViewProjection);
                        context.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 0, 0);
                        if (d.ExtraMesh != null)
                            context.cmd.DrawMesh(d.ExtraMesh, Matrix4x4.identity, d.Material, 0, 0);
                    });
                }

                // Pass 2: composite into a new color texture and make it the camera color.
                var destinationDesc = colorDesc;
                destinationDesc.name = "_VisionMaskColor";
                destinationDesc.clearBuffer = false;
                var destination = renderGraph.CreateTexture(destinationDesc);

                // The camera color and depth are intermediate textures rendered with the render-into-texture projection,
                // so the blit UV maps back to world space through that projection.
                var projection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true);
                var inverseViewProjection = (projection * cameraData.GetViewMatrix()).inverse;

                using (var builder = renderGraph.AddRasterRenderPass<CompositeData>("VisionMask.Composite", out var data, profilingSampler))
                {
                    data.Color = color;
                    data.Mask = mask;
                    data.Depth = depth;
                    data.Material = _material;
                    data.MaskViewProjection = maskViewProjection;
                    data.InverseViewProjection = inverseViewProjection;
                    data.CameraPosition = cameraData.worldSpaceCameraPos;
                    data.DepthSize = new Vector4(1f / depthDesc.width, 1f / depthDesc.height, depthDesc.width, depthDesc.height);
                    data.Params = _params;
                    builder.UseTexture(color);
                    builder.UseTexture(mask);
                    builder.UseTexture(depth);
                    builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (CompositeData d, RasterGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetGlobalTexture(MaskId, d.Mask);
                        cmd.SetGlobalTexture(DepthId, d.Depth);
                        cmd.SetGlobalMatrix(MaskViewProjectionId, d.MaskViewProjection);
                        cmd.SetGlobalMatrix(InverseViewProjectionId, d.InverseViewProjection);
                        cmd.SetGlobalVector(CameraPositionId, d.CameraPosition);
                        cmd.SetGlobalVector(DepthSizeId, d.DepthSize);
                        cmd.SetGlobalVector(ParamsId, d.Params);
                        Blitter.BlitTexture(cmd, d.Color, new Vector4(1f, 1f, 0f, 0f), d.Material, 1);
                    });
                }

                resourceData.cameraColor = destination;
            }

            /// <summary>
            /// Orthographic view straight down over the area meshes, cut to the ground the camera sees (plus the margin), with square texels.
            /// In the render-into-texture convention, like the camera's, so pass 1 and the composite share one UV rule.
            /// </summary>
            private Matrix4x4 TopDownViewProjection(Camera camera, Mesh extra, out int width, out int height)
            {
                var bounds = _mesh.bounds;
                if (extra != null)
                    bounds.Encapsulate(extra.bounds);

                var min = new Vector2(bounds.min.x, bounds.min.z);
                var max = new Vector2(bounds.max.x, bounds.max.z);
                if (camera != null && TryGroundView(camera, _groundY, out var viewMin, out var viewMax))
                {
                    min = Vector2.Max(min, viewMin - Vector2.one * _margin);
                    max = Vector2.Min(max, viewMax + Vector2.one * _margin);
                }

                // An empty cut (area entirely off screen): a small region; the mask stays empty.
                if (max.x <= min.x || max.y <= min.y)
                {
                    min = new Vector2(bounds.center.x, bounds.center.z);
                    max = min + Vector2.one;
                }

                var size = max - min;
                var texel = Mathf.Max(Mathf.Max(size.x, size.y) / _resolution, 1e-4f);
                width = Mathf.Clamp(Mathf.CeilToInt(size.x / texel) + 2 * PaddingTexels, 1, MaxMaskSize);
                height = Mathf.Clamp(Mathf.CeilToInt(size.y / texel) + 2 * PaddingTexels, 1, MaxMaskSize);
                var center = (min + max) * 0.5f;
                var halfX = width * texel * 0.5f;
                var halfZ = height * texel * 0.5f;

                var top = bounds.max.y + 1f;
                var eye = new Vector3(center.x, top, center.y);
                var rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(eye, rotation, Vector3.one).inverse;
                var far = top - bounds.min.y + 1f;
                var projection = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-halfX, halfX, -halfZ, halfZ, 0.01f, far), true);
                return projection * view;
            }

            /// <summary>Flat XZ box of the ground plane at <paramref name="groundY"/> under the four screen corners. False when a corner ray misses it (the camera looks above the horizon).</summary>
            private static bool TryGroundView(Camera camera, float groundY, out Vector2 min, out Vector2 max)
            {
                min = new Vector2(float.MaxValue, float.MaxValue);
                max = new Vector2(float.MinValue, float.MinValue);
                for (var i = 0; i < ViewportCorners.Length; i++)
                {
                    var ray = camera.ViewportPointToRay(new Vector3(ViewportCorners[i].x, ViewportCorners[i].y, 0f));
                    if (ray.direction.y > -1e-4f)
                        return false;
                    var distance = (groundY - ray.origin.y) / ray.direction.y;
                    if (distance < 0f)
                        return false;
                    var point = ray.origin + ray.direction * distance;
                    var flat = new Vector2(point.x, point.z);
                    min = Vector2.Min(min, flat);
                    max = Vector2.Max(max, flat);
                }

                return true;
            }
        }
    }
}
