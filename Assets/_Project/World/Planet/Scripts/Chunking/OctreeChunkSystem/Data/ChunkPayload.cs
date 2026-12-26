using _Project.World.Planet.Scripts.MarchingCubes.DensitySampling;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data
{
  public struct ChunkPayload
  {
    public FieldData Field;
    public MeshData MeshData;

    /// <summary>
    /// Dispose all native collections to prevent memory leaks.
    /// </summary>
    public void Dispose()
    {
      if (Field.Fields.IsCreated)
        Field.Fields.Dispose();
      MeshData.Dispose();
    }
  }
}
