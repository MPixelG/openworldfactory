using System;
using System.Collections.Generic;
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
    [SerializeField, Min(0f)] private float radius = 5.0f;
    [SerializeField] private int workLayers = 1;
    [SerializeField] private int seed = 1337;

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

      public uint VertexOffset => _vertexOffset;
      public uint VertexSize => _vertexSize;
      public uint IndexOffset => _indexOffset;
      public uint IndexSize => _indexSize;

      public ChunkDataInfo(uint vertexOffset, uint vertexSize, uint indexOffset, uint indexSize)
      {
        _vertexOffset = vertexOffset;
        _vertexSize = vertexSize;
        _indexOffset = indexOffset;
        _indexSize = indexSize;
      }
    };

    private const int MaxThreadGroupsPerDimension = 65535;

    private readonly Dictionary<Morton128, ChunkDataInfo> currentlyStoredChunks = new();
    private int _workingChunkCapacity;
    private int _vertexCapacity;
    private int _indexCapacity;
    private GraphicsBuffer _indirectArgs;
    private int _indirectArgsCapacity;
    private int _activeDrawCount;

    private GraphicsBuffer _vertices;
    private GraphicsBuffer _densities;
    private GraphicsBuffer _indices;
    private Material _material;
    private RenderParams _renderParams;
    private int _vertexCountKernel;
    private int _vertexGenKernel;
    private int _densityKernel;
    private int _allocatedResolution = -1;
    private bool _testReady;
    private uint _currentVertexCount;
    private uint _currentIndexCount;
    private uint[] _edgeInit;
    private uint[] _counterInit;

    private bool _hasGenerationSettings;
    private int _cachedSeed;
    private int _cachedOctaves;
    private int _cachedLayers;
    private float _cachedRadius;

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

      resolution = Mathf.Max(1, resolution);
      int res = resolution;
      long cellsL = (long)res * res * res;
      long samplesL = (long)res + 3;
      long maxVerticesPerChunkL = 3L * res * samplesL * samplesL;
      long maxIndicesPerChunkL = 15L * cellsL;

      if (maxVerticesPerChunkL > int.MaxValue || maxIndicesPerChunkL > int.MaxValue)
      {
        Debug.LogError($"Resolution {res} is too large for 32-bit buffer indices/memory.");
        enabled = false;
        return;
      }

      int initialVertexCapacity = (int)maxVerticesPerChunkL;
      int initialIndexCapacity = (int)maxIndicesPerChunkL;

      _vertices = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          initialVertexCapacity,
          Marshal.SizeOf<Vertex>());
      _vertexCapacity = initialVertexCapacity;

      _indices = new GraphicsBuffer(
          GraphicsBuffer.Target.Index | GraphicsBuffer.Target.Structured,
          initialIndexCapacity,
          sizeof(uint));
      _indexCapacity = initialIndexCapacity;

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

      _allocatedResolution = res;
    }

    private bool EnsureWorkingCapacity(int requiredChunkCapacity)
    {
      if (requiredChunkCapacity <= _workingChunkCapacity) return true;

      int samples = resolution + 3;
      long edgeCountPerChunkL = 3L * resolution * samples * samples;

      long newCapacityL = requiredChunkCapacity;
      if (_workingChunkCapacity > 0)
        newCapacityL = Math.Max(newCapacityL, (long)_workingChunkCapacity * 2);
      else
        newCapacityL = Math.Max(newCapacityL, 4L);

      long edgeCountL = edgeCountPerChunkL * newCapacityL;
      if (newCapacityL > int.MaxValue || edgeCountL > int.MaxValue)
      {
        Debug.LogError($"Working buffer capacity for {newCapacityL} chunks is too large for 32-bit buffer indices/memory.");
        return false;
      }

      int newCapacity = (int)newCapacityL;
      int edgeCount = (int)edgeCountL;

      _edgeToVertex?.Dispose();
      _vertexCounts?.Dispose();
      _indexCounts?.Dispose();
      _chunks?.Dispose();
      _infos?.Dispose();

      _edgeToVertex = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          edgeCount,
          sizeof(uint));
      _edgeInit = new uint[edgeCount];
      for (int i = 0; i < edgeCount; i++)
        _edgeInit[i] = 0xFFFFFFFFu;

      _vertexCounts = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          newCapacity,
          sizeof(uint));
      _indexCounts = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          newCapacity,
          sizeof(uint));
      _counterInit = new uint[newCapacity];

      _chunks = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          newCapacity,
          Marshal.SizeOf<Morton128>());

      _infos = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          newCapacity,
          Marshal.SizeOf<ChunkDataInfo>());

      _workingChunkCapacity = newCapacity;
      return true;
    }

    private bool EnsureGeometryCapacity(uint requiredVertices, uint requiredIndices)
    {
      if (requiredVertices > int.MaxValue || requiredIndices > int.MaxValue)
      {
        Debug.LogError($"Geometry capacity exceeded: {requiredVertices} vertices, {requiredIndices} indices.");
        return false;
      }

      if (requiredVertices > _vertexCapacity)
      {
        long targetL = Math.Max(requiredVertices, Math.Max(1L, (long)_vertexCapacity * 2));
        int newCapacity = (int)Math.Min(targetL, int.MaxValue);

        Vertex[] oldVertices = null;
        if (_currentVertexCount > 0)
        {
          oldVertices = new Vertex[(int)_currentVertexCount];
          _vertices.GetData(oldVertices);
        }

        _vertices?.Dispose();
        _vertexCapacity = newCapacity;
        _vertices = new GraphicsBuffer(
            GraphicsBuffer.Target.Structured,
            _vertexCapacity,
            Marshal.SizeOf<Vertex>());

        if (oldVertices != null)
          _vertices.SetData(oldVertices, 0, 0, oldVertices.Length);

        if (_material != null)
          _material.SetBuffer("_Vertices", _vertices);
      }

      if (requiredIndices > _indexCapacity)
      {
        long targetL = Math.Max(requiredIndices, Math.Max(1L, (long)_indexCapacity * 2));
        int newCapacity = (int)Math.Min(targetL, int.MaxValue);

        uint[] oldIndices = null;
        if (_currentIndexCount > 0)
        {
          oldIndices = new uint[(int)_currentIndexCount];
          _indices.GetData(oldIndices);
        }

        _indices?.Dispose();
        _indexCapacity = newCapacity;
        _indices = new GraphicsBuffer(
            GraphicsBuffer.Target.Index | GraphicsBuffer.Target.Structured,
            _indexCapacity,
            sizeof(uint));

        if (oldIndices != null)
          _indices.SetData(oldIndices, 0, 0, oldIndices.Length);
      }

      return true;
    }

    private void EnsureIndirectArgsCapacity(int requiredCount)
    {
      if (requiredCount <= _indirectArgsCapacity) return;

      int newCapacity = Math.Max(requiredCount, Math.Max(4, _indirectArgsCapacity * 2));
      _indirectArgs?.Dispose();
      _indirectArgs = new GraphicsBuffer(
          GraphicsBuffer.Target.IndirectArguments,
          newCapacity,
          GraphicsBuffer.IndirectDrawIndexedArgs.size);
      _indirectArgsCapacity = newCapacity;
    }

    private void SetActiveChunks(List<Morton128> chunks)
    {
      EnsureIndirectArgsCapacity(chunks.Count);

      List<GraphicsBuffer.IndirectDrawIndexedArgs> drawArgs = new(chunks.Count);
      foreach (Morton128 chunk in chunks)
      {
        if (!currentlyStoredChunks.TryGetValue(chunk, out ChunkDataInfo info)) continue;
        if (info.IndexSize == 0) continue;

        drawArgs.Add(new GraphicsBuffer.IndirectDrawIndexedArgs
        {
          indexCountPerInstance = info.IndexSize,
          instanceCount = 1,
          startIndex = info.IndexOffset,
          baseVertexIndex = 0,
          startInstance = 0
        });
      }

      _activeDrawCount = drawArgs.Count;
      if (_activeDrawCount > 0)
        _indirectArgs.SetData(drawArgs.ToArray(), 0, 0, _activeDrawCount);
    }

    private void ReleaseBuffers()
    {
      _testReady = false;
      _currentVertexCount = 0;
      _currentIndexCount = 0;
      _allocatedResolution = -1;
      _workingChunkCapacity = 0;
      _vertexCapacity = 0;
      _indexCapacity = 0;
      _indirectArgsCapacity = 0;
      _activeDrawCount = 0;
      _hasGenerationSettings = false;
      currentlyStoredChunks.Clear();

      _indirectArgs?.Dispose();
      _vertices?.Dispose();
      _indices?.Dispose();
      _densities?.Dispose();
      _mcRegularCellClass?.Dispose();
      _mcRegularCellData?.Dispose();
      _mcRegularVertexData?.Dispose();
      _edgeToVertex?.Dispose();
      _vertexCounts?.Dispose();
      _indexCounts?.Dispose();
      _chunks?.Dispose();
      _infos?.Dispose();

      _indirectArgs = null;
      _vertices = null;
      _indices = null;
      _densities = null;
      _mcRegularCellClass = null;
      _mcRegularCellData = null;
      _mcRegularVertexData = null;
      _edgeToVertex = null;
      _vertexCounts = null;
      _indexCounts = null;
      _chunks = null;
      _infos = null;
      _edgeInit = null;
      _counterInit = null;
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
      _material.SetBuffer("_Vertices", _vertices);

      _renderParams = new RenderParams(_material)
      {
        camera = null,
        layer = 0,
        worldBounds = new Bounds(Vector3.zero, Vector3.one * 10),
        shadowCastingMode = ShadowCastingMode.Off,
        receiveShadows = false,
      };
    }

    [ContextMenu("Test Vertices")]
    private void TestVertices()
    {
      /*TestVertices(new[] {
        new int3(0, 0, 1).EncodeToMorton(1),
        new int3(0, 1, 0).EncodeToMorton(1),
        new int3(1, 0, 0).EncodeToMorton(1),
        new int3(1, 0, 1).EncodeToMorton(1),
        new int3(1, 1, 1).EncodeToMorton(1),
      });

      TestVertices(new[] {
        new int3(0, 0, 1).EncodeToMorton(1),
        new int3(0, 1, 0).EncodeToMorton(1),
        new int3(1, 0, 0).EncodeToMorton(1),
        new int3(1, 0, 1).EncodeToMorton(1),
        new int3(1, 1, 1).EncodeToMorton(1),
        new int3(1, 1, 0).EncodeToMorton(1),
        new int3(0, 1, 1).EncodeToMorton(1),
        new int3(0, 0, 0).EncodeToMorton(1),
      });*/



      TestVertices(new[] {
        //new int3(0, 0, 0).EncodeToMorton(1),
        new int3(2, 2, 1).EncodeToMorton(3),
      });
    }
    private bool EnsureGenerationBuffers()
    {
      if (vertexGenCompute == null || vertexCountCompute == null || densityCompute == null)
      {
        Debug.LogError("Vertex test is not set up correctly: compute shaders missing");
        return false;
      }

      if (_vertices == null || _indices == null || _allocatedResolution != resolution)
      {
        AllocateBuffers();
        if (_vertices == null) return false;

        if (_material == null) CreateMaterial();
        else _material.SetBuffer("_Vertices", _vertices);
      }

      bool settingsChanged = !_hasGenerationSettings
                            || _cachedSeed != seed
                            || _cachedOctaves != workOctaves
                            || _cachedLayers != workLayers
                            || !Mathf.Approximately(_cachedRadius, radius);
      if (settingsChanged)
      {
        ResetChunkCache();
        _hasGenerationSettings = true;
        _cachedSeed = seed;
        _cachedOctaves = workOctaves;
        _cachedLayers = workLayers;
        _cachedRadius = radius;
      }

      return true;
    }

    private void ResetChunkCache()
    {
      currentlyStoredChunks.Clear();
      _currentVertexCount = 0;
      _currentIndexCount = 0;
      _activeDrawCount = 0;
      _testReady = false;
    }

    private static void DispatchInSlices(ComputeShader compute, int kernel, int totalChunks, int groupsPerChunk)
    {
      int maxChunksPerDispatch = Mathf.Max(1, MaxThreadGroupsPerDimension / groupsPerChunk);
      for (int start = 0; start < totalChunks; start += maxChunksPerDispatch)
      {
        int count = Mathf.Min(maxChunksPerDispatch, totalChunks - start);
        compute.SetInt("_ChunkOffset", start);
        compute.Dispatch(kernel, count * groupsPerChunk, 1, 1);
      }
    }

    private void TestVertices(Morton128[] chunks)
    {
      if (chunks == null || chunks.Length == 0) return;
      if (!EnsureGenerationBuffers()) return;

      List<Morton128> requestedChunks = new();
      HashSet<Morton128> requestedSet = new();
      List<Morton128> pendingChunks = new();
      int reusedCount = 0;

      foreach (Morton128 chunk in chunks)
      {
        if (!requestedSet.Add(chunk))
          continue;

        requestedChunks.Add(chunk);

        if (currentlyStoredChunks.ContainsKey(chunk))
        {
          reusedCount++;
          continue;
        }

        pendingChunks.Add(chunk);
      }

      if (pendingChunks.Count == 0)
      {
        SetActiveChunks(requestedChunks);
        Debug.Log($"All {requestedChunks.Count} requested chunks are already stored. Reusing existing mesh ({_currentIndexCount} indices, {_activeDrawCount} visible chunks).");
        _testReady = _activeDrawCount > 0;
        DrawTestMesh();
        RequestEditorRepaint();
        return;
      }

      int batchCount = pendingChunks.Count;
      Morton128[] batchChunks = pendingChunks.ToArray();

      int samples = resolution + 3;
      long densityCountPerChunkL = (long)samples * samples * samples;
      long densityCountL = densityCountPerChunkL * batchCount;
      int edgeCountPerChunk = 3 * resolution * samples * samples;

      int groupsPerDimension = Mathf.CeilToInt(resolution / 4f);
      int groupsPerChunk = groupsPerDimension * groupsPerDimension * groupsPerDimension;

      int densityGroupsPerDimension = Mathf.CeilToInt((resolution + 3) / 4f);
      int densityGroupsPerChunk = densityGroupsPerDimension * densityGroupsPerDimension * densityGroupsPerDimension;

      if (groupsPerChunk > MaxThreadGroupsPerDimension || densityGroupsPerChunk > MaxThreadGroupsPerDimension)
      {
        Debug.LogError($"Resolution {resolution} exceeds the maximum compute dispatch size.");
        return;
      }

      if (densityCountL > int.MaxValue)
      {
        Debug.LogError($"Batch of {batchCount} chunks is too large for the density buffer.");
        return;
      }

      if (!EnsureWorkingCapacity(batchCount)) return;

      int densityCount = (int)densityCountL;

      Stopwatch stopwatch = Stopwatch.StartNew();

      _chunks.SetData(batchChunks);

      // Densities only live for this batch and are discarded once the meshes are generated.
      _densities = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          densityCount,
          sizeof(float));

      try
      {
        densityCompute.SetBuffer(_densityKernel, "_Densities", _densities);
        densityCompute.SetInt("_Resolution", resolution);
        densityCompute.SetFloat("_Scale", 1f);
        densityCompute.SetFloats("_Radius", radius);
        densityCompute.SetInt("_Seed", seed);
        densityCompute.SetInt("_Octaves", workOctaves);
        densityCompute.SetInt("_WorkLayers", workLayers);
        densityCompute.SetBuffer(_densityKernel, "_Chunks", _chunks);
        densityCompute.SetInt("_GroupsPerDimension", densityGroupsPerDimension);

        DispatchInSlices(densityCompute, _densityKernel, batchCount, densityGroupsPerChunk);

        // Only reset the working range used by the new chunks.
        _edgeToVertex.SetData(_edgeInit, 0, 0, batchCount * edgeCountPerChunk);
        _vertexCounts.SetData(_counterInit, 0, 0, batchCount);
        _indexCounts.SetData(_counterInit, 0, 0, batchCount);

        vertexCountCompute.SetInt("_Resolution", resolution);
        vertexCountCompute.SetInt("_GroupsPerDimension", groupsPerDimension);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_Densities", _densities);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularCellClass", _mcRegularCellClass);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularCellData", _mcRegularCellData);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_RegularVertexData", _mcRegularVertexData);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_EdgeToVertex", _edgeToVertex);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_VertexCounts", _vertexCounts);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_IndexCounts", _indexCounts);
        vertexCountCompute.SetBuffer(_vertexCountKernel, "_Chunks", _chunks);

        DispatchInSlices(vertexCountCompute, _vertexCountKernel, batchCount, groupsPerChunk);

        uint[] vertexCounts = new uint[batchCount];
        uint[] indexCounts = new uint[batchCount];
        _vertexCounts.GetData(vertexCounts); //TODO: make this faster, maybe another compute shader?
        _indexCounts.GetData(indexCounts);

        ChunkDataInfo[] chunkInfos = new ChunkDataInfo[batchCount];
        uint vertexOffset = _currentVertexCount;
        uint indexOffset = _currentIndexCount;

        for (int i = 0; i < batchCount; i++)
        {
          chunkInfos[i] = new ChunkDataInfo(vertexOffset, vertexCounts[i], indexOffset, indexCounts[i]);
          vertexOffset += vertexCounts[i];
          indexOffset += indexCounts[i];
        }

        if (!EnsureGeometryCapacity(vertexOffset, indexOffset))
          return;

        _infos.SetData(chunkInfos);
        _vertexCounts.SetData(_counterInit, 0, 0, batchCount);
        _indexCounts.SetData(_counterInit, 0, 0, batchCount);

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

        DispatchInSlices(vertexGenCompute, _vertexGenKernel, batchCount, groupsPerChunk);

        _currentVertexCount = vertexOffset;
        _currentIndexCount = indexOffset;

        for (int i = 0; i < batchCount; i++)
          currentlyStoredChunks.Add(batchChunks[i], chunkInfos[i]);

        SetActiveChunks(requestedChunks);
      }
      finally
      {
        _densities?.Dispose();
        _densities = null;
      }

      stopwatch.Stop();
      if (_material == null)
      {
        Debug.LogError("Vertex material is not set up correctly");
        return;
      }

      _material.SetBuffer("_Vertices", _vertices);

      Debug.Log($"Generated {batchCount} new chunk(s), reused {reusedCount}. Marching cubes dispatched in {stopwatch.Elapsed.TotalMilliseconds:F3} ms, total {_currentIndexCount} indices, {_activeDrawCount} visible chunks.");

      _testReady = _activeDrawCount > 0;
      DrawTestMesh();
      RequestEditorRepaint();
    }

    private static void RequestEditorRepaint()
    {
#if UNITY_EDITOR
      UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
      UnityEditor.SceneView.RepaintAll();
#endif
    }







    private void DrawTestMesh()
    {
      if (
          !_testReady
          || _material == null
          || _indices == null
          || _indirectArgs == null
          || _activeDrawCount <= 0)
        return;

      Graphics.RenderPrimitivesIndexedIndirect(
          _renderParams,
          MeshTopology.Triangles,
          _indices,
          _indirectArgs,
          _activeDrawCount,
          0);
    }

    public void Update()
    {
      DrawTestMesh();
    }
  }
}
