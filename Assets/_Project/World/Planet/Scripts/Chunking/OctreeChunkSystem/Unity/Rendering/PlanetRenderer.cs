using System;
using System.Collections.Generic;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data;
using _Project.World.Planet.Scripts.MarchingCubes.Materials;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration;
using Unity.Mathematics;
using UnityEngine;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Unity.Rendering
{
  public class PlanetRenderer : MonoBehaviour
  {
    private PlanetManager _planetManager;

    [SerializeField] private Camera viewer;
    [SerializeField, Range(0, 20)] private ushort minDrawDepth;
    [SerializeField, Range(0, 20)] private ushort maxDrawDepth = 20;
    [SerializeField] private bool drawGizmosPoints = true;
    [SerializeField] private bool drawGizmosOutlines = true;
    [SerializeField] private bool drawMesh = true;
    [SerializeField, Min(16)] private int maxCachedChunks = 51200;
    [SerializeField, Min(32)] private int maxCachedMeshMegabytes = 5120;

    private const int DefaultMaxCachedChunks = 5120;
    private const int DefaultMaxCachedMeshMegabytes = 5120;

    private void Awake()
    {
      EnsureCacheSettings();
    }

    private void OnValidate()
    {
      EnsureCacheSettings();
    }

    private void EnsureCacheSettings()
    {
      if (maxCachedChunks < DefaultMaxCachedChunks) maxCachedChunks = DefaultMaxCachedChunks;
      if (maxCachedMeshMegabytes < DefaultMaxCachedMeshMegabytes) maxCachedMeshMegabytes = DefaultMaxCachedMeshMegabytes;
    }

    private MaterialDatabase _materialDatabase;


    private readonly Dictionary<Morton128, Mesh> _chunkMeshes = new();
    private readonly Dictionary<Morton128, long> _meshBytes = new();
    private readonly Dictionary<Morton128, long> _lastUsedFrame = new();
    private long _cachedMeshBytes;
    private readonly HashSet<Morton128> _visibleSet = new();
    private readonly HashSet<Morton128> _drawNodes = new();
    private readonly HashSet<Morton128> _fallbackAncestors = new();
    private readonly List<Morton128> _fallbackCandidates = new();
    private readonly List<Morton128> _heldAncestors = new();
    private readonly HashSet<Morton128> _lastDrawNodes = new();
    private readonly HashSet<Morton128> _emptyChunks = new();
    private readonly List<Morton128> _suppressedScratch = new();
    private readonly List<ChunkRequest> _requestScratch = new();
    private readonly HashSet<Morton128> _requestSeen = new();
    private readonly List<Morton128> _sortedRequests = new();

    private int _diagLastMissing;
    private int _diagEvictions;
    private int _diagNextLogFrame;

    private struct ChunkRequest
    {
      public Morton128 Morton;
      public float BoundsDistanceSq;
      public float CenterDistanceSq;
    }

    private static int CompareRequests(ChunkRequest a, ChunkRequest b)
    {
      int boundsCompare = a.BoundsDistanceSq.CompareTo(b.BoundsDistanceSq);
      if (boundsCompare != 0) return boundsCompare;
      return a.CenterDistanceSq.CompareTo(b.CenterDistanceSq);
    }

    private Vector3 _lastCheckedPos;
    private Quaternion _lastCheckedRotation;


    private readonly LodSelector _lodSelector = new();
    private readonly Plane[] _frustumPlanes = new Plane[6];
    private LodSelector.Settings _lodSettings = LodSelector.Settings.Default;
    private IReadOnlyList<Morton128> _visibleChunks;


    public void SetPlanetManager(PlanetManager planetManager)
    {
      if (_planetManager != null) _planetManager.ChunkChange -= OnChunkChange;


      _planetManager = planetManager;
      _lodSettings.ChunkSize = planetManager.ChunkSize;
      _lodSelector.Reset();
      _planetManager.ChunkChange += OnChunkChange;
    }

    public void SetMaterialDatabase(MaterialDatabase materialDatabase)
    {
      _materialDatabase = materialDatabase;
    }


    private void OnChunkChange(ChunkChange change)
    {
      switch (change.ChangeType)
      {
        case ChunkChangeType.Update:
        case ChunkChangeType.Load:
          {
            if (change.Payload is { } payload)
            {
              if (payload.MeshData.Vertices.Length == 0 || payload.MeshData.Triangles.Length == 0)
              {
                RemoveAndDestroyMesh(change.MortonCode);
                _emptyChunks.Add(change.MortonCode);
                break;
              }

              _emptyChunks.Remove(change.MortonCode);

              Mesh mesh = UnityMeshBuilder.Build(
                  payload.MeshData
              );

              long meshBytes =
                  payload.MeshData.Vertices.Length * 12L +
                  payload.MeshData.Normals.Length * 12L +
                  payload.MeshData.Triangles.Length * 12L;

              RemoveAndDestroyMesh(change.MortonCode);

              mesh.UploadMeshData(true);

              _chunkMeshes[change.MortonCode] = mesh;
              _meshBytes[change.MortonCode] = meshBytes;
              _cachedMeshBytes += meshBytes;
              _lastUsedFrame[change.MortonCode] = Time.frameCount;
            }
            else Debug.LogWarning($"Payload is null for MortonCode: {change.MortonCode}");

            break;
          }
        case ChunkChangeType.Unload:
          _emptyChunks.Remove(change.MortonCode);
          RemoveAndDestroyMesh(change.MortonCode);
          break;
        default:
          throw new ArgumentOutOfRangeException();
      }
    }

    private void RemoveAndDestroyMesh(Morton128 mortonCode)
    {
      if (!_chunkMeshes.Remove(mortonCode, out Mesh mesh))
      {
        if (_meshBytes.Remove(mortonCode, out long orphanedBytes))
          _cachedMeshBytes -= orphanedBytes;
        _lastUsedFrame.Remove(mortonCode);
        return;
      }

      if (_meshBytes.Remove(mortonCode, out long bytes))
        _cachedMeshBytes -= bytes;

      _lastUsedFrame.Remove(mortonCode);
      DestroyMesh(mesh);
    }

    private void RecalculateCachedMeshBytes()
    {
      if (_meshBytes.Count > 0)
      {
        _suppressedScratch.Clear();
        foreach (Morton128 morton in _meshBytes.Keys)
        {
          if (!_chunkMeshes.ContainsKey(morton))
            _suppressedScratch.Add(morton);
        }
        for (int i = 0; i < _suppressedScratch.Count; i++)
          _meshBytes.Remove(_suppressedScratch[i]);
      }

      long totalBytes = 0;
      foreach (KeyValuePair<Morton128, long> entry in _meshBytes)
        totalBytes += entry.Value;
      _cachedMeshBytes = totalBytes;
    }

    private static void DestroyMesh(Mesh mesh)
    {
      if (mesh == null) return;

      if (Application.isPlaying) Destroy(mesh);
      else DestroyImmediate(mesh);
    }

    private void Update()
    {
      if (_planetManager == null) Debug.LogWarning("Planet Manager is null");
      if (viewer == null) Debug.LogWarning("Viewer is null");
      if (_planetManager == null || viewer == null) return;


      _planetManager.Update();


      bool needsToRecheck = viewer.transform.position != _lastCheckedPos || (viewer.transform.rotation != _lastCheckedRotation);

      if (needsToRecheck || _visibleChunks == null || _lastCheckedPos == null)
      {

        GeometryUtility.CalculateFrustumPlanes(viewer, _frustumPlanes);

        var context = new LodSelector.Context
        {
          CameraPosition = viewer.transform.position,
          FrustumPlanes = _frustumPlanes,
          ProjectionScale = LodSelector.ComputeProjectionScale(
              viewer.pixelHeight,
              viewer.fieldOfView),
          Settings = _lodSettings,
        };

        _lodSelector.Evaluate(_planetManager.Octree, context);

        _visibleChunks = _lodSelector.SelectedNodes;
        _lastCheckedPos = new Vector3(viewer.transform.position.x, viewer.transform.position.y, viewer.transform.position.z);

        UpdateChunkRequestsAndEviction();
      }


      if (drawMesh)
      {
        DrawChunksFromLods();
      }

    }

    private void BuildDrawNodes()
    {
      _drawNodes.Clear();
      _fallbackAncestors.Clear();
      _fallbackCandidates.Clear();
      _heldAncestors.Clear();

      for (int i = 0; i < _visibleChunks.Count; i++)
      {
        Morton128 desired = _visibleChunks[i];

        if (_chunkMeshes.ContainsKey(desired))
        {
          _drawNodes.Add(desired);
          continue;
        }

        if (_emptyChunks.Contains(desired))
          continue;

        bool hasCachedDescendant = false;
        foreach (Morton128 cached in _chunkMeshes.Keys)
        {
          if (!IsDescendantOf(cached, desired)) continue;

          bool hasCachedAncestorBelowDesired = false;
          Morton128 parent = cached;
          while (parent.GetDepth() > desired.GetDepth())
          {
            parent = parent.GetParent();
            if (parent.Equals(desired)) break;
            if (_chunkMeshes.ContainsKey(parent))
            {
              hasCachedAncestorBelowDesired = true;
              break;
            }
          }

          if (!hasCachedAncestorBelowDesired)
          {
            _drawNodes.Add(cached);
            hasCachedDescendant = true;
          }
        }

        if (hasCachedDescendant) continue;

        Morton128 ancestor = desired;
        while (ancestor.GetDepth() > 0)
        {
          ancestor = ancestor.GetParent();
          if (_chunkMeshes.ContainsKey(ancestor))
          {
            _fallbackCandidates.Add(ancestor);
            break;
          }
        }
      }

      for (int i = 0; i < _fallbackCandidates.Count; i++)
      {
        Morton128 ancestor = _fallbackCandidates[i];
        while (true)
        {
          if (_lastDrawNodes.Contains(ancestor) && _chunkMeshes.ContainsKey(ancestor))
          {
            if (!_heldAncestors.Contains(ancestor))
              _heldAncestors.Add(ancestor);
            break;
          }

          if (ancestor.GetDepth() == 0) break;
          ancestor = ancestor.GetParent();
        }
      }

      for (int i = 0; i < _heldAncestors.Count; i++)
      {
        Morton128 held = _heldAncestors[i];

        _suppressedScratch.Clear();
        foreach (Morton128 node in _drawNodes)
        {
          if (IsDescendantOf(node, held))
            _suppressedScratch.Add(node);
        }

        for (int j = 0; j < _suppressedScratch.Count; j++)
          _drawNodes.Remove(_suppressedScratch[j]);

        _fallbackAncestors.Add(held);
        _drawNodes.Add(held);
      }

      _fallbackCandidates.Sort(CompareFallbackDepthDescending);
      for (int i = 0; i < _fallbackCandidates.Count; i++)
      {
        Morton128 candidate = _fallbackCandidates[i];
        if (_fallbackAncestors.Contains(candidate)) continue;

        bool coveredByHeld = false;
        for (int j = 0; j < _heldAncestors.Count; j++)
        {
          Morton128 held = _heldAncestors[j];
          if (candidate.Equals(held) || IsDescendantOf(candidate, held))
          {
            coveredByHeld = true;
            break;
          }
        }
        if (coveredByHeld) continue;

        bool hasDrawnDetail = false;
        foreach (Morton128 node in _drawNodes)
        {
          if (!IsDescendantOf(node, candidate)) continue;
          hasDrawnDetail = true;
          break;
        }

        if (hasDrawnDetail) continue;

        _fallbackAncestors.Add(candidate);
        _drawNodes.Add(candidate);
      }

      _lastDrawNodes.Clear();
      _lastDrawNodes.UnionWith(_drawNodes);
    }

    private static int CompareFallbackDepthDescending(Morton128 a, Morton128 b)
    {
      return b.GetDepth().CompareTo(a.GetDepth());
    }

    private static bool IsDescendantOf(Morton128 node, Morton128 ancestor)
    {
      int nodeDepth = node.GetDepth();
      int ancestorDepth = ancestor.GetDepth();
      if (nodeDepth <= ancestorDepth) return false;

      Morton128 current = node;
      while (current.GetDepth() > ancestorDepth)
        current = current.GetParent();

      return current.Equals(ancestor);
    }

    private void UpdateChunkRequestsAndEviction()
    {
      BuildDrawNodes();

      _visibleSet.Clear();
      for (int i = 0; i < _visibleChunks.Count; i++)
      {
        Morton128 morton = _visibleChunks[i];
        if (_chunkMeshes.ContainsKey(morton))
          _visibleSet.Add(morton);
      }

      foreach (Morton128 morton in _drawNodes)
        _visibleSet.Add(morton);

      foreach (Morton128 morton in _visibleSet)
        _lastUsedFrame[morton] = Time.frameCount;

      _requestScratch.Clear();
      _requestSeen.Clear();
      float3 cameraPos = viewer.transform.position;

      if (_planetManager.OctreeReady)
      {
        Octree octree = _planetManager.Octree;
        int maxDepth = octree.MaxDepth;
        int maxOctreeSize = 1 << maxDepth;
        float3 min = octree.Min;
        float3 max = octree.Max;
        float3 octreeSize = max - min;

        for (int i = 0; i < _visibleChunks.Count; i++)
        {
          Morton128 morton = _visibleChunks[i];
          if (!_chunkMeshes.ContainsKey(morton) && !_emptyChunks.Contains(morton))
          {
            AddChunkRequest(
                morton, cameraPos, maxDepth, maxOctreeSize, min, octreeSize);
          }

          if (morton.GetDepth() == 0) continue;

          Morton128 parentMorton = morton.GetParent();
          for (byte childIndex = 0; childIndex < 8; childIndex++)
          {
            Morton128 sibling = parentMorton.AppendChild(childIndex);
            if (sibling.Equals(morton)) continue;
            if (_chunkMeshes.ContainsKey(sibling)) continue;
            if (_emptyChunks.Contains(sibling)) continue;

            OctreeNode? siblingNode = octree.GetNodeAtPosition(sibling);
            if (siblingNode is not { State: OctreeNodeState.Mixed }) continue;

            AddChunkRequest(
                sibling, cameraPos, maxDepth, maxOctreeSize, min, octreeSize);
          }
        }
      }

      _requestScratch.Sort(CompareRequests);

      _sortedRequests.Clear();
      for (int i = 0; i < _requestScratch.Count; i++)
        _sortedRequests.Add(_requestScratch[i].Morton);

      int visibleCount = _visibleChunks.Count;
      int cachedVisibleCount = 0;
      for (int i = 0; i < _visibleChunks.Count; i++)
      {
        if (_chunkMeshes.ContainsKey(_visibleChunks[i]))
          cachedVisibleCount++;
      }

      int missingCount = _requestScratch.Count;
      int drawCount = _drawNodes.Count;

      bool becameFullyCached = missingCount == 0 && _diagLastMissing > 0;
      _diagLastMissing = missingCount;

      if (Time.frameCount >= _diagNextLogFrame || becameFullyCached)
      {
        _diagNextLogFrame = Time.frameCount + 60;

        Vector3 camPos = viewer.transform.position;
      }

      _planetManager.SetChunkRequests(_sortedRequests);
      TrimMeshCache();
    }

    private void AddChunkRequest(
        Morton128 morton,
        float3 cameraPos,
        int maxDepth,
        int maxOctreeSize,
        float3 min,
        float3 octreeSize)
    {
      if (!_requestSeen.Add(morton)) return;

      byte depth = morton.GetDepth();
      int logicalNodeSize = 1 << (maxDepth - depth);
      float3 nodeSize = octreeSize * ((float)logicalNodeSize / maxOctreeSize);

      float3 localPos = morton.DecodeToCoord();
      float3 nodeMin = min + localPos * nodeSize;
      float3 nodeMax = nodeMin + nodeSize;

      float3 closest = math.clamp(cameraPos, nodeMin, nodeMax);
      float boundsDistanceSq = math.lengthsq(cameraPos - closest);

      float3 center = nodeMin + nodeSize * 0.5f;
      float centerDistanceSq = math.lengthsq(center - cameraPos);

      _requestScratch.Add(new ChunkRequest
      {
        Morton = morton,
        BoundsDistanceSq = boundsDistanceSq,
        CenterDistanceSq = centerDistanceSq
      });
    }

    private void TrimMeshCache()
    {
      RecalculateCachedMeshBytes();

      int maxChunks = maxCachedChunks >= DefaultMaxCachedChunks ? maxCachedChunks : DefaultMaxCachedChunks;
      long maxBytes = (maxCachedMeshMegabytes >= DefaultMaxCachedMeshMegabytes ? maxCachedMeshMegabytes : DefaultMaxCachedMeshMegabytes) * 1024L * 1024L;

      while (_chunkMeshes.Count > maxChunks || _cachedMeshBytes > maxBytes)
      {
        Morton128 oldestMorton = default;
        long oldestFrame = long.MaxValue;
        bool found = false;

        foreach (Morton128 morton in _chunkMeshes.Keys)
        {
          if (_visibleSet.Contains(morton)) continue;

          long frame = _lastUsedFrame.TryGetValue(morton, out long lastUsed) ? lastUsed : long.MinValue;
          if (found && frame >= oldestFrame) continue;

          found = true;
          oldestFrame = frame;
          oldestMorton = morton;
        }

        if (!found) break;

        if (_diagEvictions < 20)
        {
          Debug.Log($"[PlanetRenderer] EVICT chunk cache: chunks={_chunkMeshes.Count}/{maxChunks} bytes={_cachedMeshBytes}/{maxBytes} frame={oldestFrame} currentFrame={Time.frameCount}");
        }
        _diagEvictions++;

        _planetManager.UnloadChunk(oldestMorton);
        RemoveAndDestroyMesh(oldestMorton);
      }
    }

    private void DrawChunksFromLods()
    {
      int maxDepth = _planetManager.Octree.MaxDepth;
      float3 min = _planetManager.Octree.Min;
      float3 max = _planetManager.Octree.Max;

      uint drawCalls = 0;

      int maxOctreeSize = 1 << maxDepth;

      foreach (Morton128 chunkMeshesCoord in _drawNodes)
      {
        byte depth = chunkMeshesCoord.GetDepth();
        if (!_chunkMeshes.TryGetValue(chunkMeshesCoord, out Mesh mesh)) continue;

        int logicalNodeSize = 1 << (maxDepth - depth);
        float3 nodeSize = (max - min) * ((float)logicalNodeSize / maxOctreeSize);

        float3 localPos = chunkMeshesCoord.DecodeToCoord();
        float3 worldPos = min + localPos * nodeSize;

        int submeshCount = mesh.subMeshCount;
        for (int submeshIndex = 0; submeshIndex < submeshCount; submeshIndex++)
        {
          Material material = _materialDatabase.GetMaterial((VoxelMaterial)submeshIndex);
          if (material == null)
          {
            continue;
          }
          Bounds chunkBounds = new(
              (Vector3)(worldPos + nodeSize * 0.5f),
              (Vector3)nodeSize
          );

          var renderParams = new RenderParams(material)
          {
            worldBounds = chunkBounds
          };





          Graphics.RenderMesh(
              renderParams,
              mesh,
              submeshIndex,
              Matrix4x4.Translate(new Vector3(worldPos.x, worldPos.y, worldPos.z))
          );
          drawCalls++;
        }
      }

      Debug.Log($"Draw Calls: {drawCalls}");
    }

    private void OnDrawGizmos()
    {
      if (_planetManager == null || (!drawGizmosPoints && !drawGizmosOutlines))
        return;

      int maxDepth = _planetManager.Octree.MaxDepth;
      float3 min = _planetManager.Octree.Min;
      float3 max = _planetManager.Octree.Max;

      int maxOctreeSize = 1 << maxDepth;

      foreach (Morton128 chunkMeshesCoord in _chunkMeshes.Keys)
      {
        byte depth = chunkMeshesCoord.GetDepth();
        if (depth < minDrawDepth || depth > maxDrawDepth) continue;

        int logicalNodeSize = 1 << (maxDepth - depth);
        float3 nodeSize = (max - min) * ((float)logicalNodeSize / maxOctreeSize);

        float3 localPos = chunkMeshesCoord.DecodeToCoord();
        float3 worldPos = min + localPos * nodeSize;

        if (drawGizmosPoints)
        {
          OctreeNode? node = _planetManager.Octree.GetNodeAtPosition(chunkMeshesCoord);
          if (node == null) continue;
          OctreeNodeState state = node.Value.State;
          Color gizmosColor = state switch
          {
            OctreeNodeState.Empty => Color.red,
            OctreeNodeState.Full => Color.green,
            OctreeNodeState.Mixed => Color.yellow,
            OctreeNodeState.Unknown => Color.blue,
            _ => throw new ArgumentOutOfRangeException()
          };
          Gizmos.color = gizmosColor;
          Gizmos.DrawSphere(worldPos, 1);
        }

        if (drawGizmosOutlines)
        {
          Gizmos.DrawWireCube(worldPos + new float3(nodeSize / 2f), new float3(nodeSize));
        }
      }
    }

    private void OnDestroy()
    {
      if (_planetManager != null)
      {
        _planetManager.ChunkChange -= OnChunkChange;
        _planetManager.Dispose();
        _planetManager = null;
      }

      foreach (Mesh mesh in _chunkMeshes.Values)
        DestroyMesh(mesh);
      _chunkMeshes.Clear();
      _meshBytes.Clear();
      _lastUsedFrame.Clear();
      _lastDrawNodes.Clear();
      _emptyChunks.Clear();
      _cachedMeshBytes = 0;
    }
  }
}
