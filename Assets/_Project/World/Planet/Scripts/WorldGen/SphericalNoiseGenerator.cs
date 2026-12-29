using System.Runtime.CompilerServices;
using _Project.World.Planet.Scripts.MarchingCubes.Materials;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.WorldGen
{
  public static class SphericalNoiseConstants
  {
    public const float IsoLevel = 0.5f;

    public const float MaxShape = 0.85f;

    public const float MinShape = 0.32f;
  }

  public struct TerrainInfo
  {
    public float Elevation;

    public float LandMask;

    public float MountainMask;

    public float Region;

    public float Detail;
  }

  public struct BurstSphericalNoiseGenerator
  {
    public static (float, VoxelMaterial) GenerateAt(float3 worldPos, in BurstSphericalNoiseConfig config)
    {
      return GenerateAt(worldPos, config, default);
    }

    public static (float, VoxelMaterial) GenerateAt(float3 worldPos, in BurstSphericalNoiseConfig config, in FloatingIslandField islands)
    {
      float density = EvaluateCore(worldPos, config, islands, true, out VoxelMaterial material);
      return (density, material);
    }

    public static float GenerateDensityAt(float3 worldPos, in BurstSphericalNoiseConfig config, in FloatingIslandField islands = default)
    {
      return EvaluateCore(worldPos, config, islands, false, out _);
    }

    public static (float elevation, VoxelMaterial material) GenerateSurfaceAt(float3 direction, in BurstSphericalNoiseConfig config)
    {
      float radius = math.max(config.Radius, 1e-3f);
      float3 dir = math.normalize(direction);
      float3 p = dir * radius;

      TerrainInfo terrain = EvaluateTerrain(p, config);
      VoxelMaterial material = terrain.Elevation < 0f
          ? VoxelMaterial.Water
          : ResolveLandMaterial(in terrain, p, dir, 0f, config);

      return (terrain.Elevation, material);
    }

    public const float ShellMargin = 2.5f;

    public static float GetOuterRadius(in BurstSphericalNoiseConfig config)
    {
      float radius = math.max(config.Radius, 0f);
      float overhang = math.max(config.OverhangStrength, 0f) * radius;
      return radius * (1f + SphericalNoiseConstants.MaxShape * math.max(config.TerrainHeight, 0f))
             + overhang + ShellMargin;
    }

    public static float GetInnerRadius(in BurstSphericalNoiseConfig config)
    {
      float radius = math.max(config.Radius, 0f);
      float minimumTerrain = radius * (1f - SphericalNoiseConstants.MinShape * math.max(config.TerrainHeight, 0f));
      float caveDepth = config.CaveStrength > 0f && config.CaveMaxDepth > config.CaveMinDepth
          ? math.max(config.CaveMaxDepth, 0f) * radius
          : 0f;
      return minimumTerrain - caveDepth - ShellMargin;
    }

    private static float EvaluateCore(float3 pos, in BurstSphericalNoiseConfig config, in FloatingIslandField islands, bool wantMaterial, out VoxelMaterial material)
    {
      material = VoxelMaterial.Air;

      float radius = math.max(config.Radius, 1e-3f);
      float distSq = math.dot(pos, pos);
      float dist = math.sqrt(distSq);

      bool islandRange = islands.IsCreated && dist > islands.MinRadius && dist < islands.MaxRadius;

      float outerRadius = GetOuterRadius(config);
      if (dist > outerRadius && !islandRange)
      {
        return dist - outerRadius + SphericalNoiseConstants.IsoLevel + ShellMargin;
      }

      float innerRadius = GetInnerRadius(config);
      if (dist < innerRadius)
      {
        if (wantMaterial) material = DeepFallbackMaterial(pos, dist, config);
        return dist - innerRadius + SphericalNoiseConstants.IsoLevel - ShellMargin;
      }

      float invDist = 1f / math.max(dist, 1e-4f);
      float3 dir = pos * invDist;
      float3 p = dir * radius;

      // 2) Spherical height field.
      TerrainInfo terrain = EvaluateTerrain(p, config);
      float terrainRadius = radius + terrain.Elevation;
      bool ocean = terrain.Elevation < 0f;

      float density;
      if (ocean)
      {
        density = dist - radius + SphericalNoiseConstants.IsoLevel;
      }
      else
      {
        density = dist - terrainRadius + SphericalNoiseConstants.IsoLevel;

        if (config.CaveStrength > 0f && config.CaveMaxDepth > config.CaveMinDepth && terrain.Elevation > 0.012f * radius)
        {
          float depthRel = (terrainRadius - dist) / radius;
          if (depthRel > config.CaveMinDepth && depthRel < config.CaveMaxDepth)
          {
            density = CarveCaves(density, p, depthRel, config);
          }
        }
      }

      int islandIndex = -1;
      float islandY = 0f;
      float islandTopY = 0f;
      float islandRn = 0f;

      if (islandRange)
      {
        float bestSdf = float.MaxValue;

        for (int i = 0; i < islands.Islands.Length; i++)
        {
          FloatingIsland island = islands.Islands[i];
          float3 v = pos - island.Center;
          if (math.dot(v, v) > island.BoundRadius * island.BoundRadius) continue;

          float sdf = EvaluateIslandSdf(pos, island, out float y, out float topY, out float rn);
          if (sdf < bestSdf)
          {
            bestSdf = sdf;
            islandIndex = i;
            islandY = y;
            islandTopY = topY;
            islandRn = rn;
          }
        }

        if (islandIndex >= 0)
        {
          float islandDensity = bestSdf + SphericalNoiseConstants.IsoLevel;
          if (islandDensity < density)
          {
            density = islandDensity;
          }
          else
          {
            islandIndex = -1;
          }
        }
      }

      if (wantMaterial)
      {
        if (density > SphericalNoiseConstants.IsoLevel)
        {
          material = VoxelMaterial.Air;
        }
        else if (islandIndex >= 0)
        {
          material = ResolveIslandMaterial(pos, islands.Islands[islandIndex], islandY, islandTopY, islandRn, config);
        }
        else if (ocean)
        {
          material = VoxelMaterial.Water;
        }
        else
        {
          material = ResolveLandMaterial(in terrain, p, dir, terrainRadius - dist, config);
        }
      }

      return density;
    }


    public static TerrainInfo EvaluateTerrain(float3 p, in BurstSphericalNoiseConfig config)
    {
      float seed = config.Seed * 13.37f;
      float radius = config.Radius;

      float3 warped = p;
      if (config.WarpStrength > 0f)
      {
        float3 w = new(
            noise.snoise(p * config.WarpFrequency + new float3(seed + 1.3f, seed + 41.3f, seed + 87.1f)),
            noise.snoise(p * config.WarpFrequency + new float3(seed + 17.1f, seed + 31.7f, seed + 5.3f)),
            noise.snoise(p * config.WarpFrequency + new float3(seed + 53.9f, seed + 7.7f, seed + 29.1f)));
        warped = p + w * (config.WarpStrength * radius);
      }

      float continent = WorldGenNoise.Fbm(warped * config.ContinentFrequency + new float3(seed + 3.1f), config.ContinentOctaves, config.ContinentPersistence);
      continent += 0.07f * noise.snoise(warped * (config.ContinentFrequency * 2.63f) + new float3(seed + 19.7f));

      float land = continent - config.LandThreshold;
      float shape = land >= 0f ? land * config.LandRise : land * config.OceanDepth;
      float landMask = math.smoothstep(0f, 0.06f, land);

      float region = 0f;
      float detail = 0f;
      float mountainMask = 0f;

      if (landMask > 0.001f)
      {
        float regionFrequency = config.PlainsFrequency;
        region = noise.snoise(warped * regionFrequency + new float3(seed + 5.1f)) * 0.65f
                 + noise.snoise(warped * (regionFrequency * 2.3f) + new float3(seed + 17.9f)) * 0.35f;

        float hillMask = config.PlainsStrength * landMask * math.saturate(0.55f + 0.45f * region);
        if (hillMask > 0.001f && config.HillsStrength > 0f)
        {
          float hills = WorldGenNoise.Fbm(warped * config.HillsFrequency + new float3(seed + 3.3f), config.HillsOctaves, 0.5f);
          shape += hillMask * hills * config.HillsStrength;
        }

        float maskFrequency = config.MountainMaskFrequency;
        float beltNoise = noise.snoise(warped * maskFrequency + new float3(seed + 7.7f)) * 0.65f
                          + noise.snoise(warped * (maskFrequency * 2.1f) + new float3(seed + 23.1f)) * 0.35f;
        float blend = math.max(config.MountainBlend, 1e-4f);
        mountainMask = math.smoothstep(config.MountainThreshold, config.MountainThreshold + blend, beltNoise);
        mountainMask *= landMask;

        if (mountainMask > 0.001f && config.MountainHeight > 0f)
        {
          float ridges = WorldGenNoise.RidgedFbm(warped * config.MountainFrequency + new float3(seed + 11.1f),
              config.MountainOctaves, config.MountainPersistence, config.MountainSharpness);

          float foothillFrequency = config.MountainFrequency * 0.55f;
          float foothills = WorldGenNoise.Fbm(warped * foothillFrequency + new float3(seed + 31.7f), 2, 0.5f);
          float ridgeShape = math.max(ridges - 0.14f, 0f) * (0.45f + 0.55f * math.saturate(0.5f + 0.5f * foothills));
          float baseUplift = 0.22f + 0.16f * math.saturate(0.5f + 0.5f * noise.snoise(warped * (foothillFrequency * 0.8f) + new float3(seed + 43.1f)));
          float mountain = (baseUplift + ridgeShape) * config.MountainHeight;
          shape += mountainMask * mountain;
        }

        if (config.DetailStrength > 0f)
        {
          detail = WorldGenNoise.Fbm(p * config.DetailFrequency + new float3(seed + 9.9f), 2, 0.5f);
          shape += detail * config.DetailStrength * landMask;
        }
      }

      if (shape >= 0f)
      {
        shape = SphericalNoiseConstants.MaxShape * math.tanh(shape / SphericalNoiseConstants.MaxShape);
      }
      else
      {
        shape = -SphericalNoiseConstants.MinShape * math.tanh(-shape / SphericalNoiseConstants.MinShape);
      }

      shape = math.clamp(shape, -SphericalNoiseConstants.MinShape, SphericalNoiseConstants.MaxShape);

      TerrainInfo info;
      info.Elevation = shape * config.TerrainHeight * radius;
      info.LandMask = landMask;
      info.MountainMask = mountainMask;
      info.Region = region;
      info.Detail = detail;
      return info;
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float CarveCaves(float density, float3 p, float depthRel, in BurstSphericalNoiseConfig config)
    {
      float seed = config.Seed * 13.37f + 101.7f;

      float zone = noise.snoise(p * config.CaveRegionFrequency + new float3(seed, seed * 0.37f, seed * 0.71f));
      float strength = config.CaveStrength;
      float zoneMask = math.smoothstep(config.CaveRegionThreshold, config.CaveRegionThreshold + 0.20f, zone);
      if (zoneMask <= 0.001f) return density;

      float frequency = config.CaveFrequency;
      float3 cp = p * frequency;

      float widthNoise = noise.snoise(cp * 0.63f + new float3(seed * 0.41f + 11.3f, seed * 0.23f + 5.9f, seed * 0.77f + 37.1f));
      float thickness = 0.115f * strength * (0.72f + 0.36f * math.saturate(0.5f + 0.5f * widthNoise));

      float3 warp = new float3(
          noise.snoise(cp * 0.47f + new float3(seed + 1.7f, seed + 13.1f, seed + 29.3f)),
          noise.snoise(cp * 0.47f + new float3(seed + 41.9f, seed + 7.3f, seed + 17.7f)),
          noise.snoise(cp * 0.47f + new float3(seed + 23.3f, seed + 53.9f, seed + 3.1f)));
      float3 wp = cp + warp * 0.22f;

      float n1 = noise.snoise(wp + new float3(seed * 0.11f + 3.7f, seed * 0.53f + 19.1f, seed * 0.29f + 29.3f));
      float n2 = noise.snoise(wp * 1.27f + new float3(seed * 0.71f + 7.3f, seed * 0.17f + 41.9f, seed * 0.91f + 13.1f));
      float tunnel = math.min(math.abs(n1), math.abs(n2));

      float value = (thickness - tunnel) / (frequency * 1.5f);

      float depthT = math.saturate((depthRel - config.CaveMinDepth) / math.max(config.CaveMaxDepth - config.CaveMinDepth, 1e-4f));
      float n3 = noise.snoise(cp * 0.55f + new float3(seed * 0.31f + 53.3f, seed * 0.67f + 11.9f, seed * 0.13f + 29.7f));
      float cavernThreshold = 0.68f + (1f - strength) * 0.10f;
      float cavern = (n3 - cavernThreshold) / (frequency * 0.75f);
      float cavernDepth = math.smoothstep(0.25f, 0.65f, depthT);
      value = math.max(value, cavern * cavernDepth) * zoneMask;

      if (value <= 0f) return density;

      float entranceNoise = noise.snoise(p * (frequency * 0.35f) + new float3(seed * 0.61f + 13.7f, seed * 0.83f + 47.3f, seed * 0.19f + 7.9f));
      float mouth = math.smoothstep(0.36f, 0.68f, entranceNoise);
      float access = math.lerp(mouth, 1f, math.smoothstep(0.004f, 0.035f, depthRel));
      value *= access;

      if (value <= 0f) return density;

      float caveDensity = SphericalNoiseConstants.IsoLevel + value;
      return math.max(density, caveDensity);
    }


    public static float EvaluateIslandSdf(float3 pos, in FloatingIsland island, out float y, out float topY, out float rn)
    {
      float3 v = pos - island.Center;
      y = math.dot(v, island.Up);
      float3 lateral = v - island.Up * y;

      float invRadius = 1f / math.max(island.Radius, 1e-4f);
      rn = math.sqrt(math.dot(lateral, lateral)) * invRadius;

      float3 np = v * (invRadius * 2.0f) + island.NoiseOffset;
      float n1 = noise.snoise(np);
      float n2 = noise.snoise(np * 2.05f + new float3(11.3f, 5.7f, 17.9f));

      float lateralLimit = island.Radius * (1f + 0.16f * n1 + 0.06f * n2);

      float rnSat = math.saturate(rn);
      float topRaw = y / math.max(island.TopHeight, 1e-4f);

      float lip = 0.075f * island.Radius
          * math.smoothstep(0.58f, 0.92f, rnSat)
          * math.smoothstep(-0.30f, 0.15f, topRaw)
          * (1f - math.smoothstep(0.85f, 1.15f, topRaw))
          * (0.65f + 0.35f * n2);

      float edge = rn * island.Radius - lateralLimit - lip;

      float rn2 = rnSat * rnSat;
      float topNoise = 0.15f * noise.snoise(np * 1.25f + new float3(5.1f, 9.3f, 2.7f)) + 0.04f * n2;
      float dome = 1f - 0.30f * rn2;
      topY = island.TopHeight * math.max(dome + topNoise, 0.35f);

      float cone = math.pow(math.saturate(1f - rnSat), 0.85f);
      float spikeNoise = 1f - math.abs(noise.snoise(np * 1.65f + new float3(3.3f, 21.1f, 7.7f)));
      spikeNoise *= spikeNoise;
      float n4 = noise.snoise(np * 0.85f + new float3(19.7f, 37.1f, 3.9f));
      float bottomShape = cone * (0.82f + 0.18f * n4) + spikeNoise * cone * 0.20f;
      float bottomY = -island.BottomDepth * bottomShape + 0.02f * island.BottomDepth * n2;

      float dTop = y - topY;
      float dBottom = bottomY - y;
      return math.max(edge, math.max(dTop, dBottom));
    }

    private static VoxelMaterial ResolveIslandMaterial(float3 pos, in FloatingIsland island, float y, float topY, float rn, in BurstSphericalNoiseConfig config)
    {
      float invRadius = 1f / math.max(island.Radius, 1e-4f);
      float rnSat = math.saturate(rn);
      float depthBelowTop = topY - y;

      float3 np = (pos - island.Center) * invRadius;
      float patch = noise.snoise(np * 2.3f + island.NoiseOffset + new float3(31.7f, 9.1f, 57.3f));
      float layer = math.sin(y * invRadius * 7.5f + patch * 2.1f + island.Variation);
      float layer01 = layer * 0.5f + 0.5f;

      VoxelMaterial top;
      VoxelMaterial sub;

      switch (island.Theme)
      {
        case 1:
          top = patch > 0.25f ? VoxelMaterial.Grass : VoxelMaterial.DryGrass;
          sub = VoxelMaterial.Dirt;
          break;
        case 2: // frozen
          top = patch > 0.05f ? VoxelMaterial.Snow : VoxelMaterial.Ice;
          sub = VoxelMaterial.Ice;
          break;
        case 3: // volcanic
          top = patch > 0.3f ? VoxelMaterial.DryGrass : VoxelMaterial.Basalt;
          sub = VoxelMaterial.Basalt;
          break;
        case 4: // crystal
          top = patch > 0f ? VoxelMaterial.Moss : VoxelMaterial.Grass;
          sub = VoxelMaterial.Dirt;
          break;
        default: // verdant
          top = patch > 0.1f ? VoxelMaterial.Moss : VoxelMaterial.Grass;
          sub = VoxelMaterial.Dirt;
          break;
      }

      float soil = 0.28f + 0.085f * island.TopHeight;

      if (depthBelowTop <= soil) return top;

      float3 side = pos - island.Center - island.Up * y;
      float3 lateralDir = side * invRadius;
      float strandNoise = noise.snoise(new float3(lateralDir.x * 4.6f, lateralDir.z * 4.6f, y * invRadius * 0.30f)
          + island.NoiseOffset * 0.5f + new float3(17.3f, 3.1f, 29.7f));
      float strandFine = noise.snoise(new float3(lateralDir.x * 11.0f, lateralDir.z * 11.0f, y * invRadius * 0.45f)
          + island.NoiseOffset * 0.5f + new float3(5.9f, 43.7f, 11.3f));
      float strand01 = math.saturate(0.5f + 0.5f * (strandNoise * 0.75f + strandFine * 0.25f));
      float sideFactor = math.smoothstep(0.44f, 0.74f, rnSat);
      float hangLength = (0.10f + 0.70f * math.smoothstep(0.25f, 0.75f, strand01)) * island.TopHeight + 0.20f;

      if (sideFactor > 0.001f && depthBelowTop <= soil + hangLength * sideFactor) return top;

      float subDepth = soil + 0.35f + 0.07f * island.TopHeight;
      if (sideFactor > 0.001f && depthBelowTop <= soil + hangLength * sideFactor + 0.35f) return sub;
      if (depthBelowTop <= subDepth) return sub;

      switch (island.Theme)
      {
        case 3:
          if (layer01 > 0.90f && y < -0.15f * island.BottomDepth) return VoxelMaterial.Lava;
          return layer01 > 0.78f ? VoxelMaterial.Stone : VoxelMaterial.Basalt;

        case 4:
          if (y < 0.10f * island.TopHeight && layer01 > 0.62f) return VoxelMaterial.Crystal;
          return layer01 > 0.80f ? VoxelMaterial.Basalt : VoxelMaterial.Stone;

        case 2:
          if (y < -0.30f * island.BottomDepth && layer01 > 0.72f) return VoxelMaterial.Crystal;
          if (layer01 > 0.62f) return VoxelMaterial.Ice;
          if (layer01 < 0.22f) return VoxelMaterial.Snow;
          return VoxelMaterial.Stone;

        case 1:
          if (y < -0.40f * island.BottomDepth && layer01 > 0.74f) return VoxelMaterial.Crystal;
          if (layer01 > 0.80f) return VoxelMaterial.Sand;
          if (layer01 < 0.18f) return VoxelMaterial.Dirt;
          return VoxelMaterial.RedRock;

        default:
          if (y < -0.40f * island.BottomDepth && layer01 > 0.72f) return VoxelMaterial.Crystal;
          if (layer01 > 0.80f) return VoxelMaterial.Dirt;
          return VoxelMaterial.Stone;
      }
    }


    private static void EvaluateClimate(float3 p, float3 dir, in BurstSphericalNoiseConfig config, out float temperature, out float moisture)
    {
      float seed = config.Seed * 13.37f;
      float latitude = math.abs(dir.y);
      float lat2 = latitude * latitude;

      float temperatureNoise = noise.snoise(p * config.TemperatureFrequency + new float3(seed + 13.1f, seed + 7.3f, seed + 29.9f));
      float temperatureNoise2 = noise.snoise(p * (config.TemperatureFrequency * 2.1f) + new float3(seed + 61.7f, seed + 37.9f, seed + 11.3f));
      temperature = 1f - 1.32f * lat2 + 0.20f * temperatureNoise + 0.05f * temperatureNoise2;

      float moistureNoise = noise.snoise(p * config.MoistureFrequency + new float3(seed + 47.9f, seed + 3.7f, seed + 19.3f));
      float moistureDetail = noise.snoise(p * (config.MoistureFrequency * 2.2f) + new float3(seed + 71.3f, seed + 23.9f, seed + 51.1f));
      moisture = moistureNoise * 0.78f + moistureDetail * 0.22f;

      float equatorial = math.exp(-(latitude * latitude) / 0.0324f);
      float dryOffset = (latitude - 0.33f) / 0.16f;
      float dryBelt = math.exp(-dryOffset * dryOffset);
      moisture += 0.13f * equatorial - 0.22f * dryBelt;
    }

    private static VoxelMaterial ResolveLandMaterial(in TerrainInfo terrain, float3 p, float3 dir, float depth, in BurstSphericalNoiseConfig config)
    {
      float radius = config.Radius;
      float hRel = terrain.Elevation / radius;
      float depthRel = depth / radius;

      if (depthRel <= config.SoilDepth)
      {
        return ResolveTopMaterial(in terrain, hRel, p, dir, config);
      }

      if (depthRel <= config.SubsoilDepth)
      {
        VoxelMaterial top = ResolveTopMaterial(in terrain, hRel, p, dir, config);
        return ResolveSubsoil(top, depth, p, config);
      }

      return ResolveDeepStrata(in terrain, p, depth, config);
    }

    private static VoxelMaterial ResolveTopMaterial(in TerrainInfo terrain, float hRel, float3 p, float3 dir, in BurstSphericalNoiseConfig config)
    {
      EvaluateClimate(p, dir, config, out float temperature, out float moisture);

      float volcanic = math.smoothstep(0.38f, 0.64f, terrain.Region);

      float snowLine = config.SnowHeight + 0.050f * temperature;
      float rockLine = config.RockHeight + 0.032f * temperature;
      float rockBoost = terrain.MountainMask * 0.018f;

      if (hRel > snowLine)
      {
        return temperature < 0.08f && moisture > 0.05f ? VoxelMaterial.Ice : VoxelMaterial.Snow;
      }

      if (hRel > rockLine - rockBoost)
      {
        if (temperature > 0.55f && moisture < -0.18f) return VoxelMaterial.RedRock;
        if (volcanic > 0.55f) return VoxelMaterial.Basalt;
        return VoxelMaterial.Stone;
      }

      if (hRel < config.BeachHeight)
      {
        return temperature < 0.08f ? VoxelMaterial.Ice : VoxelMaterial.Sand;
      }

      if (volcanic > 0.56f)
      {
        return moisture > 0.12f ? VoxelMaterial.DryGrass : VoxelMaterial.Basalt;
      }

      if (temperature < 0.08f)
      {
        if (moisture > 0.15f) return VoxelMaterial.Snow;
        if (moisture > -0.12f) return VoxelMaterial.Ice;
        return VoxelMaterial.DryGrass;
      }

      if (temperature < 0.34f)
      {
        if (moisture > 0.14f) return VoxelMaterial.Moss;
        if (moisture > -0.12f) return VoxelMaterial.Grass;
        return VoxelMaterial.DryGrass;
      }

      if (temperature < 0.68f)
      {
        if (moisture > 0.17f) return VoxelMaterial.Moss;
        if (moisture > -0.12f) return VoxelMaterial.Grass;
        if (moisture > -0.32f) return VoxelMaterial.DryGrass;
        if (temperature > 0.48f) return VoxelMaterial.Sand;
        return VoxelMaterial.DryGrass;
      }

      // Hot / tropical.
      if (moisture > 0.18f) return VoxelMaterial.Moss;
      if (moisture > -0.10f) return moisture > 0.02f ? VoxelMaterial.Grass : VoxelMaterial.DryGrass;
      if (moisture > -0.32f) return VoxelMaterial.DryGrass;
      return VoxelMaterial.Sand;
    }

    private static VoxelMaterial ResolveSubsoil(VoxelMaterial top, float depth, float3 p, in BurstSphericalNoiseConfig config)
    {
      float band = math.sin(depth * config.StrataFrequency * 1.7f + (p.x * 0.05f + p.z * 0.04f) + config.Seed) * 0.5f + 0.5f;

      switch (top)
      {
        case VoxelMaterial.Grass:
        case VoxelMaterial.Moss:
        case VoxelMaterial.DryGrass:
          return band > 0.84f ? VoxelMaterial.Sand : VoxelMaterial.Dirt;
        case VoxelMaterial.Snow:
        case VoxelMaterial.Ice:
          return VoxelMaterial.Ice;
        case VoxelMaterial.RedRock:
          return band > 0.78f ? VoxelMaterial.Sand : VoxelMaterial.RedRock;
        case VoxelMaterial.Basalt:
          return VoxelMaterial.Basalt;
        default:
          return top;
      }
    }

    private static VoxelMaterial ResolveDeepStrata(in TerrainInfo terrain, float3 p, float depth, in BurstSphericalNoiseConfig config)
    {
      float phase = depth * config.StrataFrequency + (p.x * 0.045f + p.y * 0.032f + p.z * 0.039f) + config.Seed;
      float band01 = math.sin(phase) * 0.5f + 0.5f;
      float volcanic = math.smoothstep(0.38f, 0.64f, terrain.Region);

      if (volcanic > 0.50f)
      {
        if (band01 > 0.94f) return VoxelMaterial.Lava;
        if (band01 > 0.80f) return VoxelMaterial.Stone;
        return VoxelMaterial.Basalt;
      }

      if (band01 > 0.87f) return terrain.MountainMask > 0.3f ? VoxelMaterial.Stone : VoxelMaterial.Dirt;
      if (band01 < 0.15f) return VoxelMaterial.Basalt;
      return VoxelMaterial.Stone;
    }

    private static VoxelMaterial DeepFallbackMaterial(float3 pos, float dist, in BurstSphericalNoiseConfig config)
    {
      float band01 = math.sin(dist * config.StrataFrequency + (pos.x * 0.045f + pos.y * 0.032f + pos.z * 0.039f) + config.Seed) * 0.5f + 0.5f;
      if (band01 > 0.90f) return VoxelMaterial.Stone;
      if (band01 < 0.20f) return VoxelMaterial.Basalt;
      return VoxelMaterial.Stone;
    }
  }
}
