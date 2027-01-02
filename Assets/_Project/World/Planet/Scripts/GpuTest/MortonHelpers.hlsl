#ifndef MORTON_HELPERS_INCLUDED
#define MORTON_HELPERS_INCLUDED


struct Morton128
{
  uint w0;
  uint w1;
  uint w2;
  uint w3;
};


Morton128 bitshiftMorton(Morton128 input, uint shift)
{
    Morton128 output = { 0, 0, 0, 0 };
    if (shift == 0)
        return input;
    if (shift >= 128) 
        return output;

    uint wordShift = shift >> 5;
    uint bitShift = shift & 31;

    uint words[4] = { input.w0, input.w1, input.w2, input.w3 };
    uint res[4] = { 0, 0, 0, 0 };

    [unroll]
    for (uint i = 0; i < 4; i++)
    {
        if (i >= wordShift)
        {
            uint src = i - wordShift;
            res[i] = words[src] << bitShift;
            if (bitShift > 0 && src > 0)
                res[i] |= words[src - 1] >> (32 - bitShift);
        }
    }

    output.w0 = res[0];
    output.w1 = res[1];
    output.w2 = res[2];
    output.w3 = res[3];
    return output;
}

Morton128 bitshiftDownMorton(Morton128 input, uint shift)
{
    Morton128 output = { 0, 0, 0, 0 };
    if (shift == 0)
        return input;
    if (shift >= 128)
        return output;

    uint wordShift = shift >> 5;
    uint bitShift = shift & 31;

    uint words[4] = { input.w0, input.w1, input.w2, input.w3 };
    uint res[4] = { 0, 0, 0, 0 };

    [unroll]
    for (uint i = 0; i < 4; i++)
    {
        if (i + wordShift < 4)
        {
            uint src = i + wordShift;
            res[i] = words[src] >> bitShift;
            if (bitShift > 0 && src + 1 < 4)
                res[i] |= words[src + 1] << (32 - bitShift);
        }
    }

    output.w0 = res[0];
    output.w1 = res[1];
    output.w2 = res[2];
    output.w3 = res[3];
    return output;
}


Morton128 bitorMorton(Morton128 first, Morton128 second) 
{
  Morton128 output = {first.w0 | second.w0, first.w1 | second.w1, first.w2 | second.w2, first.w3 | second.w3};
  return output;
}
Morton128 bitandMorton(Morton128 first, Morton128 second) 
{
  Morton128 output = {first.w0 & second.w0, first.w1 & second.w1, first.w2 & second.w2, first.w3 & second.w3};
  return output;
}

uint lzcnt(uint x)
{
    return (x != 0u) ? (31u - firstbithigh(x)) : 32u;
}


uint ExpandBits10(uint v)
{
  uint x = v & 0x3FF; // only use the lowest 10 bits per 32-bit word (10 * 3 = 30 bits)
  x = (x | (x << 16)) & 0x030000FF;
  x = (x | (x <<  8)) & 0x0300F00F;
  x = (x | (x <<  4)) & 0x030C30C3;
  x = (x | (x <<  2)) & 0x09249249;
  return x;
}

Morton128 ExpandBits128(uint v)
{
  uint p0 = ExpandBits10(v & 0x3FF);
  uint p1 = ExpandBits10((v >> 10) & 0x3FF);
  uint p2 = ExpandBits10((v >> 20) & 0x3FF);
  uint p3 = ExpandBits10((v >> 30) & 0x3);

  uint w0 = p0 | (p1 << 30);
  uint w1 = (p1 >> 2) | (p2 << 28);
  uint w2 = (p2 >> 4) | (p3 << 26);
  uint w3 = 0;

  Morton128 morton = {w0, w1, w2, w3};
  return morton;
}


uint CompactBits10(uint x)
{
  x &= 0x09249249;
  x = (x ^ (x >>  2)) & 0x030C30C3;
  x = (x ^ (x >>  4)) & 0x0300F00F;
  x = (x ^ (x >>  8)) & 0x030000FF;
  x = (x ^ (x >> 16)) & 0x000003FF;
  return x;
}


