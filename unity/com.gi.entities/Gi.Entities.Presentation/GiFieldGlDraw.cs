#if !GI_QUILL && (UNITY_EDITOR || UNITY_ENABLE_CHECKS)
using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Scripting.LifecycleManagement;

namespace Gi.Entities.Presentation
{
    public struct GiDrawVertex
    {
        public float3 Position;
        public Color Color;
    }

    internal struct GiFieldLines
    {
        public NativeList<GiDrawVertex> Lines;
        public NativeList<GiDrawVertex> Quads;

        public void Line(float3 from, float3 to, Color color)
        {
            Lines.Add(new GiDrawVertex { Position = from, Color = color });
            Lines.Add(new GiDrawVertex { Position = to, Color = color });
        }

        public void Quad(float3 a, float3 b, float3 c, float3 d, Color color)
        {
            Line(a, b, color);
            Line(b, c, color);
            Line(c, d, color);
            Line(d, a, color);
        }

        public void SolidQuad(float3 a, float3 b, float3 c, float3 d, Color color)
        {
            Quads.Add(new GiDrawVertex { Position = a, Color = color });
            Quads.Add(new GiDrawVertex { Position = b, Color = color });
            Quads.Add(new GiDrawVertex { Position = c, Color = color });
            Quads.Add(new GiDrawVertex { Position = d, Color = color });
        }

        public void Cuboid(float3 center, float3 size, Color color)
        {
            var half = size * 0.5f;
            var bottomA = center + new float3(-half.x, -half.y, -half.z);
            var bottomB = center + new float3(half.x, -half.y, -half.z);
            var bottomC = center + new float3(half.x, -half.y, half.z);
            var bottomD = center + new float3(-half.x, -half.y, half.z);
            var topA = center + new float3(-half.x, half.y, -half.z);
            var topB = center + new float3(half.x, half.y, -half.z);
            var topC = center + new float3(half.x, half.y, half.z);
            var topD = center + new float3(-half.x, half.y, half.z);
            Quad(bottomA, bottomB, bottomC, bottomD, color);
            Quad(topA, topB, topC, topD, color);
            Line(bottomA, topA, color);
            Line(bottomB, topB, color);
            Line(bottomC, topC, color);
            Line(bottomD, topD, color);
        }

        public void Point(float3 position, float size, Color color)
        {
            var half = size * 0.5f;
            Line(position - new float3(half, 0f, 0f), position + new float3(half, 0f, 0f), color);
            Line(position - new float3(0f, half, 0f), position + new float3(0f, half, 0f), color);
            Line(position - new float3(0f, 0f, half), position + new float3(0f, 0f, half), color);
        }

        public void Circle(float3 center, float3 normal, float radius, int segments, Color color)
        {
            PlaneAxes(normal, out var across, out var along);
            var step = 2f * math.PI / segments;
            var previous = center + (across * radius);
            for (var i = 1; i <= segments; i++)
            {
                math.sincos(i * step, out var sin, out var cos);
                var next = center + (((across * cos) + (along * sin)) * radius);
                Line(previous, next, color);
                previous = next;
            }
        }

        public void Arrow(float3 origin, float3 vector, float3 normal, Color color)
        {
            var tip = origin + vector;
            Line(origin, tip, color);
            var length = math.length(vector);
            if (length <= 0f) return;

            var back = -vector * 0.25f;
            var side = math.normalizesafe(math.cross(normal, vector)) * (length * 0.15f);
            Line(tip, tip + back + side, color);
            Line(tip, tip + back - side, color);
        }

        private static void PlaneAxes(float3 normal, out float3 across, out float3 along)
        {
            var up = math.normalizesafe(normal, new float3(0f, 1f, 0f));
            var helper = math.abs(up.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
            across = math.normalize(math.cross(helper, up));
            along = math.cross(up, across);
        }
    }

    internal struct GiFieldCulling
    {
        private const int PlanesPerCamera = 6;

        private FixedList512Bytes<float4> _planes;

        public static GiFieldCulling Of(UnityEngine.Plane[] scratch)
        {
            var culling = default(GiFieldCulling);
            if (!GiDebugConfig.DrawCull.Data) return culling;

            var gameCamera = Camera.main;
            if (gameCamera != null) culling.Add(gameCamera, scratch);
#if UNITY_EDITOR
            if (GiDebugConfig.DrawCullOther.Data || gameCamera == null)
            {
                var sceneView = UnityEditor.SceneView.lastActiveSceneView;
                if (sceneView != null && sceneView.camera != null) culling.Add(sceneView.camera, scratch);
            }
#endif
            return culling;
        }

        private void Add(Camera camera, UnityEngine.Plane[] scratch)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, scratch);
            for (var i = 0; i < PlanesPerCamera; i++) _planes.Add(new float4(scratch[i].normal, scratch[i].distance));
        }

        public bool Visible(float3 center, float3 extents)
        {
            if (_planes.Length == 0) return true;

            for (var first = 0; first < _planes.Length; first += PlanesPerCamera)
                if (Inside(first, center, extents)) return true;

            return false;
        }

        public bool Visible(float3 from, float3 to, float pad)
        {
            var min = math.min(from, to) - pad;
            var max = math.max(from, to) + pad;
            return Visible((min + max) * 0.5f, (max - min) * 0.5f);
        }

