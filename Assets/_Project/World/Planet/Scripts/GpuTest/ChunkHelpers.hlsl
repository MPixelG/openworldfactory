#ifndef CHUNK_HELPERS_INCLUDED
#define CHUNK_HELPERS_INCLUDED

#include "MortonHelpers.hlsl"

struct Vertex 
{
  float3 localPos;
  float3 normal;
};


uint _GroupsPerDimension;

RWStructuredBuffer<Vertex> _Vertices;
RWStructuredBuffer<uint> _Indices;




RWStructuredBuffer<Morton128> _Chunks;



RWStructuredBuffer<uint> _Counters; // [0] is for vertices and [1] is for indices





struct Chunk
{
  float3 localPos;
  float3 size;
};



float _Scale;
int _Resolution;


Chunk ChunkFromMorton(Morton128 morton) {
  uint depth = GetDepth(morton);
  float sizeSingle = (1.0 / exp2((float)depth)) * _Scale;
  float3 startCoord = (float3)DecodeToCoord(morton) * sizeSingle;
  float3 size = float3(sizeSingle, sizeSingle, sizeSingle);

  Chunk output = {startCoord, size};
  return output;
}


#endif
