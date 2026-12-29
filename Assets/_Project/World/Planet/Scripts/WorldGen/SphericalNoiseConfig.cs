namespace _Project.World.Planet.Scripts.WorldGen
{
  public struct BurstSphericalNoiseConfig
  {
    public float Radius;

    public float Seed;

    public float TerrainHeight;

    public float ContinentFrequency;
    public int ContinentOctaves;
    public float ContinentPersistence;

    public float LandThreshold;

    public float LandRise;

    public float OceanDepth;

    public float WarpFrequency;

    public float WarpStrength;

    public float PlainsStrength;

    public float PlainsFrequency;

    public float HillsFrequency;
    public int HillsOctaves;
    public float HillsStrength;

    public float MountainMaskFrequency;

    public float MountainThreshold;

    public float MountainBlend;

    public float MountainFrequency;
    public int MountainOctaves;
    public float MountainPersistence;

    public float MountainSharpness;

    public float MountainHeight;

    public float DetailFrequency;
    public float DetailStrength;

    public float OverhangStrength;

    public float OverhangFrequency;

    public float OverhangBand;

    public float TemperatureFrequency;
    public float MoistureFrequency;

    public float BeachHeight;

    public float RockHeight;

    public float SnowHeight;

    public float SoilDepth;

    public float SubsoilDepth;

    public float StrataFrequency;

    public float CaveStrength;

    public float CaveFrequency;

    public float CaveMinDepth;

    public float CaveMaxDepth;

    public float CaveRegionFrequency;

    public float CaveRegionThreshold;

    public int FloatingIslandCount;

    public float FloatingIslandMinRadius;

    public float FloatingIslandMaxRadius;

    public float FloatingIslandMinAltitude;

    public float FloatingIslandMaxAltitude;

    public int FloatingIslandSeed;

    public static BurstSphericalNoiseConfig CreateDefault(float radius)
    {
      return new BurstSphericalNoiseConfig
      {
        Radius = radius,
        Seed = 1337f,
        TerrainHeight = 0.03f,

        ContinentFrequency = 0.0008f,
        ContinentOctaves = 4,
        ContinentPersistence = 0.38f,
        LandThreshold = 0.11f,
        LandRise = 0.85f,
        OceanDepth = 0.45f,

        WarpFrequency = 0.0020f,
        WarpStrength = 0.040f,

        PlainsStrength = 1.0f,
        PlainsFrequency = 0.0081f,
        HillsFrequency = 0.024f,
        HillsOctaves = 3,
        HillsStrength = 0.032f,

        MountainMaskFrequency = 0.004f,
        MountainThreshold = 0.08f,
        MountainBlend = 0.32f,
        MountainFrequency = 0.004f,
        MountainOctaves = 5,
        MountainPersistence = 0.45f,
        MountainSharpness = 1.3f,
        MountainHeight = 0.42f,

        DetailFrequency = 0.055f,
        DetailStrength = 0.0065f,

        TemperatureFrequency = 0.0015f,
        MoistureFrequency = 0.0010f,
        BeachHeight = 0.002f,
        RockHeight = 0.055f,
        SnowHeight = 0.075f,
        SoilDepth = 0.012f,
        SubsoilDepth = 0.045f,
        StrataFrequency = 0.55f,

        CaveStrength = 0.55f,
        CaveFrequency = 0.042f,
        CaveMinDepth = 0.0f,
        CaveMaxDepth = 0.105f,
        CaveRegionFrequency = 0.009f,
        CaveRegionThreshold = 0.10f,

        OverhangStrength = 0.018f,
        OverhangFrequency = 0.060f,
        OverhangBand = 0.030f,

        FloatingIslandCount = 8,
        FloatingIslandMinRadius = 0.070f,
        FloatingIslandMaxRadius = 0.115f,
        FloatingIslandMinAltitude = 0.20f,
        FloatingIslandMaxAltitude = 0.30f,
        FloatingIslandSeed = 7,
      };
    }
  }
}
