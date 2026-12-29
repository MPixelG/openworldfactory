using System;
using System.Collections.Generic;
using System.Diagnostics;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Unity;
using JetBrains.Annotations;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem
{
  public class PlanetManager
  {
    private PlanetConfig _config;


    public Octree Octree { get; private set; }
    public byte ChunkSize => _config.chunkSize;
    private readonly ChunkDataStore _chunkDataStore;

    private readonly ChunkGenerationPipeline _chunkGenerationPipeline;
    private readonly List<Morton128> _chunkRequestScratch = new();

    public event Action<ChunkChange> ChunkChange;

    public PlanetManager(PlanetConfig config)
    {
      _config = config;
      _chunkDataStore = new ChunkDataStore();
      _chunkGenerationPipeline = new ChunkGenerationPipeline();
      _chunkGenerationPipeline.OnChunkGenerated += OnChunkGenerated;
    }

    [CanBeNull] private OctreeBuilder _octreeBuilder;
    public bool OctreeReady;
    private readonly Stopwatch _octreeBuilderStopwatch = new();
    public void RebuildOctree()
    {
      OctreeReady = false;
      Octree = default;

      _chunkGenerationPipeline.Reset();
      ClearChunks();

      _octreeBuilder?.Dispose();
      _octreeBuilder = new OctreeBuilder(_config.origin, _config.origin + new int3(_config.size), maxDepth: 8, _config.samplerSettings);
      _octreeBuilderStopwatch.Reset();
      _octreeBuilderStopwatch.Start();
      _octreeBuilder.Build();

      _chunkGenerationPipeline.UpdateMinMax(_config.origin, _config.origin + new int3(_config.size));
      _chunkGenerationPipeline.UpdateSamplerSettings(_config.samplerSettings);
      _chunkGenerationPipeline.UpdateChunkSize(_config.chunkSize);
    }

    public void Update()
    {
      _chunkGenerationPipeline.Update();
      if (!_octreeBuilder?.IsDone() ?? false) _octreeBuilder.Update();
      if ((!_octreeBuilder?.IsDone() ?? true) || OctreeReady) return;

      Octree? tree = _octreeBuilder.GetReadyTree();
      _octreeBuilderStopwatch.Stop();
      Debug.Assert(tree != null, "Octree is null!");

      Octree = tree.Value;
      _chunkGenerationPipeline.UpdateMaxDepth(Octree.MaxDepth);

      OctreeReady = true;
      Debug.Log("OCTREE READY, node count: " + Octree.Nodes.Length + ", Time elapsed: " + _octreeBuilderStopwatch.ElapsedMilliseconds + "ms");
    }
    public void SetChunkRequests(IReadOnlyList<Morton128> mortonCodes)
    {
      _chunkRequestScratch.Clear();

      if (OctreeReady)
      {
        for (int i = 0; i < mortonCodes.Count; i++)
        {
          Morton128 mortonCode = mortonCodes[i];
          if (_chunkDataStore.HasChunk(mortonCode)) continue;
          if (_chunkGenerationPipeline.IsActive(mortonCode)) continue;
          _chunkRequestScratch.Add(mortonCode);
        }
      }

      _chunkGenerationPipeline.SetQueue(_chunkRequestScratch);
    }

    public bool UnloadChunk(Morton128 mortonCode)
    {
      if (!_chunkDataStore.RemoveChunk(mortonCode)) return false;

      ChunkChange change = new()
      {
        ChangeType = ChunkChangeType.Unload,
        MortonCode = mortonCode,
        Payload = null
      };
      ChunkChange?.Invoke(change);
      return true;
    }


    public void UpdateConfig(PlanetConfig config)
    {
      _config = config;
      _chunkGenerationPipeline.UpdateMinMax(config.origin, config.origin + new int3(_config.size));
      _chunkGenerationPipeline.UpdateSamplerSettings(config.samplerSettings);
      _chunkGenerationPipeline.UpdateChunkSize(config.chunkSize);
    }

    private void OnChunkGenerated(ChunkGeneration chunkGeneration)
    {
      _chunkDataStore.SetChunkLoaded(chunkGeneration.MortonCode);

      ChunkChange change = new()
      {
        ChangeType = ChunkChangeType.Load,
        MortonCode = chunkGeneration.MortonCode,
        Payload = chunkGeneration.Payload
      };
      ChunkChange?.Invoke(change);

      chunkGeneration.Payload.Dispose();
    }

    private void ClearChunks()
    {
      foreach (Morton128 mortonCode in _chunkDataStore.GetMortonCodes())
      {
        ChunkChange change = new()
        {
          ChangeType = ChunkChangeType.Unload,
          MortonCode = mortonCode,
          Payload = null
        };
        ChunkChange?.Invoke(change);
      }
      _chunkDataStore.Clear();
    }

    public void Dispose()
    {
      _chunkGenerationPipeline.OnChunkGenerated -= OnChunkGenerated;
      _chunkGenerationPipeline.Reset();
      ClearChunks();
      _chunkDataStore.Dispose();

      Octree = default;
      _octreeBuilder?.Dispose();
      _octreeBuilder = null;
      OctreeReady = false;
    }
  }
}
