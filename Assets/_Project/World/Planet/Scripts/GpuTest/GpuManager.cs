using System.Diagnostics;
using System.Runtime.InteropServices;
using _Project.World.Atmosphere.Shader;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using Unity.Collections;
using Unity.Mathematics;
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
    [SerializeField] private int resolution = 32;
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

    private const float TestCubeScale = 2f;

    private GraphicsBuffer _voxels;
    private GraphicsBuffer _vertices;
    private GraphicsBuffer _densities;
    private GraphicsBuffer _indices;
    private NativeArray<Voxel> _result;
    private Material _material;
    private RenderParams _renderParams;
    private int _vertexKernel;
    private int _densityKernel;
    private int _allocatedResolution = -1;
    private bool _testReady;
    private int _currentIndexCount;
    private uint[] _edgeInit;
    private uint[] _counterInit = new uint[2];

    private GraphicsBuffer _mcRegularCellData;
    private GraphicsBuffer _mcRegularCellClass;
    private GraphicsBuffer _mcRegularVertexData;

    private GraphicsBuffer _edgeToVertex;
    private GraphicsBuffer _counters;


    private GraphicsBuffer _chunks;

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
      if (densityCompute != null)
        _densityKernel = densityCompute.FindKernel("GenerateDensity");
      else
        Debug.LogError("Vertex compute shader not assigned");

      AllocateBuffers();
      if (_vertices == null) return;

      CreateMaterial();
    }

    private void OnValidate()
    {
      resolution = Mathf.Max(1, resolution);
    }

    private void AllocateBuffers()
    {
      ReleaseBuffers();

      resolution = Mathf.Max(1, resolution);
      int res = resolution;
      long cellsL = (long)res * res * res;
      long samplesL = (long)res + 1;
      long densityCountL = samplesL * samplesL * samplesL;
      long edgeCountL = 3L * res * samplesL * samplesL;
      long maxIndexCountL = 15L * cellsL; // worst case: 5 triangles per Marching Cubes cell

      if (maxIndexCountL > int.MaxValue)
      {
        Debug.LogError($"Resolution {res} is too large for 32-bit buffer indices/memory.");
        enabled = false;
        return;
      }

      int count = (int)cellsL;
      int densityCount = (int)densityCountL;
      int edgeCount = (int)edgeCountL;
      int maxIndexCount = (int)maxIndexCountL;

      int chunkCount = 1; //TODO: DYNAMIC;

      _voxels = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          count,
          Marshal.SizeOf<Voxel>());
      _result = new NativeArray<Voxel>(count, Allocator.Persistent);

      // A vertex is allocated per triangle corner before deduplication, so
      // maxIndexCount is a safe upper bound for the vertex buffer as well.
      _vertices = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          maxIndexCount,
          Marshal.SizeOf<Vertex>());

      _indices = new GraphicsBuffer(
          GraphicsBuffer.Target.Index | GraphicsBuffer.Target.Structured,
          maxIndexCount,
          sizeof(uint));

      _densities = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          densityCount * chunkCount,
          sizeof(float));

      _mcRegularCellClass = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          TablesGpu.RawRegularCellClass.Length,
          sizeof(uint));

      _mcRegularCellData = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          TablesGpu.RawRegularCellData.Length,
          Marshal.SizeOf<TablesGpu.RegularCellDataGpu>());

      _mcRegularVertexData = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          TablesGpu.RawRegularVertexData.Length,
          sizeof(uint));

      _mcRegularCellClass.SetData(TablesGpu.RawRegularCellClass);
      _mcRegularCellData.SetData(TablesGpu.RawRegularCellData);
      _mcRegularVertexData.SetData(TablesGpu.RawRegularVertexData);

      _edgeToVertex = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          edgeCount,
          sizeof(uint));
      _edgeInit = new uint[edgeCount];
      for (int i = 0; i < edgeCount; i++)
        _edgeInit[i] = 0xFFFFFFFFu;

      _counters = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          2,
          sizeof(uint));

      _chunks = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          chunkCount,
          Marshal.SizeOf<Morton128>());

      _allocatedResolution = res;
    }

    private void ReleaseBuffers()
    {
      _testReady = false;
      _currentIndexCount = 0;
      _allocatedResolution = -1;

      _vertices?.Dispose();
      _indices?.Dispose();
      _voxels?.Dispose();
      _densities?.Dispose();
      _mcRegularCellClass?.Dispose();
      _mcRegularCellData?.Dispose();
      _mcRegularVertexData?.Dispose();
      _edgeToVertex?.Dispose();
      _counters?.Dispose();
      _chunks?.Dispose();
      _vertices = null;
      _indices = null;
      _voxels = null;
      _densities = null;
      _mcRegularCellClass = null;
      _mcRegularCellData = null;
      _mcRegularVertexData = null;
      _edgeToVertex = null;
      _counters = null;
      _chunks = null;

      if (_result.IsCreated) _result.Dispose();
    }

    private void OnDisable()
    {
      ReleaseBuffers();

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
      TestVertices(new Morton128[] {
        new int3(1, 0, 0).EncodeToMorton(2),
      });
    }
    private void TestVertices(Morton128[] chunks)
    {
      if (vertexCompute == null || densityCompute == null)
      {
        Debug.LogError("Vertex test is not set up correctly");
        return;
      }

      if (_vertices == null || _indices == null || _allocatedResolution != resolution)
      {
        AllocateBuffers();
        if (_vertices == null) return;
        if (_material == null) CreateMaterial();
        _material.SetBuffer("_Vertices", _vertices);
      }

      int chunkCount = 1;

      int samples = resolution + 1;
      int samplesPerChunk = samples * samples * samples;

      int groupsPerDimension = Mathf.CeilToInt(samples / 4f);
      int groupsPerChunk = groupsPerDimension * groupsPerDimension * groupsPerDimension;

      int totalGroups = chunkCount * groupsPerChunk;
      int totalDensityCount = chunkCount * samplesPerChunk;


      _chunks.SetData(chunks);


      Stopwatch stopwatch = new();
      stopwatch.Start();

      densityCompute.SetBuffer(_densityKernel, "_Densities", _densities);
      densityCompute.SetInt("_Resolution", resolution);
      densityCompute.SetFloat("_Scale", 1f);
      densityCompute.SetFloats("_Radius", 10.0f);
      densityCompute.SetInt("_Seed", 10);
      densityCompute.SetInt("_Octaves", workOctaves);
      densityCompute.SetInt("_WorkLayers", workLayers);

      densityCompute.SetBuffer(_densityKernel, "_Chunks", _chunks);

      densityCompute.SetInt("_GroupsPerDimension", groupsPerDimension);


      densityCompute.Dispatch(
          _densityKernel,
          totalGroups,
          1,
          1
      );


      _edgeToVertex.SetData(_edgeInit);
      _counters.SetData(_counterInit);


      vertexCompute.SetBuffer(_vertexKernel, "_Vertices", _vertices);
      vertexCompute.SetBuffer(_vertexKernel, "_Indices", _indices);
      vertexCompute.SetBuffer(_vertexKernel, "_Densities", _densities);
      vertexCompute.SetInt("_Resolution", resolution);
      vertexCompute.SetFloat("_Scale", 1f);
      vertexCompute.SetFloat("_IsoLevel", 0f);


      vertexCompute.SetBuffer(_vertexKernel, "_Chunks", _chunks);


      vertexCompute.SetBuffer(_vertexKernel, "_RegularCellClass", _mcRegularCellClass);
      vertexCompute.SetBuffer(_vertexKernel, "_RegularCellData", _mcRegularCellData);
      vertexCompute.SetBuffer(_vertexKernel, "_RegularVertexData", _mcRegularVertexData);

      vertexCompute.SetBuffer(_vertexKernel, "_EdgeToVertex", _edgeToVertex);
      vertexCompute.SetBuffer(_vertexKernel, "_Counters", _counters);

      vertexCompute.SetInt("_GroupsPerDimension", groupsPerDimension);

      vertexCompute.Dispatch(_vertexKernel, chunkCount * groupsPerChunk, 1, 1);

      uint[] counters = new uint[2];
      _counters.GetData(counters);
      int vertexCount = (int)counters[0];
      int indexCount = (int)counters[1];

      if (_material == null)
      {
        Debug.LogError("Vertex material is not set up correctly");
        return;
      }

      _material.SetBuffer("_Vertices", _vertices);
      _currentIndexCount = indexCount;
      _testReady = indexCount > 0;


      Debug.Log($"Marching cubes dispatched in {stopwatch.Elapsed.TotalMilliseconds:F3} ms " +
                $"({vertexCount} vertices, {indexCount} indices, {indexCount / 3} triangles)");

      DrawTestMesh();

#if UNITY_EDITOR
      UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
      UnityEditor.SceneView.RepaintAll();
#endif
    }




    private void DrawTestMesh()
    {
      if (!_testReady || _material == null || _indices == null || _currentIndexCount <= 0) return;

      Graphics.RenderPrimitivesIndexed(
          _renderParams,
          MeshTopology.Triangles,
          _indices,
          _currentIndexCount);
    }

    public void Update()
    {
      DrawTestMesh();
    }
  }
}
