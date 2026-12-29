using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.WorldGen
{
  [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
  public struct BurstSphericalNoiseClassificationJob : IJobParallelFor
  {
    public NativeArray<MinMaxValue> Results;

    public byte Resolution;

    [ReadOnly] public NativeList<Morton128> MortonCodes;

    public float3 Min;
    public float3 Max;
    public byte MaxDepth;

    public BurstSphericalNoiseConfig Config;
    [ReadOnly] public FloatingIslandField Islands;

    public float Safety;

    public void Execute(int mortonIndex)
    {
      Morton128 morton = MortonCodes[mortonIndex];
      byte depth = morton.GetDepth();

      int logicalNodeSize = 1 << (MaxDepth - depth);
      int maxOctreeSize = 1 << MaxDepth;
      float3 nodeSize = (Max - Min) * ((float)logicalNodeSize / maxOctreeSize);

      float3 localPos = morton.DecodeToCoord();
      float3 pos = Min + localPos * nodeSize;
      float3 posMax = pos + nodeSize;

      float3 closestPoint = math.clamp(float3.zero, pos, posMax);
      float3 farthestPoint = math.max(math.abs(pos), math.abs(posMax));
      float minDistSq = math.lengthsq(closestPoint);
      float maxDistSq = math.lengthsq(farthestPoint);

      float innerRadius = BurstSphericalNoiseGenerator.GetInnerRadius(Config);
      if (maxDistSq < innerRadius * innerRadius)
      {
        Results[mortonIndex] = new MinMaxValue() { Min = float.NegativeInfinity, Max = float.NegativeInfinity };
        return;
      }

      float outerRadius = BurstSphericalNoiseGenerator.GetOuterRadius(Config);
      if (minDistSq > outerRadius * outerRadius)
      {
        if (!NodeIntersectsIslands(pos, posMax, minDistSq, maxDistSq))
        {
          Results[mortonIndex] = new MinMaxValue() { Min = float.PositiveInfinity, Max = float.PositiveInfinity };
          return;
        }
      }

      int resolution = Resolution > 1 ? Resolution : 1;
      int sampleCount = resolution * resolution * resolution;
      float invStep = resolution > 1 ? 1f / (resolution - 1) : 0f;
      float3 step = nodeSize * invStep;

      float minVal = float.PositiveInfinity;
      float maxVal = float.NegativeInfinity;

      if (resolution == 1)
      {
        float3 worldPos = pos + nodeSize * 0.5f;
        float val = BurstSphericalNoiseGenerator.GenerateDensityAt(worldPos, Config, Islands);
        minVal = val;
        maxVal = val;
      }
      else
      {
        for (int index = 0; index < sampleCount; index++)
        {
          int x = index % resolution;
          int y = index / resolution % resolution;
          int z = index / (resolution * resolution);
          float3 worldPos = new float3(x, y, z) * step + pos;

          float val = BurstSphericalNoiseGenerator.GenerateDensityAt(worldPos, Config, Islands);
          if (val < minVal) minVal = val;
          if (val > maxVal) maxVal = val;
        }
      }

      float safety = resolution > 1 ? math.max(Safety, 0f) * nodeSize.x * invStep : 0f;

      Results[mortonIndex] = new MinMaxValue()
      {
        Min = minVal - safety,
        Max = maxVal + safety
      };
    }

    private readonly bool NodeIntersectsIslands(float3 nodeMin, float3 nodeMax, float minDistSq, float maxDistSq)
    {
      if (!Islands.IsCreated) return false;

      float minRadius = Islands.MinRadius;
      float maxRadius = Islands.MaxRadius;
      if (maxDistSq < minRadius * minRadius || minDistSq > maxRadius * maxRadius) return false;

      for (int i = 0; i < Islands.Islands.Length; i++)
      {
        FloatingIsland island = Islands.Islands[i];
        float3 center = island.Center;
        float3 closest = math.clamp(center, nodeMin, nodeMax);
        if (math.lengthsq(closest - center) < island.BoundRadius * island.BoundRadius)
          return true;
      }

      return false;
    }
  }

  public struct MinMaxValue
  {
    public float Min;
    public float Max;
  }
}
