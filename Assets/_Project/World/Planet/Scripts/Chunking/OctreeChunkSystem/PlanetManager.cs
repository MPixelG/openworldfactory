using System;
using System.Diagnostics;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Unity;
using JetBrains.Annotations;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem
{
  public class PlanetManager
  {
    private PlanetConfig _config;


    public Octree Octree { get; private set; }
    private readonly ChunkDataStore _chunkDataStore;

    private readonly ChunkGenerationPipeline _chunkGenerationPipeline;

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
      _octreeBuilder?.Dispose();
      _octreeBuilder = new OctreeBuilder(_config.origin, _config.origin + new int3(_config.size), maxDepth: 3, _config.samplerSettings);
      _octreeBuilderStopwatch.Reset();
      _octreeBuilderStopwatch.Start();
      _octreeBuilder.Build();
      OctreeReady = false;



      _chunkGenerationPipeline.UpdateMinMax(_config.origin, _config.origin + new int3(_config.size));
      _chunkGenerationPipeline.UpdateSamplerSettings(_config.samplerSettings);
      _chunkGenerationPipeline.UpdateChunkSize(_config.chunkSize);
      ClearChunks();
    }

    public void Update(Vector3 viewerPosition)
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

      foreach (OctreeNode octreeNode in Octree.Nodes)
      {
        //if (octreeNode.State != OctreeNodeState.Mixed) continue;
        _chunkGenerationPipeline.QueueGenerationAt(octreeNode.MortonCode);
      }
      // UpdateLods(viewerPosition);
    }

    //TODO: move to new LodManager.cs
    private void UpdateLods(Vector3 viewerPosition)
    {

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
      _chunkDataStore.SetChunkPayloadAt(chunkGeneration.MortonCode, chunkGeneration.Payload);

      ChunkChange change = new()
      {
        ChangeType = ChunkChangeType.Load,
        MortonCode = chunkGeneration.MortonCode,
        Payload = chunkGeneration.Payload
      };
      ChunkChange?.Invoke(change);

      // Morton128 morton = chunkGeneration.MortonCode;
      //
      // if (morton.GetDepth() == 0) return;
      //
      // Morton128 parent = morton.GetParent((byte)(morton.Lod - 1));
      // OctreeNode? n = Octree.GetNodeAtPositionAndLod(parent);
      //
      // if (n == null) return;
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
      //_selectedChunks.Clear();
    }

    public void Dispose()
    {
      Octree.Dispose();
      _octreeBuilder?.Dispose();
      _chunkDataStore.Dispose();
      _chunkGenerationPipeline.OnChunkGenerated -= OnChunkGenerated;
    }
  }
}
