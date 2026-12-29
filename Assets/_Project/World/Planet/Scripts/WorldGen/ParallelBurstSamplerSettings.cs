using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.MarchingCubes.DensitySampling;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace _Project.World.Planet.Scripts.WorldGen
{
  [CreateAssetMenu(menuName = "WorldGen/Burst Density Samplers/Spherical Noise")]
  public class ParallelBurstSamplerSettings : ScriptableObject
  {
    public float radius = 100f;

    [Header("Octree Classification")]
    [Tooltip("Samples per axis used to classify octree nodes. Lower = faster octree build. 0 falls back to the default of 8.")]
    [SerializeField, Range(2, 16)] private int classificationResolution = 8;

    [Tooltip("Conservative safety margin added to the sampled min/max of a node, in sample spacings. 0 falls back to the default of 1.")]
    [SerializeField, Range(0f, 4f)] private float classificationSafety = 1f;

    public BurstSphericalNoiseConfig CreateConfig()
    {
      return BurstSphericalNoiseConfig.CreateDefault(radius > 0f ? radius : 100f);
    }

    public byte ClassificationResolution
    {
      get
      {
        int value = classificationResolution <= 0 ? 8 : classificationResolution;
        return (byte)math.clamp(value, 2, 16);
      }
    }

    public float ClassificationSafety => classificationSafety <= 0f ? 1f : classificationSafety;

    private FloatingIslandField _islandField;
    private bool _islandFieldCreated;

    public FloatingIslandField Islands
    {
      get
      {
        if (!_islandFieldCreated)
        {
          _islandField = FloatingIslandGenerator.Create(CreateConfig(), Allocator.Persistent);
          _islandFieldCreated = true;
        }

        return _islandField;
      }
    }

    private void ReleaseIslandField()
    {
      if (!_islandFieldCreated) return;
      FloatingIslandGenerator.Dispose(ref _islandField);
      _islandField = default;
      _islandFieldCreated = false;
    }

    private void OnDisable()
    {
      ReleaseIslandField();
    }

    private void OnDestroy()
    {
      ReleaseIslandField();
    }

    private void OnValidate()
    {
      if (!Application.isPlaying)
      {
        ReleaseIslandField();
      }
    }

    public ParallelBurstSphericalNoiseSamplingJob CreateParallelExactSampler(
        float3 minPos, float3 maxPos, byte resolution,
        out FieldData field)
    {
      field = new FieldData
      {
        Size = resolution,
        Fields = new NativeArray<Voxel>(resolution * resolution * resolution,
              Allocator.Persistent)
      };

      return new ParallelBurstSphericalNoiseSamplingJob()
      {
        Resolution = resolution,
        Min = minPos,
        Max = maxPos,
        Fields = field.Fields,

        Config = CreateConfig(),
        Islands = Islands
      };
    }

    public BurstSphericalNoiseClassificationJob CreateMinMaxSamplers(
        NativeList<Morton128> mortons,
        float3 min, float3 max, byte resolution, byte maxDepth,
        ref NativeArray<MinMaxValue> minMaxValues)
    {
      return new BurstSphericalNoiseClassificationJob
      {
        Min = min,
        Max = max,

        Resolution = resolution,

        MortonCodes = mortons,
        Results = minMaxValues,

        MaxDepth = maxDepth,

        Config = CreateConfig(),
        Islands = Islands,
        Safety = ClassificationSafety
      };
    }
  }
}
