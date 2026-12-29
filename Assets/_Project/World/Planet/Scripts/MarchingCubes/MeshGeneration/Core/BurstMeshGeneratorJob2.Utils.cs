using _Project.World.Planet.Scripts.MarchingCubes.Materials;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration.Core
{
  public unsafe partial struct BurstMeshGeneratorJob2
  {
    private static VoxelMaterial GetDominantMaterial(
        VoxelMaterial a,
        VoxelMaterial b,
        VoxelMaterial c,
        VoxelMaterial d,
        VoxelMaterial e,
        VoxelMaterial f,
        int materialCount, ref int* counts)
    {
      int solidMaterialCount = materialCount - 1;
      for (int i = 0; i < solidMaterialCount; i++)
      {
        counts[i] = 0;
      }

      int ia = (int)a; if (ia < solidMaterialCount) counts[ia]++;
      int ib = (int)b; if (ib < solidMaterialCount) counts[ib]++;
      int ic = (int)c; if (ic < solidMaterialCount) counts[ic]++;
      int id = (int)d; if (id < solidMaterialCount) counts[id]++;
      int ie = (int)e; if (ie < solidMaterialCount) counts[ie]++;
      int iff = (int)f; if (iff < solidMaterialCount) counts[iff]++;

      int max = 0;
      int maxIndex = 0;


      for (int i = 0; i < materialCount - 1; i++)
      {
        if (counts[i] > max)
        {
          max = counts[i];
          maxIndex = i;
        }
      }

      return (VoxelMaterial)maxIndex;
    }

    private float3 VertexInterp(float isoLevel, int3 p1, int3 p2, float valP1, float valP2)
    {
      float3 p;

      if (math.abs(isoLevel - valP1) < 0.00001)
        return new float3(p1.x, p1.y, p1.z) * CellSize;
      if (math.abs(isoLevel - valP2) < 0.00001)
        return new float3(p2.x, p2.y, p2.z) * CellSize;
      if (math.abs(valP1 - valP2) < 0.00001)
        return new float3(p1.x, p1.y, p1.z) * CellSize;

      float mu = (isoLevel - valP1) / (valP2 - valP1);
      p.x = p1.x + mu * (p2.x - p1.x);
      p.y = p1.y + mu * (p2.y - p1.y);
      p.z = p1.z + mu * (p2.z - p1.z);

      return p * CellSize;
    }
  }
}
