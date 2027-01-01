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
    [SerializeField] private ComputeShader vertexCountCompute;
    [SerializeField] private ComputeShader vertexGenCompute;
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

    struct ChunkDataInfo
    {
      uint _vertexOffset;
      uint _vertexSize;
      uint _indexOffset;
      uint _indexSize;

      public uint VertexSize => _vertexSize;
      public uint IndexSize => _indexSize;

      public ChunkDataInfo(uint vertexOffset, uint vertexSize, uint indexOffset, uint indexSize)
      {
        _vertexOffset = vertexOffset;
        _vertexSize = vertexSize;
        _indexOffset = indexOffset;
        _indexSize = indexSize;
      }
    };

    private const float TestCubeScale = 2f;

    private GraphicsBuffer _voxels;
    private GraphicsBuffer _vertices;
    private GraphicsBuffer _densities;
    private GraphicsBuffer _indices;
    private NativeArray<Voxel> _result;
    private Material _material;
    private RenderParams _renderParams;
    private int _vertexCountKernel;
    private int _vertexGenKernel;
    private int _densityKernel;
    private int _allocatedResolution = -1;
    private bool _testReady;
    private int _currentIndexCount;
    private uint[] _edgeInit;
    private uint[] _counterInit;

    private GraphicsBuffer _mcRegularCellData;
    private GraphicsBuffer _mcRegularCellClass;
    private GraphicsBuffer _mcRegularVertexData;

    private GraphicsBuffer _edgeToVertex;
    private GraphicsBuffer _vertexCounts;
    private GraphicsBuffer _indexCounts;


    private GraphicsBuffer _chunks;
    private GraphicsBuffer _infos;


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


      if (vertexGenCompute != null)
        _vertexGenKernel = vertexGenCompute.FindKernel("GenerateMesh");
      else
        Debug.LogError("Vertex gen compute shader not assigned");
      if (vertexCountCompute != null)
        _vertexCountKernel = vertexCountCompute.FindKernel("CalculateVertexCounts");
      else
        Debug.LogError("Vertex count compute shader not assigned");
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

      const int chunkCount = 19; //TODO: DYNAMIC;


      resolution = Mathf.Max(1, resolution);
      int res = resolution;
      long cellsL = (long)res * res * res;
      long samplesL = (long)res + 1;
      long densityCountL = samplesL * samplesL * samplesL;
      long edgeCountL = 3L * res * samplesL * samplesL * chunkCount;
      long maxIndexCountL = 15L * cellsL * chunkCount;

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


      _voxels = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          count,
          Marshal.SizeOf<Voxel>());
      _result = new NativeArray<Voxel>(count, Allocator.Persistent);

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

      _vertexCounts = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          chunkCount,
          sizeof(uint));
      _indexCounts = new GraphicsBuffer(
        GraphicsBuffer.Target.Structured,
        chunkCount,
        sizeof(uint));

      _chunks = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          chunkCount,
          Marshal.SizeOf<Morton128>());

      _infos = new GraphicsBuffer(
        GraphicsBuffer.Target.Structured,
        chunkCount,
        Marshal.SizeOf<ChunkDataInfo>());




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
      _vertexCounts?.Dispose();
      _indexCounts?.Dispose();
      _chunks?.Dispose();
      _infos?.Dispose();
      _vertices = null;
      _indices = null;
      _voxels = null;
      _densities = null;
      _mcRegularCellClass = null;
      _mcRegularCellData = null;
      _mcRegularVertexData = null;
      _edgeToVertex = null;
      _vertexCounts = null;
      _indexCounts = null;
      _chunks = null;
      _infos = null;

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
      TestVertices(new[] {
        new int3(0, 0, 1).EncodeToMorton(3),
        new int3(0, 1, 0).EncodeToMorton(3),
        new int3(1, 0, 0).EncodeToMorton(3),
        new int3(1, 0, 1).EncodeToMorton(3),
        new int3(1, 1, 1).EncodeToMorton(3),
        new int3(1, 1, 0).EncodeToMorton(3),
        new int3(0, 1, 1).EncodeToMorton(3),
        new int3(0, 0, 0).EncodeToMorton(3),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
        new int3(0, 0, 0).EncodeToMorton(0),
      });
    }
    private void TestVertices(Morton128[] chunks)
    {
      if (vertexGenCompute == null || densityCompute == null)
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


      _counterInit = new uint[chunks.Length];

      const int chunkCount = 19;

      int samples = resolution + 1;
      int samplesPerChunk = samples * samples * samples;

      int groupsPerDimension = Mathf.CeilToInt(resolution / 4f);
      int groupsPerChunk = groupsPerDimension * groupsPerDimension * groupsPerDimension;

      int densityGroupsPerDimension = Mathf.CeilToInt((resolution + 1) / 4f);
      int densityGroupsPerChunk = densityGroupsPerDimension * densityGroupsPerDimension * densityGroupsPerDimension;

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

      densityCompute.SetInt("_GroupsPerDimension", densityGroupsPerDimension);


      densityCompute.Dispatch(
          _densityKernel,
          chunkCount * densityGroupsPerChunk,
          1,
          1
      );

      _edgeToVertex.SetData(_edgeInit);
      _vertexCounts.SetData(_counterInit);
      _indexCounts.SetData(_counterInit);

      vertexCountCompute.SetInt("_Resolution", resolution);
      vertexCountCompute.SetInt("_GroupsPerDimension", groupsPerDimension);

      vertexGenCompute.SetFloat("_IsoLevel", 0f);


      vertexCountCompute.SetBuffer(_vertexCountKernel, "_Densities", _densities);

      vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularCellClass", _mcRegularCellClass);
      vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularCellData", _mcRegularCellData);
      vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularVertexData", _mcRegularVertexData);

      vertexCountCompute.SetBuffer(_vertexCountKernel, "_EdgeToVertex", _edgeToVertex);

      vertexCountCompute.SetBuffer(_vertexCountKernel, "_VertexCounts", _vertexCounts);
      vertexCountCompute.SetBuffer(_vertexCountKernel, "_IndexCounts", _indexCounts);

      vertexCountCompute.SetBuffer(_vertexCountKernel, "_Chunks", _chunks);


      vertexCountCompute.Dispatch(
        _vertexCountKernel,
        chunkCount * groupsPerChunk,
        1,
        1
      );






      uint[] vertexCounts = new uint[chunkCount];
      uint[] indexCounts = new uint[chunkCount];
      _vertexCounts.GetData(vertexCounts);
      _indexCounts.GetData(indexCounts);

      ChunkDataInfo[] chunkInfos = new ChunkDataInfo[chunkCount];

      uint currentVertexOffset = 0;
      uint currentIndexOffset = 0;

      for (int i = 0; i < vertexCounts.Length; i++)
      {
        uint vertexCount = vertexCounts[i];
        uint indexCount = indexCounts[i];
        chunkInfos[i] = new ChunkDataInfo(currentVertexOffset, vertexCount, currentIndexOffset, indexCount);

        currentVertexOffset += vertexCount;
        currentIndexOffset += indexCount;
      }
      _currentIndexCount = (int)currentIndexOffset;

      for (int i = 0; i < chunkCount; i++)
      {
        Debug.Log($"Chunk {i}: {chunkInfos[i].VertexSize} vertices, {chunkInfos[i].IndexSize / 3} triangles.");
        if (chunkInfos[i].IndexSize == 0)
          Debug.LogWarning($"Chunk {i} generated no geometry (does not intersect the iso-surface).");
      }

      _infos.SetData(chunkInfos);


      _vertexCounts.SetData(_counterInit);
      _indexCounts.SetData(_counterInit);



      vertexGenCompute.SetBuffer(_vertexGenKernel, "_Infos", _infos);



      vertexGenCompute.SetBuffer(_vertexGenKernel, "_Vertices", _vertices);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_Indices", _indices);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_Densities", _densities);
      vertexGenCompute.SetInt("_Resolution", resolution);
      vertexGenCompute.SetFloat("_Scale", 1f);
      vertexGenCompute.SetFloat("_IsoLevel", 0f);


      vertexGenCompute.SetBuffer(_vertexGenKernel, "_Chunks", _chunks);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_RegularCellClass", _mcRegularCellClass);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_RegularCellData", _mcRegularCellData);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_RegularVertexData", _mcRegularVertexData);

      vertexGenCompute.SetBuffer(_vertexGenKernel, "_EdgeToVertex", _edgeToVertex);

      vertexGenCompute.SetBuffer(_vertexGenKernel, "_VertexCounts", _vertexCounts);
      vertexGenCompute.SetBuffer(_vertexGenKernel, "_IndexCounts", _indexCounts);

      vertexGenCompute.SetInt("_GroupsPerDimension", groupsPerDimension);

      vertexGenCompute.Dispatch(_vertexGenKernel, chunkCount * groupsPerChunk, 1, 1);
      if (_material == null)
      {
        Debug.LogError("Vertex material is not set up correctly");
        return;
      }

      _material.SetBuffer("_Vertices", _vertices);


      Debug.Log($"Marching cubes dispatched in {stopwatch.Elapsed.TotalMilliseconds:F3} ms, generated {_currentIndexCount} indices.");

      _testReady = _currentIndexCount > 0;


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