        private bool Inside(int first, float3 center, float3 extents)
        {
            for (var i = first; i < first + PlanesPerCamera; i++)
            {
                var plane = _planes[i];
                var distance = math.dot(plane.xyz, center) + plane.w;
                var reach = math.dot(extents, math.abs(plane.xyz));
                if (distance + reach < 0f) return false;
            }

            return true;
        }
    }

    [NoAutoStaticsCleanup]
    internal sealed class GiFieldGlRenderer : IDisposable
    {
        private const string ColouredShaderName = "Hidden/Internal-Colored";

        private static readonly int SourceBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DestinationBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int CullId = Shader.PropertyToID("_Cull");
        private static readonly int DepthWriteId = Shader.PropertyToID("_ZWrite");

        private readonly Material _material;
        private readonly Geometry _heat = new Geometry(true);
        private readonly Geometry _wire = new Geometry(false);
        private bool _disposed;

        private sealed class Geometry
        {
            private const MeshUpdateFlags Flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            private readonly bool _filled;
            private Mesh _mesh;
            private int _capacity;

            public Geometry(bool filled) => _filled = filled;

            public void Upload(NativeList<GiDrawVertex> vertices)
            {
                if (vertices.Length == 0) return;
                if (_capacity < vertices.Length) Grow(math.ceilpow2(vertices.Length));
                _mesh.SetVertexBufferData(vertices.AsArray(), 0, 0, vertices.Length, 0, Flags);
                var count = _filled ? vertices.Length / 4 * 6 : vertices.Length;
                var topology = _filled ? MeshTopology.Triangles : MeshTopology.Lines;
                _mesh.SetSubMesh(0, new SubMeshDescriptor(0, count, topology) { vertexCount = vertices.Length }, MeshUpdateFlags.DontValidateIndices);
            }

            private void Grow(int capacity)
            {
                if (_mesh == null)
                {
                    _mesh = new Mesh { name = "Gi field overlay", hideFlags = HideFlags.HideAndDontSave };
                    _mesh.MarkDynamic();
                }

                _mesh.SetVertexBufferParams(capacity,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4));
                using var indices = new NativeArray<int>(_filled ? capacity / 4 * 6 : capacity, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                FillIndices(indices, capacity);
                _mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt32);
                _mesh.SetIndexBufferData(indices, 0, 0, indices.Length, Flags);
                _mesh.subMeshCount = 1;
                _capacity = capacity;
            }

            private void FillIndices(NativeArray<int> indices, int capacity)
            {
                if (_filled)
                {
                    for (int v = 0, i = 0; v < capacity; v += 4)
                    {
                        indices[i++] = v;
                        indices[i++] = v + 1;
                        indices[i++] = v + 2;
                        indices[i++] = v;
                        indices[i++] = v + 2;
                        indices[i++] = v + 3;
                    }
                }
                else
                {
                    for (var i = 0; i < indices.Length; i++) indices[i] = i;
                }
            }

            public void Draw(Camera camera, Material material)
            {
                var parameters = new RenderParams(material)
                {
                    camera = camera,
                    worldBounds = _mesh.GetSubMesh(0).bounds,
                    receiveShadows = false,
                    shadowCastingMode = ShadowCastingMode.Off,
                    lightProbeUsage = LightProbeUsage.Off,
                };
                Graphics.RenderMesh(parameters, _mesh, 0, Matrix4x4.identity);
            }

            public void Dispose()
            {
                if (_mesh != null) UnityEngine.Object.DestroyImmediate(_mesh);
            }
        }

        public GiFieldGlRenderer()
        {
            Lines = new NativeList<GiDrawVertex>(Allocator.Persistent);
            Quads = new NativeList<GiDrawVertex>(Allocator.Persistent);
            var shader = Shader.Find(ColouredShaderName);
            if (shader != null)
            {
                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _material.SetFloat(SourceBlendId, (float)BlendMode.SrcAlpha);
                _material.SetFloat(DestinationBlendId, (float)BlendMode.OneMinusSrcAlpha);
                _material.SetFloat(CullId, (float)CullMode.Off);
                _material.SetFloat(DepthWriteId, 0f);
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        public NativeList<GiDrawVertex> Lines;

        public NativeList<GiDrawVertex> Quads;

        public JobHandle Pending;
        public bool NeedsUpload;

        public readonly UnityEngine.Plane[] Scratch = new UnityEngine.Plane[6];

        public bool CanDraw => _material != null;

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            Draw(camera);
        }

        private void Draw(Camera camera)
        {
            if (_disposed || _material == null || camera == null) return;
            if (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) return;

            Pending.Complete();
            if (Lines.Length == 0 && Quads.Length == 0) return;

            if (NeedsUpload)
            {
                _heat.Upload(Quads);
                _wire.Upload(Lines);
                NeedsUpload = false;
            }

            if (Quads.Length != 0) _heat.Draw(camera, _material);
            if (Lines.Length != 0) _wire.Draw(camera, _material);
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            Pending.Complete();
            _wire.Dispose();
            _heat.Dispose();
            Lines.Dispose();
            Quads.Dispose();
            if (_material != null) UnityEngine.Object.DestroyImmediate(_material);
        }
    }
}
#endif
