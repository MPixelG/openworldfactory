using System.Collections.Generic;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using Unity.Collections;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data
{
  /// <summary>
  /// Tracks which chunk meshes currently exist on the Unity side
  /// </summary>
  public class ChunkDataStore
  {
    private NativeHashMap<Morton128, ChunkData> _chunks;

    public ChunkDataStore(int initialCapacity = 1024)
    {
      _chunks = new NativeHashMap<Morton128, ChunkData>(initialCapacity, Allocator.Persistent);
    }

    public void SetChunkLoaded(Morton128 mortonCode)
    {
      _chunks[mortonCode] = new ChunkData { MortonCode = mortonCode }; // the chunk data will contain more later
    }

    public bool HasChunk(Morton128 mortonCode)
    {
      return _chunks.ContainsKey(mortonCode);
    }

    public bool RemoveChunk(Morton128 mortonCode)
    {
      return _chunks.Remove(mortonCode);
    }

    public List<Morton128> GetMortonCodes()
    {
      List<Morton128> mortonCodes = new(_chunks.Count);
      NativeArray<Morton128> keys = _chunks.GetKeyArray(Allocator.Temp);
      for (int i = 0; i < keys.Length; i++)
      {
        mortonCodes.Add(keys[i]);
      }

      keys.Dispose();

      return mortonCodes;
    }

    public void Clear()
    {
      _chunks.Clear();
    }

    public void Dispose()
    {
      _chunks.Dispose();
    }
  }
}
