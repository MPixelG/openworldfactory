using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data
{
    public struct ChunkChange
    {
        public ChunkChangeType ChangeType;
        public Morton128 MortonCode;
        public ChunkPayload? Payload;
    }

    public enum ChunkChangeType
    {
        Load,
        Unload,
        Update
    }
}