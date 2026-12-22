using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  public static class MortonCodeHelper
  {
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ExpandBits21(uint v)
    {
      ulong x = v & 0x1FFFFFul; // only use the lowest 21 bits, since we can only encode up to 2^21 - 1 in each axis
      x = (x | (x << 32)) & 0x1F00000000FFFFul;
      x = (x | (x << 16)) & 0x1F0000FF0000FFul;
      x = (x | (x << 8)) & 0x100F00F00F00F00Ful;
      x = (x | (x << 4)) & 0x10C30C30C30C30C3ul;
      x = (x | (x << 2)) & 0x1249249249249249ul;
      return x;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Morton128 ExpandBits128(uint v)
    {
      ulong low = ExpandBits21(v & 0x1FFFFFu);
      ulong upperExpanded = ExpandBits21(v >> 21);
      low |= upperExpanded << 63;
      ulong high = upperExpanded >> 1;
      return new Morton128(low, high);
    }





    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint CompactBits21(ulong x)
    {
      x &= 0x1249249249249249ul;
      x = (x ^ (x >> 2)) & 0x10C30C30C30C30C3ul;
      x = (x ^ (x >> 4)) & 0x100F00F00F00F00Ful;
      x = (x ^ (x >> 8)) & 0x1F0000FF0000FFul;
      x = (x ^ (x >> 16)) & 0x1F00000000FFFFul;
      x = (x ^ (x >> 32)) & 0x1FFFFFul;
      return (uint)x;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint CompactBits128(Morton128 m)
    {
      uint lowPart = CompactBits21(m.Low);
      ulong upperPacked = (m.High << 1) | (m.Low >> 63);
      uint highPart = CompactBits21(upperPacked);
      return lowPart | (highPart << 21);
    }


    /// <summary>
    /// returns the morton code for the given 3d coordinate and depth. the coordinate should be in the range of [0, 2^depth) for each axis, where depth is the maximum depth of the octree.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 EncodeToMorton(this int3 coord, byte depth, byte lod)
    {
      // we can encode the 3d coordinate into a morton code by interleaving the bits of the x, y and z coordinates
      Morton128 morton = ExpandBits128((uint)coord.x) |
                     (ExpandBits128((uint)coord.y) << 1) |
                     (ExpandBits128((uint)coord.z) << 2);

      // set the sentinel bit to the left of the last used bit to encode the depth
      int sentinelBit = depth * 3;
      Morton128 sentinel = sentinelBit < 64 ? new Morton128(1ul << sentinelBit, 0) : new Morton128(0, 1ul << (sentinelBit - 64));

      Morton128 result = morton | sentinel;
      result.Lod = lod;

      return result;
    }

    /// <summary>
    /// returns a 3d coordinate from that location
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int3 DecodeToCoord(this Morton128 morton)
    {
      ulong cleanHigh = morton.High & Morton128.DataMaskHigh; // get the upper ulong from the morton code without the lod. we only need to do this for the upper ulong because the lod is always stored in this ulong, not the other one.


      //lzcnt returns the number of leading zeros, so we subtract that from 63 to get the index of the highest set bit (the sentinel bit). However if the second ulong is not even used the sentinel bit is stored in the first ulong. thats why we need to check bot ulongs.
      int highestBitIndex = cleanHigh != 0 ? 127 - math.lzcnt(cleanHigh) : 63 - math.lzcnt(morton.Low);

      Morton128 mask = highestBitIndex < 64 ? new Morton128((1ul << highestBitIndex) - 1ul, 0) : new Morton128(0, (1ul << highestBitIndex) - 1ul); // a mask that sets all bits below that sentinel bit to 1 and all bits above to 0

      Morton128 rawMorton = new Morton128(morton.Low, cleanHigh) & mask;


      // now we can extract the x, y and z coordinates by compacting the bits. since we know that the x bits are at position 0, 3, 6... we can just shift the raw morton code to the right by 0, 1 and 2 bits and then compact the bits to get the original coordinates.
      return new int3(
          (int)CompactBits128(rawMorton),
          (int)CompactBits128(rawMorton >> 1),
          (int)CompactBits128(rawMorton >> 2)
      );
    }

    /// <summary>
    /// reads the depth of that location extremely efficiently. make sure the location code contains a sentinel bit.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte GetDepth(this Morton128 morton)
    {
      ulong cleanHigh = morton.High & Morton128.DataMaskHigh; // same as in DecodeToCoord

      int highestBitIndex = cleanHigh != 0 ? 127 - math.lzcnt(cleanHigh) : 63 - math.lzcnt(morton.Low);
      return (byte)(highestBitIndex / 3);
    }

    /// <summary>
    /// returns the morton code of the child node
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 GetParent(this Morton128 morton, byte? newLod)
    {
      ulong lodBits = newLod.HasValue ? ((ulong)(newLod.Value & 0x3F) << Morton128.LodShift) : (morton.High & Morton128.LodMaskHigh);
      Morton128 stripped = new Morton128(morton.Low, morton.High & Morton128.DataMaskHigh) >> 3;
      stripped.High |= lodBits;
      return stripped; //TODO: explaination
    }

    /// <summary>
    /// adds a new child index and returns the morton code of the child node. the child index is a value between 0 and 7 that indicates which child node it is.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 AppendChild(this Morton128 morton, byte childIndex, byte? newLod)
    {
      ulong lodBits = newLod.HasValue ? ((ulong)(newLod.Value & 0x3F) << Morton128.LodShift) : (morton.High & Morton128.LodMaskHigh);
      Morton128 stripped = new Morton128(morton.Low, morton.High & Morton128.DataMaskHigh) << 3;
      stripped.Low |= childIndex;
      stripped.High = (stripped.High & Morton128.DataMaskHigh) | lodBits;
      return stripped; //TODO: explaination
    }
  }
}
