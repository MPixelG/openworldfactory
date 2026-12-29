using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  public sealed class LodSelector
  {
    public struct Settings
    {
      public float TargetPixelError;

      public float Hysteresis;

      public float ChunkSize;

      public int MaxRenderDepth;

      public float MaxRenderDistance;

      public float FrustumMarginScale;

      public float MinDistance;

      public static Settings Default => new()
      {
        TargetPixelError = 7f,
        Hysteresis = 0.3f,
        ChunkSize = 32f,
        MaxRenderDepth = 0,
        MaxRenderDistance = 0f,
        FrustumMarginScale = 1.1f,
        MinDistance = 0.001f,
      };
    }

    public struct Context
    {
      public float3 CameraPosition;
      public Plane[] FrustumPlanes;

      public float ProjectionScale;

      public Settings Settings;
    }

    private readonly List<Morton128> _selected = new(256);

    private readonly HashSet<Morton128> _splitNodes = new();

    public void Reset()
    {
      _selected.Clear();
      _splitNodes.Clear();
    }

    public IReadOnlyList<Morton128> SelectedNodes => _selected;

    public static float ComputeProjectionScale(float viewportHeight, float verticalFovDegrees)
    {
      float halfFov = math.radians(verticalFovDegrees) * 0.5f;
      return viewportHeight / (2f * math.tan(halfFov));
    }

    public void Evaluate(in Octree octree, in Context context)
    {
      _selected.Clear();

      if (octree.Nodes.IsCreated && octree.Nodes.Length > 0)
      {
        Morton128 rootMorton = new int3(0, 0, 0).EncodeToMorton(0);
        if (TryGetNode(in octree, rootMorton, out OctreeNode rootNode))
        {
          float3 worldMin = octree.Min;
          float3 worldSize = octree.Max - octree.Min;
          EvaluateNode(in octree, rootMorton, rootNode, 0, worldMin, worldSize, in context);
        }
      }
    }

    private bool EvaluateNode(
        in Octree octree,
        Morton128 morton,
        OctreeNode node,
        int depth,
        float3 min,
        float3 size,
        in Context context)
    {
      if (node.State != OctreeNodeState.Mixed)
      {
        _splitNodes.Remove(morton);
        return false;
      }

      float3 halfExtents = size * 0.5f;
      float3 center = min + halfExtents;

      if (!IsInsideFrustum(center, halfExtents, context.FrustumPlanes, context.Settings.FrustumMarginScale))
      {
        _splitNodes.Remove(morton);
        return false;
      }

      float distanceSq = DistanceSqToBounds(context.CameraPosition, min, min + size);

      float maxRenderDistance = context.Settings.MaxRenderDistance;
      if (maxRenderDistance > 0f && distanceSq > maxRenderDistance * maxRenderDistance)
      {
        _splitNodes.Remove(morton);
        return false;
      }

      int maxDepth = octree.MaxDepth;
      if (context.Settings.MaxRenderDepth > 0)
        maxDepth = math.min(maxDepth, context.Settings.MaxRenderDepth);

      bool canSplit = depth < maxDepth && node.ChildMask != 0;

      float cells = math.max(1f, context.Settings.ChunkSize);
      float voxelWorldSize = size.x / cells;
      float distance = math.max(math.sqrt(distanceSq), context.Settings.MinDistance);
      float pixelError = voxelWorldSize / distance * context.ProjectionScale;

      bool wasSplit = _splitNodes.Contains(morton);
      float threshold = wasSplit
          ? context.Settings.TargetPixelError * context.Settings.Hysteresis
          : context.Settings.TargetPixelError;

      bool shouldSplit = canSplit && pixelError > threshold;

      if (!shouldSplit)
      {
        _splitNodes.Remove(morton);
        _selected.Add(morton);
        return true;
      }

      _splitNodes.Add(morton);

      bool anyChildSelected = false;
      float3 childSize = size * 0.5f;

      for (byte i = 0; i < 8; i++)
      {
        if ((node.ChildMask & (1 << i)) == 0) continue;

        Morton128 childMorton = morton.AppendChild(i);
        if (!TryGetNode(in octree, childMorton, out OctreeNode childNode)) continue;

        float3 childMin = min + new float3(
            (i & 1) != 0 ? childSize.x : 0f,
            (i & 2) != 0 ? childSize.y : 0f,
            (i & 4) != 0 ? childSize.z : 0f);

        if (EvaluateNode(in octree, childMorton, childNode, depth + 1, childMin, childSize, in context))
          anyChildSelected = true;
      }

      if (!anyChildSelected)
      {
        _splitNodes.Remove(morton);
        _selected.Add(morton);
        return true;
      }

      return true;
    }

    private static bool TryGetNode(in Octree octree, Morton128 morton, out OctreeNode node)
    {
      Morton128 key = new(morton.Low, morton.High);
      if (!octree.IndexLookup.TryGetValue(key, out int index) || (uint)index >= (uint)octree.Nodes.Length)
      {
        node = default;
        return false;
      }

      node = octree.Nodes[index];
      return true;
    }

    private static float DistanceSqToBounds(float3 point, float3 boundsMin, float3 boundsMax)
    {
      float3 closest = math.clamp(point, boundsMin, boundsMax);
      return math.lengthsq(point - closest);
    }

    private static bool IsInsideFrustum(float3 center, float3 halfExtents, Plane[] planes, float marginScale)
    {
      if (planes == null) return true;

      float3 extents = halfExtents * marginScale;

      for (int i = 0; i < planes.Length; i++)
      {
        Plane plane = planes[i];
        float nx = plane.normal.x;
        float ny = plane.normal.y;
        float nz = plane.normal.z;

        float projectedRadius =
            math.abs(nx) * extents.x +
            math.abs(ny) * extents.y +
            math.abs(nz) * extents.z;

        float planeDistance = nx * center.x + ny * center.y + nz * center.z + plane.distance;

        if (planeDistance < -projectedRadius) return false;
      }

      return true;
    }
  }
}
