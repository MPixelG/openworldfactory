using Unity.Collections;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  /// <summary>
  /// a struct that represents an octree. it contains a list of octree nodes and the min and max bounds of the octree.
  /// the octree nodes are stored in a flat list and the children of each node are stored as indices in the list.
  /// this allows for efficient traversal of the octree without the need for pointers or references.
  /// </summary>
  public struct Octree
  {
    public NativeList<OctreeNode> Nodes; //THOSE NODES DO NOT CONTAIN ANY NODES WITH LODS! the lod of every single node in here should be 0! the actual lods are only done in the mesh list!


    public const byte MaxLodBitsLength = 6;
    public const byte MaxLodBitsLocation = 64 - MaxLodBitsLength;
    /// <summary>
    /// mask for the lower bits of a packed index lookup value. these bits hold the index of the node inside <see cref="Nodes"/>.
    /// </summary>
    public const ulong IndexBitsMask = (1ul << MaxLodBitsLocation) - 1ul;
    /// <summary>
    /// mask for the upper bits of a packed index lookup value. these bits hold the maximum lod of the node (see <see cref="OctreeNode.MaxLod"/>).
    /// </summary>
    public const ulong MaxLodBitsMask = ~IndexBitsMask;

    /// <summary>
    /// packs a node index and the maximum lod of the node into a single lookup value. the index occupies the lower
    /// <see cref="MaxLodBitsLocation"/> bits, the maximum lod the upper <see cref="MaxLodBitsLength"/> bits.
    /// </summary>
    public static ulong PackLookupValue(int nodeIndex, byte maxLod) =>
        (ulong)nodeIndex & IndexBitsMask | ((ulong)maxLod << MaxLodBitsLocation);

    /// <summary>
    /// extracts the node index from a packed lookup value (see <see cref="PackLookupValue"/>).
    /// </summary>
    public static int UnpackNodeIndex(ulong packed) => (int)(packed & IndexBitsMask);

    /// <summary>
    /// extracts the maximum lod from a packed lookup value (see <see cref="PackLookupValue"/>).
    /// </summary>
    public static byte UnpackMaxLod(ulong packed) => (byte)((packed & MaxLodBitsMask) >> MaxLodBitsLocation);

    public NativeHashMap<Morton128, ulong> IndexLookup;

    public int3 Min;
    public int3 Max;
    public byte MaxDepth;
  }
}
