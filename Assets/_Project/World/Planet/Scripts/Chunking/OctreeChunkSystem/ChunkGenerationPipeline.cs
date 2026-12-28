using System;
using System.Collections.Generic;
using System.Diagnostics;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data;
using _Project.World.Planet.Scripts.MarchingCubes.DensitySampling;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration.Core;
using _Project.World.Planet.Scripts.WorldGen;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem
{

  public class ChunkGenerationPipeline
  {
    private struct ActiveJob
    {
      public Morton128 MortonCode;
      public JobHandle Handle;
      public ChunkPayload Payload;
      public NativeHashMap<VertexKey, int> VertexMap;
      public Stopwatch Stopwatch;
    }

    readonly List<ActiveJob> _activeJobs = new();
    private readonly List<ChunkGeneration> _completedScratch = new();

    private readonly Queue<Morton128> _generationQueue = new();
    private readonly HashSet<Morton128> _queued = new();
    private readonly HashSet<Morton128> _activeCodes = new();

    private ParallelBurstSamplerSettings _settings;
    private byte _maxDepth;
    private int3 _min;
    private int3 _max;
    private byte _chunkSize;

    public event Action<ChunkGeneration> OnChunkGenerated;


    public void UpdateSamplerSettings(ParallelBurstSamplerSettings settings)
    {
      _settings = settings;
    }

    public void UpdateMaxDepth(byte maxDepth)
    {
      _maxDepth = maxDepth;
    }

    public void UpdateMinMax(int3 min, int3 max)
    {
      _min = min;
      _max = max;
    }

    public void UpdateChunkSize(byte chunkSize)
    {
      _chunkSize = chunkSize;
    }

    public void Update()
    {
      ProcessNextInQueue();
      UpdateFinishedJobs();
    }

    public void Reset()
    {
      _generationQueue.Clear();
      _queued.Clear();
      _activeCodes.Clear();
      _completedScratch.Clear();
      foreach (var job in _activeJobs)
      {
        job.Handle.Complete();
        job.Payload.Dispose();
        job.VertexMap.Dispose();
      }

      _activeJobs.Clear();
    }

    public bool IsActive(Morton128 mortonCode)
    {
      return _activeCodes.Contains(mortonCode);
    }

    public void SetQueue(IReadOnlyList<Morton128> mortonCodes)
    {
      _generationQueue.Clear();
      _queued.Clear();

      for (int i = 0; i < mortonCodes.Count; i++)
      {
        Morton128 mortonCode = mortonCodes[i];
        if (_activeCodes.Contains(mortonCode)) continue;
        if (!_queued.Add(mortonCode)) continue;
        _generationQueue.Enqueue(mortonCode);
      }
    }

    public void QueueGenerationAt(Morton128 mortonCode)
    {
      if (_activeCodes.Contains(mortonCode)) return;
      if (!_queued.Add(mortonCode)) return;
      _generationQueue.Enqueue(mortonCode);
    }

    private const int MaxConcurrentGenerationJobs = 8;
    private void ProcessNextInQueue()
    {
      while (_generationQueue.Count > 0 && _activeJobs.Count < MaxConcurrentGenerationJobs)
      {
        Morton128 mortonCode = _generationQueue.Dequeue();
        _queued.Remove(mortonCode);
        _activeCodes.Add(mortonCode);

        int logicalNodeSize = 1 << (_maxDepth - mortonCode.GetDepth());
        int maxOctreeSize = 1 << _maxDepth;
        float worldNodeSize = (float)logicalNodeSize / maxOctreeSize * (_max.x - _min.x);

        byte voxelResolution = (byte)(_chunkSize + 1f); // +1 for the extra voxel needed for marching cubes

        JobHandle densityJobHandle = DensityFieldBuilder.ScheduleExactBurstDensityFieldDataBuildInTree(
            _settings,
            mortonCode,
            worldNodeSize,
            _min,
            voxelResolution,
            out FieldData densityField
        );


        float cellSize = worldNodeSize / _chunkSize;

        JobHandle meshGenerationJobHandle = BurstMeshGenerator.ScheduleGenerateMarchingCubesMesh(
            densityJobHandle, densityField,
            cellSize,
            out NativeList<Triangle> triangles, out NativeList<float3> vertices, out NativeList<float3> normals, out NativeHashMap<VertexKey, int> vertexMap);

        ChunkPayload payload = new()
        {
          Field = densityField,
          MeshData = new MeshData(vertices, normals, triangles)
        };

        Stopwatch stopwatch = new();
        stopwatch.Start();

        _activeJobs.Add(new ActiveJob() { Handle = meshGenerationJobHandle, Stopwatch = stopwatch, MortonCode = mortonCode, VertexMap = vertexMap, Payload = payload });
      }
    }


    private void UpdateFinishedJobs()
    {
      _completedScratch.Clear();

      for (int i = _activeJobs.Count - 1; i >= 0; i--)
      {
        ActiveJob job = _activeJobs[i];

        if (!job.Handle.IsCompleted)
          continue;

        job.Handle.Complete();
        job.Stopwatch.Stop();

        if (job.Payload.Field.Fields.IsCreated)
        {
          job.Payload.Field.Fields.Dispose();
          job.Payload.Field.Fields = default;
          job.Payload.Field.Size = 0;
        }

        job.VertexMap.Dispose();
        _activeCodes.Remove(job.MortonCode);

        _completedScratch.Add(new ChunkGeneration
        {
          MortonCode = job.MortonCode,
          Payload = job.Payload
        });

        RemoveAtSwapBack(_activeJobs, i);
      }

      for (int i = 0; i < _completedScratch.Count; i++)
        OnChunkGenerated?.Invoke(_completedScratch[i]);
    }


    private static void RemoveAtSwapBack<T>(List<T> list, int index)
    {
      int lastIndex = list.Count - 1;
      list[index] = list[lastIndex];
      list.RemoveAt(lastIndex);
    }
  }


  public struct ChunkGeneration
  {
    public ChunkPayload Payload;
    public Morton128 MortonCode;
  }
}
