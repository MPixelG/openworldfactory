using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data
{
    public struct ChunkData
    {
        public Morton128 MortonCode;
        public byte LOD;
    }
}