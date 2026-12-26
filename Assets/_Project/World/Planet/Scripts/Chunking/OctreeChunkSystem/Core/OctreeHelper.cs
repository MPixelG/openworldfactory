using Unity.Mathematics;
using UnityEngine;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  public static class OctreeHelper
  {

    /// <summary>
    /// returns the node with the given morton code. the lod bits of the morton code are ignored, because the maximum lod is
    /// already stored in the packed lookup value (see <see cref="Octree.IndexBitsMask"/> / <see cref="Octree.MaxLodBitsMask"/>).
    /// </summary>
    public static OctreeNode? GetNodeAtPositionAndLod(this Octree octree, Morton128 mortonCode)
    {
      // strip the lod bits from the morton code to get the lookup key
      Morton128 key = new(mortonCode.Low, mortonCode.High);

      bool containsValue =
          octree.IndexLookup.TryGetValue(key,
              out ulong packed); // get the packed index + max lod of the node with the given morton code by using the index lookup

      int nodeIndex = Octree.UnpackNodeIndex(packed);
      bool outOfBounds = (uint)nodeIndex >= (uint)octree.Nodes.Length;
      if (!containsValue || outOfBounds) return null;

      return octree.Nodes[nodeIndex]; // get the node at the given morton code by using the index lookup to find its position in the node list
    }

    /// <summary>
    /// returns the node with the given morton code, clamping its lod to the given preferred lod and to the maximum lod of the node.
    /// </summary>
    public static OctreeNode? GetNodeAtPosition(this Octree octree, Morton128 mortonCode, byte preferredLod)
    {
      Morton128 clean = new(mortonCode.Low, mortonCode.High & Morton128.DataMaskHigh);
      if (!octree.IndexLookup.TryGetValue(clean, out ulong packed)) return null;

      byte maxLod = Octree.UnpackMaxLod(packed);
      byte lod = (byte)math.min((uint)maxLod, preferredLod);
      Morton128 withLod = new(mortonCode.Low, clean.High | ((ulong)lod << Morton128.LodShift));
      return octree.GetNodeAtPositionAndLod(withLod);
    }

    public static Bounds GetBounds(this Octree octree, Morton128 mortonCode)
    {
      byte depth = mortonCode.GetDepth();

      int nodeSize = 1 << (octree.MaxDepth - depth);

      int3 localPos = mortonCode.DecodeToCoord();

      float3 min = octree.Min + localPos * nodeSize;
      float3 size = new(nodeSize);
      return new Bounds(
          min + size * 0.5f,
          size
      );
    }


    /// <summary>
    /// disposes the native collections of the octree. make sure to call this when you are done with the octree to avoid memory leaks. 
    /// </summary>
    /// <param name="octree">the octree to dispose</param>
    public static void Dispose(this Octree octree)
    {
      if (octree.Nodes.IsCreated) octree.Nodes.Dispose();
      if (octree.IndexLookup.IsCreated) octree.IndexLookup.Dispose();
    }
  }
}
