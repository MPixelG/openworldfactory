using System.Collections.Generic;
using System.Linq;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration;
using _Project.World.Planet.Scripts.WorldGen;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  /// <summary>
  /// Manages asynchronous octree building with job scheduling.
  /// </summary>
  public class OctreeBuilder
  {
    private Octree _tree;
    private readonly ParallelBurstSamplerSettings _settings;

    private readonly Queue<NativeList<Morton128>> _pendingNodes;


    public OctreeBuilder(int3 min, int3 max, byte maxDepth, ParallelBurstSamplerSettings settings)
    {
      _settings = settings;
      _pendingNodes = new Queue<NativeList<Morton128>>();

      _tree = new Octree
      {
        Min = min,
        Max = max,
        MaxDepth = maxDepth,
        Nodes = new NativeList<OctreeNode>(Allocator.Persistent),
        IndexLookup = new NativeHashMap<Morton128, ulong>(1024, Allocator.Persistent)
      };
    }

    public void Build()
    {
      // the root node starts with its maximum lod (maxDepth - depth = maxDepth - 0). the lod stored in a node's morton code
      // is the highest lod the node can be rendered at; the actual lod used for rendering is decided by the lod selection
      // (see PlanetManager.UpdateLods) and stored separately in the chunk data store.
      BuildNode(new int3(0, 0, 0).EncodeToMorton(0, _tree.MaxDepth), new MinMaxValue() { Min = float.NegativeInfinity, Max = float.PositiveInfinity }, _tree.MaxDepth);
    }

    private void BuildNode(Morton128 mortonCode, MinMaxValue minMaxValue, byte maxDepth)
    {
      byte depth = mortonCode.GetDepth();

      // a node's maximum lod is derived from the depth of the tree: maxLod = maxDepth - depth. the lod stored in the morton code
      // is the maximum lod this node can be rendered at, so the child nodes get the parent's max lod minus one.
      byte nodeMaxLod = depth < maxDepth ? (byte)(maxDepth - depth) : (byte)0;

      OctreeNodeState state = minMaxValue.Max < BurstMeshGenerator.IsoLevel
          ? OctreeNodeState.Full
          : minMaxValue.Min > BurstMeshGenerator.IsoLevel
              ? OctreeNodeState.Empty
              : OctreeNodeState.Mixed;

      bool isValidNode = depth <= maxDepth && state == OctreeNodeState.Mixed;

      OctreeNode node = new()
      {
        MortonCode = mortonCode,
        State = state,
        ChildMask = isValidNode ? (byte)0xFF : (byte)0,
        MaxLod = nodeMaxLod
      };

      AddNode(node);
      if (!isValidNode) return;

      for (int i = 0; i < 8; i++)
      {
        Enqueue(mortonCode.AppendChild((byte)i, (byte)math.max(nodeMaxLod - 1, 0)));
      }
    }

    private const int MaxJobBatchSize = 16_000;
    private void Enqueue(Morton128 morton)
    {
      NativeList<Morton128>? currentBatch = _pendingNodes.Count == 0 ? null : _pendingNodes.Last();
      if (currentBatch == null || currentBatch.Value.Length >= MaxJobBatchSize)
      {
        NativeList<Morton128> newBatch = new(Allocator.Persistent)
        {
            morton
        };

        _pendingNodes.Enqueue(newBatch);
      }
      else currentBatch.Value.Add(morton);
    }


    private readonly List<RunningJob> _runningJobs = new();

    public void Update()
    {
      CompleteCompletedNodePresets();
      StartNewJobs();
    }

    public bool IsDone()
    {
      return _pendingNodes.Count == 0 &&
             _runningJobs.Count == 0;
    }

    public Octree? GetReadyTree()
    {
      if (!IsDone()) return null;
      return _tree;
    }

    private const int SampleResolution = 5;
    private const int MaxConcurrentJobs = JobsUtility.MaxJobThreadCount;

    private void StartNewJobs()
    {
      while (_runningJobs.Count < MaxConcurrentJobs &&
             _pendingNodes.Count > 0)
      {
        var mortons = _pendingNodes.Dequeue();

        var values = new NativeArray<MinMaxValue>(
            mortons.Length,
            Allocator.Persistent);

        var tmp = values;

        var job = _settings.CreateMinMaxSamplers(
            mortons,
            _tree.Min,
            _tree.Max,
            SampleResolution,
            _tree.MaxDepth,
            ref tmp);

        values = tmp;

        _runningJobs.Add(new RunningJob
        {
          Handle = job.Schedule(mortons.Length, 64),
          MinMaxValues = values,
          Mortons = mortons
        });
      }
    }

    private void CompleteCompletedNodePresets()
    {
      for (int i = _runningJobs.Count - 1; i >= 0; i--)
      {
        var job = _runningJobs[i];

        if (!job.Handle.IsCompleted)
          continue;

        job.Handle.Complete();

        for (int j = job.MinMaxValues.Length - 1; j >= 0; --j)
        {
          BuildNode(job.Mortons[j],
              job.MinMaxValues[j],
              _tree.MaxDepth);
        }

        job.MinMaxValues.Dispose();
        job.Mortons.Dispose();

        _runningJobs.RemoveAt(i);
      }
    }

    private void AddNode(OctreeNode node)
    {
      int index = _tree.Nodes.Length;
      _tree.Nodes.Add(node);
      // the lod is stored in the packed lookup value, so the key is the morton code without lod bits.
      // pack the node index into the lower bits and the maximum lod into the upper bits, so the lookup value holds both.
      Morton128 key = new(node.MortonCode.Low, node.MortonCode.High & Morton128.DataMaskHigh);
      _tree.IndexLookup[key] = Octree.PackLookupValue(index, node.MaxLod);
    }

    public void Dispose()
    {
      foreach (var job in _runningJobs)
      {
        job.Dispose();
      }

      while (_pendingNodes.Count > 0)
      {
        NativeList<Morton128> nodeList = _pendingNodes.Dequeue();
        nodeList.Dispose();
      }

      _tree.Dispose();
    }

    private struct RunningJob
    {
      public JobHandle Handle;
      public NativeArray<MinMaxValue> MinMaxValues;
      public NativeList<Morton128> Mortons;

      public void Dispose()
      {
        Handle.Complete();
        if (MinMaxValues.IsCreated) MinMaxValues.Dispose();
        if (Mortons.IsCreated) Mortons.Dispose();
      }
    }
  }
}
