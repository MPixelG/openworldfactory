using Unity.Collections;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.WorldGen
{
  public struct FloatingIsland
  {
    public float3 Center;
    public float3 Up;

    public float Radius;

    public float TopHeight;

    public float BottomDepth;

    public float BoundRadius;

    public float3 NoiseOffset;
    public float Variation;

    public int Theme;
  }

  public struct FloatingIslandField
  {
    [ReadOnly] public NativeArray<FloatingIsland> Islands;

    public float MinRadius;

    public float MaxRadius;

    public bool IsCreated => Islands.IsCreated && Islands.Length > 0;

    public FloatingIslandField(NativeArray<FloatingIsland> islands, float minRadius, float maxRadius)
    {
      Islands = islands;
      MinRadius = minRadius;
      MaxRadius = maxRadius;
    }
  }

  public static class FloatingIslandGenerator
  {
    public const float MaxIslandReach = 1.45f;

    public static FloatingIslandField Create(in BurstSphericalNoiseConfig config, Allocator allocator)
    {
      int count = math.max(config.FloatingIslandCount, 0);
      if (count == 0 || config.Radius <= 0f) return default;

      NativeArray<FloatingIsland> islands = new(count, allocator, NativeArrayOptions.UninitializedMemory);

      float radius = config.Radius;
      float terrainMaxRadius = radius * (1f + SphericalNoiseConstants.MaxShape * config.TerrainHeight);
      float minIslandRadius = math.min(config.FloatingIslandMinRadius, config.FloatingIslandMaxRadius);
      float maxIslandRadius = math.max(config.FloatingIslandMinRadius, config.FloatingIslandMaxRadius);
      float minAltitude = math.min(config.FloatingIslandMinAltitude, config.FloatingIslandMaxAltitude);
      float maxAltitude = math.max(config.FloatingIslandMinAltitude, config.FloatingIslandMaxAltitude);

      uint state = (uint)config.FloatingIslandSeed * 747796405u + 2891336453u + 1u;
      if (state == 0) state = 0x9E3779B9u;

      float minRadiusBound = float.PositiveInfinity;
      float maxRadiusBound = float.NegativeInfinity;

      for (int i = 0; i < count; i++)
      {
        float r1 = WorldGenNoise.NextFloat01(ref state);
        float r2 = WorldGenNoise.NextFloat01(ref state);
        float r3 = WorldGenNoise.NextFloat01(ref state);
        float r4 = WorldGenNoise.NextFloat01(ref state);
        float r5 = WorldGenNoise.NextFloat01(ref state);
        float r6 = WorldGenNoise.NextFloat01(ref state);
        float r7 = WorldGenNoise.NextFloat01(ref state);
        float r8 = WorldGenNoise.NextFloat01(ref state);

        float z = 1f - 2f * (i + 0.5f + (r1 - 0.5f) * 0.6f) / count;
        z = math.clamp(z, -0.92f, 0.92f);
        float phi = i * 2.39996323f + r2 * 1.7f;
        float radial = math.sqrt(math.max(0f, 1f - z * z));
        float3 direction = new(radial * math.cos(phi), z, radial * math.sin(phi));

        int sizeClass = i % 3;
        float sizeBias = sizeClass == 0 ? 1.0f : sizeClass == 1 ? 0.82f : 0.66f;
        float islandRadius = radius * math.lerp(minIslandRadius, maxIslandRadius, r3) * sizeBias;

        float topHeight = islandRadius * math.lerp(0.20f, 0.34f, r4);
        float bottomDepth = islandRadius * math.lerp(0.85f, 1.25f, r5);

        float verticalReach = math.max(topHeight * 1.30f, bottomDepth * 1.30f);
        float boundRadius = math.sqrt(islandRadius * islandRadius * 1.35f * 1.35f + verticalReach * verticalReach) + 0.5f;

        float altitude = radius * math.lerp(minAltitude, maxAltitude, r6);
        float centerRadius = radius + altitude;
        float minimumCenterRadius = terrainMaxRadius + bottomDepth * 1.32f + 1.5f;
        centerRadius = math.max(centerRadius, minimumCenterRadius);

        int themeOffset = (int)((uint)config.FloatingIslandSeed % 5u);
        int theme = (i * 2 + themeOffset) % 5;

        islands[i] = new FloatingIsland
        {
          Center = direction * centerRadius,
          Up = direction,
          Radius = islandRadius,
          TopHeight = topHeight,
          BottomDepth = bottomDepth,
          BoundRadius = boundRadius,
          NoiseOffset = new float3(r7 * 41.3f, r8 * 41.3f, (r7 + r8) * 23.9f) + new float3(i * 13.7f),
          Variation = r7 * 6.2831853f,
          Theme = theme,
        };

        minRadiusBound = math.min(minRadiusBound, centerRadius - boundRadius);
        maxRadiusBound = math.max(maxRadiusBound, centerRadius + boundRadius);
      }

      return new FloatingIslandField(islands, minRadiusBound, maxRadiusBound);
    }

    public static void Dispose(ref FloatingIslandField field)
    {
      if (field.Islands.IsCreated)
      {
        field.Islands.Dispose();
      }

      field = default;
    }
  }
}
