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
    private int _densityKernel;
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

      _densityKernel = densityCompute.FindKernel("GenerateDensity");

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

    [ContextMenu("Dispatch")]
    private void Dispatch()
    {
      Stopwatch stopwatch = new Stopwatch();
      stopwatch.Start();
      densityCompute.SetBuffer(_densityKernel, "_Voxels", _voxels);
      densityCompute.SetInt("_Resolution", resolution);
      densityCompute.SetVector("_Min", new Vector4(-10f, -10f, -10f, 0f));
      densityCompute.SetVector("_Max", new Vector4(10f, 10f, 10f, 0f));
      densityCompute.SetFloat("_Radius", 100f);
      densityCompute.SetInt("_Octaves", workOctaves);
      densityCompute.SetInt("_WorkLayers", workLayers);
      densityCompute.SetFloat("_Seed", seed);

      int groups = Mathf.CeilToInt(resolution / 4f);
      densityCompute.Dispatch(_densityKernel, groups, groups, groups);

      AsyncGPUReadback.RequestIntoNativeArray(ref _result, _voxels, request =>
      {
        if (request.hasError) { Debug.LogError("Readback failed"); return; }
        Debug.Log($"Readback completed in {stopwatch.ElapsedMilliseconds} ms");

        foreach (Voxel voxel in _result)
        {
          //Debug.Log($"Voxel density = {voxel.density},  material = {voxel.material}");
        }
      });
    }

    [ContextMenu("Benchmark")]
    private void Benchmark()
    {
      Voxel[] resultArray = new Voxel[resolution * resolution * resolution];
      int groups = Mathf.CeilToInt(resolution / 4f);

      densityCompute.SetBuffer(_densityKernel, "_Voxels", _voxels);
      densityCompute.SetInt("_Resolution", resolution);
      densityCompute.SetVector("_Min", new Vector4(-10, -10, -10, 0));
      densityCompute.SetVector("_Max", new Vector4(10, 10, 10, 0));
      densityCompute.SetFloat("_Radius", 100f);
      densityCompute.SetInt("_Octaves", workOctaves);
      densityCompute.SetInt("_WorkLayers", workLayers);
      densityCompute.SetFloat("_Seed", seed);

      for (int i = 0; i < 20; i++)
        densityCompute.Dispatch(_densityKernel, groups, groups, groups);
      _voxels.GetData(resultArray);

      var sw = new Stopwatch();

      sw.Restart();
      densityCompute.Dispatch(_densityKernel, groups, groups, groups);
      _voxels.GetData(resultArray);
      sw.Stop();
      double t1 = sw.Elapsed.TotalMilliseconds;

      const int N = 2000;
      sw.Restart();
      for (int i = 0; i < N; i++)
        densityCompute.Dispatch(_densityKernel, groups, groups, groups);
      _voxels.GetData(resultArray);
      sw.Stop();
      double tN = sw.Elapsed.TotalMilliseconds;

      Debug.Log(
          $"1 Dispatch+Sync: {t1:F2} ms | {N} Dispatches: {tN:F2} ms " +
          $"→ ca. {(tN - t1) / (N - 1):F3} ms pro Dispatch (CPU-Enqueue + GPU)");
    }
  }
}
