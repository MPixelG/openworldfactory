using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.WorldGen
{
  public static class WorldGenNoise
  {
    public static float Fbm(float3 pos, int octaves, float persistence)
    {
      if (octaves <= 0) return 0f;

      float total = 0f;
      float amplitude = 1f;
      float norm = 0f;
      float3 p = pos;

      for (int i = 0; i < octaves; i++)
      {
        total += noise.snoise(p) * amplitude;
        norm += amplitude;
        amplitude *= persistence;
        p = p * 2.02f + new float3(17.31f, 13.77f, 23.19f);
      }

      return norm > 0f ? total / norm : 0f;
    }

    public static float RidgedFbm(float3 pos, int octaves, float persistence, float sharpness)
    {
      if (octaves <= 0) return 0f;

      sharpness = math.clamp(sharpness, 0.25f, 8f);

      float total = 0f;
      float amplitude = 1f;
      float norm = 0f;
      float weight = 1f;
      float3 p = pos;

      for (int i = 0; i < octaves; i++)
      {
        float n = 1f - math.abs(noise.snoise(p));
        n = math.pow(math.max(n, 0f), sharpness);
        n *= weight;
        weight = math.saturate(n * 1.8f);

        total += n * amplitude;
        norm += amplitude;
        amplitude *= persistence;
        p = p * 2.03f + new float3(11.73f, 29.41f, 7.13f);
      }

      return norm > 0f ? total / norm : 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Terrace(float x, int steps, float sharpness, float phase)
    {
      if (steps <= 0) return x;

      sharpness = math.clamp(sharpness, 0.005f, 0.49f);
      float s = x * steps + phase;
      float f = math.floor(s);
      float r = s - f;
      r = math.smoothstep(0.5f - sharpness, 0.5f + sharpness, r);
      return (f + r - phase) / steps;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmoothStep(float edge0, float edge1, float x)
    {
      return math.smoothstep(edge0, edge1, x);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint NextUInt(ref uint state)
    {
      state ^= state << 13;
      state ^= state >> 17;
      state ^= state << 5;
      return state;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float NextFloat01(ref uint state)
    {
      return (NextUInt(ref state) & 0x00FFFFFFu) * (1f / 16777216f);
    }
  }
}
