using System.Collections.Generic;
using System.Linq;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using Unity.Collections;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data
{
    public class ChunkDataStore
    {
        private NativeHashMap<Morton128, ChunkData> _chunks;
        private NativeHashMap<Morton128, ChunkPayload> _chunkPayloads;

        public ChunkDataStore(NativeHashMap<Morton128, ChunkData> chunks, NativeHashMap<Morton128, ChunkPayload> chunkPayloads)
        {
            _chunks = chunks;
            _chunkPayloads = chunkPayloads;
        }
        public ChunkDataStore(int initialCapacity=1024)
        {
            _chunks = new NativeHashMap<Morton128, ChunkData>(initialCapacity, Allocator.Persistent);
            _chunkPayloads = new NativeHashMap<Morton128, ChunkPayload>(initialCapacity, Allocator.Persistent);
        }
        

        public void SetChunkPayloadAt(Morton128 mortonCode, ChunkPayload payload)
        {
            _chunkPayloads[mortonCode] = payload;
        }
        
        public ChunkPayload? GetChunkPayloadAt(Morton128 mortonCode)
        {
            bool containsValue = _chunkPayloads.TryGetValue(mortonCode, out ChunkPayload payload);
            return containsValue ? payload : null;
        }

        public List<Morton128> GetMortonCodes()
        {
            List<Morton128> mortonCodes = new List<Morton128>();
            NativeArray<Morton128> keys = _chunks.GetKeyArray(Allocator.Temp);
            for(int i = 0; i < keys.Count(); i++)
            {
                Morton128 key = keys[i];
                mortonCodes.Add(key);
            }

            return mortonCodes;
        }

        public void SetLODAt(Morton128 mortonCode, byte lod)
        {
            ChunkData chunkData = _chunks.ContainsKey(mortonCode) ? _chunks[mortonCode] : new ChunkData(){MortonCode = mortonCode, LOD = lod};
            chunkData.LOD = lod;
            
            _chunks[mortonCode] = chunkData;
        }

        public byte? GetLODAt(Morton128 mortonCode)
        {
            bool containsValue = _chunks.TryGetValue(mortonCode, out ChunkData data);
            return containsValue ? data.LOD : null;
        }
        
        public void Clear()
        {
            _chunks.Clear();
            _chunkPayloads.Clear();
        }
        
        public void Dispose()
        {
            _chunks.Dispose();
            _chunkPayloads.Dispose();
        }
    }
}