// schrödingers function
uint CompactBits128(Morton128 m) // please dont touch this function
{
  uint p0 = CompactBits10(m.w0 & 0x3FFFFFFF);

  uint p1 = CompactBits10(
      (m.w0 >> 30) |
      ((m.w1 & 0x0FFFFFFF) << 2)
  );

  uint p2 = CompactBits10(
      (m.w1 >> 28) |
      ((m.w2 & 0x03FFFFFF) << 4)
  );

  uint p3 = CompactBits10(
      (m.w2 >> 26) |
      ((m.w3 & 0x00FFFFFF) << 6)
  );

  return p0 | (p1 << 10) | (p2 << 20) | (p3 << 30);
}


/// <summary>
/// returns the morton code for the given 3d coordinate and depth. the coordinate should be in the range of [0, 2^depth) for each axis, where depth is the maximum depth of the octree.
/// </summary>
Morton128 EncodeToMorton(int3 coord, int depth) //TODO: still capped to max depth of 32 because of int3
{
  // we can encode the 3d coordinate into a morton code by interleaving the bits of the x, y and z coordinates
  Morton128 morton = bitorMorton(bitorMorton(ExpandBits128((uint)coord.x),
                  bitshiftMorton(ExpandBits128((uint)coord.y), 1)),
                  bitshiftMorton(ExpandBits128((uint)coord.z), 2));

  // set the sentinel bit to the left of the last used bit to encode the depth
  int sentinelBit = depth * 3;
  Morton128 baseSentinel = { 1u, 0u, 0u, 0u };
  Morton128 sentinel = bitshiftMorton(baseSentinel, (uint)sentinelBit);

  Morton128 result = bitorMorton(morton, sentinel);

  return result;
}

/// <summary>
/// returns a 3d coordinate from that location
/// </summary>
int3 DecodeToCoord(Morton128 morton)
{
  //lzcnt returns the number of leading zeros, so we subtract that from 31 to get the index of the highest set bit (the sentinel bit).
  int highestBitIndex = morton.w3 != 0 ? 127 - (int)lzcnt(morton.w3) :
                        morton.w2 != 0 ?  95 - (int)lzcnt(morton.w2) :
                        morton.w1 != 0 ?  63 - (int)lzcnt(morton.w1) :
                                          31 - (int)lzcnt(morton.w0);


  Morton128 mask = { 0, 0, 0, 0 };
  if (highestBitIndex > 0)
  {
    Morton128 allOnes = { 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF };
    mask = bitshiftDownMorton(allOnes, 128 - (uint)highestBitIndex);
  } // a mask that keeps all bits below that sentinel bit and sets all bits above to 0

  Morton128 rawMortonRaw = {morton.w0, morton.w1, morton.w2, morton.w3};
  Morton128 rawMorton = bitandMorton(rawMortonRaw, mask);


  // now we can extract the x, y and z coordinates by compacting the bits. since we know that the x bits are at position 0, 3, 6... we can just shift the raw morton code to the right by 0, 1 and 2 bits and then compact the bits to get the original coordinates.
  return int3(
      (int)CompactBits128(rawMorton),
      (int)CompactBits128(bitshiftDownMorton(rawMorton, 1)),
      (int)CompactBits128(bitshiftDownMorton(rawMorton, 2))
  );
}

/// <summary>
/// reads the depth of that location extremely efficiently. make sure the location code contains a sentinel bit.
/// </summary>
uint GetDepth(Morton128 morton)
{
  uint highestBitIndex = morton.w3 != 0 ? 127 - lzcnt(morton.w3) :
                         morton.w2 != 0 ?  95 - lzcnt(morton.w2) :
                         morton.w1 != 0 ?  63 - lzcnt(morton.w1) :
                                           31 - lzcnt(morton.w0);
  return (highestBitIndex / 3);
}

/// <summary>
/// returns the morton code of the child node
/// </summary>
Morton128 GetParent(Morton128 morton)
{
  Morton128 stripped = bitshiftDownMorton(morton, 3);
  return stripped; //TODO: explaination
}

/// <summary>
/// adds a new child index and returns the morton code of the child node. the child index is a value between 0 and 7 that indicates which child node it is.
/// </summary>
Morton128 AppendChild(Morton128 morton, uint childIndex)
{
  Morton128 stripped = bitshiftMorton(morton, 3);
  stripped.w0 |= childIndex;
  return stripped; //TODO: explaination
}




#endif
