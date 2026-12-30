using System.Diagnostics;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace _Project.World.Planet.Scripts.GpuTest
{
  public class GpuManager : MonoBehaviour
  {
    [SerializeField] private ComputeShader densityCompute;
    [SerializeField] private int resolution = 33;
    [SerializeField] private int workOctaves = 5;
    [SerializeField] private int workLayers = 1;
    [SerializeField] private float seed = 1337f;

    [StructLayout(LayoutKind.Sequential)]
    struct Voxel
    {
      public float density;
      public uint material;
    }

    private GraphicsBuffer _voxels;
    private NativeArray<Voxel> _result;
    private int _kernel;

    private void OnEnable()
    {
      if (!SystemInfo.supportsComputeShaders)
      {
        Debug.LogError("Compute shaders not supported");
        enabled = false;
        return;
      }

      _kernel = densityCompute.FindKernel("GenerateDensity");

      int count = resolution * resolution * resolution;
      _voxels = new GraphicsBuffer(
          GraphicsBuffer.Target.Structured,
          count,
          Marshal.SizeOf<Voxel>());
      _result = new NativeArray<Voxel>(count, Allocator.Persistent);
    }

    private void OnDisable()
    {
      _voxels?.Dispose();
      if (_result.IsCreated) _result.Dispose();
    }

    [ContextMenu("Dispatch")]
    private void Dispatch()
    {
      Stopwatch stopwatch = new Stopwatch();
      stopwatch.Start();
      densityCompute.SetBuffer(_kernel, "_Voxels", _voxels);
      densityCompute.SetInt("_Resolution", resolution);
      densityCompute.SetVector("_Min", new Vector4(-10f, -10f, -10f, 0f));
      densityCompute.SetVector("_Max", new Vector4(10f, 10f, 10f, 0f));
      densityCompute.SetFloat("_Radius", 100f);
      densityCompute.SetInt("_Octaves", workOctaves);
      densityCompute.SetInt("_WorkLayers", workLayers);
      densityCompute.SetFloat("_Seed", seed);

      int groups = Mathf.CeilToInt(resolution / 4f);
      densityCompute.Dispatch(_kernel, groups, groups, groups);

      AsyncGPUReadback.RequestIntoNativeArray(ref _result, _voxels, request =>
      {
        if (request.hasError) { Debug.LogError("Readback failed"); return; }
        Debug.Log($"Readback completed in {stopwatch.ElapsedMilliseconds} ms");

        foreach (Voxel voxel in _result)
        {
          //Debug.Log($"Voxel density = {voxel.density},  material = {voxel.material}");
        }
      });
    }

    [ContextMenu("Benchmark")]
    private void Benchmark()
    {
      Voxel[] resultArray = new Voxel[resolution * resolution * resolution];
      int groups = Mathf.CeilToInt(resolution / 4f);

      densityCompute.SetBuffer(_kernel, "_Voxels", _voxels);
      densityCompute.SetInt("_Resolution", resolution);
      densityCompute.SetVector("_Min", new Vector4(-10, -10, -10, 0));
      densityCompute.SetVector("_Max", new Vector4(10, 10, 10, 0));
      densityCompute.SetFloat("_Radius", 100f);
      densityCompute.SetInt("_Octaves", workOctaves);
      densityCompute.SetInt("_WorkLayers", workLayers);
      densityCompute.SetFloat("_Seed", seed);

      for (int i = 0; i < 20; i++)
        densityCompute.Dispatch(_kernel, groups, groups, groups);
      _voxels.GetData(resultArray);

      var sw = new Stopwatch();

      sw.Restart();
      densityCompute.Dispatch(_kernel, groups, groups, groups);
      _voxels.GetData(resultArray);
      sw.Stop();
      double t1 = sw.Elapsed.TotalMilliseconds;

      const int N = 2000;
      sw.Restart();
      for (int i = 0; i < N; i++)
        densityCompute.Dispatch(_kernel, groups, groups, groups);
      _voxels.GetData(resultArray);
      sw.Stop();
      double tN = sw.Elapsed.TotalMilliseconds;

      Debug.Log(
          $"1 Dispatch+Sync: {t1:F2} ms | {N} Dispatches: {tN:F2} ms " +
          $"→ ca. {(tN - t1) / (N - 1):F3} ms pro Dispatch (CPU-Enqueue + GPU)");
    }
  }
}
