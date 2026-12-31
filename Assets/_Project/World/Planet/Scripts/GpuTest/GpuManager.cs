using System.Diagnostics;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace _Project.World.Planet.Scripts.GpuTest
{
  [ExecuteAlways]
  public class GpuManager : MonoBehaviour
  {
    [SerializeField] private ComputeShader densityCompute;
    [SerializeField] private ComputeShader vertexCompute;
    [SerializeField] private Shader vertexShader;
    [SerializeField] private int resolution = 33;
    [SerializeField] private int workOctaves = 5;
    [SerializeField] private int workLayers = 1;
    [SerializeField] private float seed = 1337f;

    [StructLayout(LayoutKind.Sequential)]
    struct Voxel
    {
      public float density;
      public uint material;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Vertex
    {
      public Vector3 localPos;
      public Vector3 normal;
    }

    private const int TestVertexCount = 24;
    private const int TestIndexCount = 36;
    private const float TestCubeScale = 2f;

    private GraphicsBuffer _voxels;
    private GraphicsBuffer _vertices;
    private GraphicsBuffer _indices;
    private NativeArray<Voxel> _result;
    private Material _material;
    private RenderParams _renderParams;
    private int _vertexKernel;
    private bool _testReady;

    private void OnEnable()
    {
      if (!SystemInfo.supportsComputeShaders)
      {
        Debug.LogError("Compute shaders not supported");
        enabled = false;
        return;
      }

      if (densityCompute == null)
      {
        Debug.LogError("Density compute shader not assigned");
        enabled = false;
        return;
      }


      if (vertexCompute != null)
        _vertexKernel = vertexCompute.FindKernel("GenerateTestCube");
      else
        Debug.LogError("Vertex compute shader not assigned");

      int count = resolution * resolution * resolution;
      _voxels = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          count,
          Marshal.SizeOf<Voxel>());
      _result = new NativeArray<Voxel>(count, Allocator.Persistent);

      _vertices = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          TestVertexCount,
          Marshal.SizeOf<Vertex>());

      _indices = new GraphicsBuffer(
          GraphicsBuffer.Target.Index | GraphicsBuffer.Target.Structured,
          TestIndexCount,
          sizeof(uint));

      CreateMaterial();
    }

    private void OnDisable()
    {
      _testReady = false;

      _vertices?.Dispose();
      _indices?.Dispose();
      _voxels?.Dispose();
      _vertices = null;
      _indices = null;
      _voxels = null;

      if (_result.IsCreated) _result.Dispose();

      if (_material != null)
      {
        if (Application.isPlaying) Destroy(_material);
        else DestroyImmediate(_material);
        _material = null;
      }
    }

    private void CreateMaterial()
    {
      Shader shader = vertexShader != null
          ? vertexShader
          : Shader.Find("GpuTest/ProceduralVertices");

      if (shader == null)
      {
        Debug.LogError("Vertex shader 'GpuTest/ProceduralVertices' not found");
        return;
      }

      _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
      _material.SetFloat("_Scale", TestCubeScale);
      _material.SetBuffer("_Vertices", _vertices);

      float boundsSize = TestCubeScale * 3f;
      _renderParams = new RenderParams(_material)
      {
        camera = null,
        layer = 0,
        worldBounds = new Bounds(Vector3.zero, Vector3.one * boundsSize),
        shadowCastingMode = ShadowCastingMode.Off,
        receiveShadows = false
      };
    }

    [ContextMenu("Test Vertices")]
    private void TestVertices()
    {
      if (vertexCompute == null || _vertices == null || _indices == null)
      {
        Debug.LogError("Vertex test is not set up correctly");
        return;
      }

      Stopwatch stopwatch = new();
      stopwatch.Start();

      vertexCompute.SetBuffer(_vertexKernel, "_Vertices", _vertices);
      vertexCompute.SetBuffer(_vertexKernel, "_Indices", _indices);
      vertexCompute.SetInt("_Resolution", resolution);
      vertexCompute.Dispatch(_vertexKernel, 1, 1, 1);

      if (_material == null)
      {
        Debug.LogError("Vertex material is not set up correctly");
        return;
      }

      _material.SetBuffer("_Vertices", _vertices);
      _testReady = true;

      Debug.Log($"Test cube dispatched in {stopwatch.Elapsed.TotalMilliseconds:F3} ms " +
                $"({TestVertexCount} vertices, {TestIndexCount} indices)");

      DrawTestMesh();

#if UNITY_EDITOR
      UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
      UnityEditor.SceneView.RepaintAll();
#endif
    }

    private void DrawTestMesh()
    {
      if (!_testReady || _material == null || _indices == null) return;

      Graphics.RenderPrimitivesIndexed(
          _renderParams,
          MeshTopology.Triangles,
          _indices,
          TestIndexCount);
    }

    public void Update()
    {
      DrawTestMesh();
    }
  }
}
