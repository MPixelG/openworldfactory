using System;
using System.Collections.Generic;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core;
using _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Data;
using _Project.World.Planet.Scripts.MarchingCubes.Materials;
using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Unity.Rendering
{
  public class PlanetRenderer : MonoBehaviour
  {
    private PlanetManager _planetManager;

    //private FrustumCullingSystem _frustumCullingSystem;

    [SerializeField] private Camera viewer;
    [SerializeField, Range(0, 20)] private ushort minDrawDepth;
    [SerializeField, Range(0, 20)] private ushort maxDrawDepth = 20;
    [SerializeField, Range(0, 20)] private ushort drawLod = 0;
    [SerializeField] private bool drawGizmosPoints = true;
    [SerializeField] private bool drawGizmosOutlines = true;
    [SerializeField] private bool drawMesh = true;

    private MaterialDatabase _materialDatabase;


    private readonly Dictionary<Morton128, Mesh> _chunkMeshes = new();


    public void SetPlanetManager(PlanetManager planetManager)
    {
      if (_planetManager != null) _planetManager.ChunkChange -= OnChunkChange;

      _planetManager = planetManager;
      _planetManager.ChunkChange += OnChunkChange;
    }

    public void SetMaterialDatabase(MaterialDatabase materialDatabase)
    {
      _materialDatabase = materialDatabase;
    }


    private void OnChunkChange(ChunkChange change) //TODO: remove old chunk first to prevent memory leaks
    {
      switch (change.ChangeType)
      {
        case ChunkChangeType.Update:
        case ChunkChangeType.Load:
          {
            if (change.Payload is { } payload)
            {
              Mesh mesh = UnityMeshBuilder.Build(
                  payload.MeshData
              );
              _chunkMeshes[change.MortonCode] = mesh;

              Morton128 currentMorton = change.MortonCode;

              byte depth = change.MortonCode.GetDepth();

              while (depth > 0)
              {
                Morton128 parentMorton = currentMorton.GetParent((byte)(currentMorton.Lod + 1));
                bool parentHasCorrectLodAlr = _chunkMeshes.ContainsKey(parentMorton);
                //if (parentHasCorrectLodAlr) break; //TODO: check if the current mesh is a current version or an old version


                bool everyChildExists = true;

                for (byte i = 0; i < 8; i++)
                {
                  Morton128 child = parentMorton.AppendChild(i, currentMorton.Lod);
                  bool exists = _chunkMeshes.ContainsKey(child);
                  if (!exists) { everyChildExists = false; break; }
                }

                if (!everyChildExists) break;


                Morton128[] children = new Morton128[8];
                Mesh[] childMeshes = new Mesh[8];

                for (byte i = 0; i < 8; i++)
                {
                  Morton128 child = parentMorton.AppendChild(i, currentMorton.Lod);

                  if (!_chunkMeshes.TryGetValue(child, out var childData))
                  {
                    everyChildExists = false;
                    break;
                  }

                  children[i] = child;
                  childMeshes[i] = childData;
                }

                if (!everyChildExists)
                  break;

                Mesh parentMesh = CombineChildMeshes(
                    parentMorton,
                    children,
                    childMeshes
                );


                Debug.Log("ADDED NEW PARENT MESH");
                _chunkMeshes[parentMorton] = parentMesh;

                depth--;
                currentMorton = parentMorton;
              }
            }
            else Debug.LogWarning($"Payload is null for MortonCode: {change.MortonCode}");

            break;
          }
        case ChunkChangeType.Unload: //TODO: fix lods when unloading
          _chunkMeshes.Remove(change.MortonCode);
          break;
        default:
          throw new ArgumentOutOfRangeException();
      }
    }

    private Mesh CombineChildMeshes(
    Morton128 parentMorton,
    Morton128[] children,
    Mesh[] childMeshes)
    {
      int maxDepth = _planetManager.Octree.MaxDepth;
      int maxOctreeSize = 1 << maxDepth;

      float3 min = _planetManager.Octree.Min;
      float3 max = _planetManager.Octree.Max;

      byte parentDepth = parentMorton.GetDepth();

      int parentLogicalSize = 1 << (maxDepth - parentDepth);
      float3 parentNodeSize = (max - min) * ((float)parentLogicalSize / maxOctreeSize);

      float3 parentWorldPos = min + parentMorton.DecodeToCoord() * parentNodeSize;

      int materialCount = Enum.GetValues(typeof(VoxelMaterial)).Length;

      List<Vector3> combinedVertices = new();
      List<Vector3> combinedNormals = new();

      List<int>[] combinedTriangles = new List<int>[materialCount];

      for (int i = 0; i < materialCount; i++)
        combinedTriangles[i] = new List<int>();

      for (int materialIndex = 0; materialIndex < materialCount; materialIndex++)
      {
        List<CombineInstance> instances = new(8);

        for (int i = 0; i < 8; i++)
        {
          Mesh childMesh = childMeshes[i];

          if (materialIndex >= childMesh.subMeshCount)
            continue;

          Morton128 child = children[i];

          byte childDepth = child.GetDepth();
          int childLogicalSize = 1 << (maxDepth - childDepth);

          float3 childNodeSize = (max - min) * ((float)childLogicalSize / maxOctreeSize);
          float3 childWorldPos = min + child.DecodeToCoord() * childNodeSize;

          Vector3 offset = (Vector3)(childWorldPos - parentWorldPos);

          instances.Add(new CombineInstance
          {
            mesh = childMesh,
            subMeshIndex = materialIndex,
            transform = Matrix4x4.Translate(offset)
          });
        }

        if (instances.Count == 0)
          continue;

        Mesh materialMesh = new()
        {
          indexFormat = IndexFormat.UInt32
        };

        materialMesh.CombineMeshes(instances.ToArray(), true, true);

        int vertexOffset = combinedVertices.Count;

#pragma warning disable UNT0042 // the fix it suggests doesnt work
        Vector3[] vertices = materialMesh.vertices;
        Vector3[] normals = materialMesh.normals;
#pragma warning restore UNT0042
        int[] triangles = materialMesh.GetTriangles(0);

        combinedVertices.AddRange(vertices);
        combinedNormals.AddRange(normals);

        List<int> materialTriangles = combinedTriangles[materialIndex];

        foreach (int triangleIndex in triangles)
          materialTriangles.Add(triangleIndex + vertexOffset);

        Destroy(materialMesh);
      }

      Mesh parentMesh = new()
      {
        indexFormat = IndexFormat.UInt32
      };

      parentMesh.SetVertices(combinedVertices);
      parentMesh.SetNormals(combinedNormals);

      parentMesh.subMeshCount = materialCount;

      for (int i = 0; i < materialCount; i++)
        parentMesh.SetTriangles(combinedTriangles[i], i, false);

      parentMesh.RecalculateBounds();

      return parentMesh;
    }

    /*private void OnEnable()
    {
      _frustumCullingSystem = new FrustumCullingSystem();
    }*/

    private void Update()
    {
      //if (_frustumCullingSystem == null) Debug.LogWarning("FrustumCullingSystem is null");
      if (_planetManager == null) Debug.LogWarning("Planet Manager is null");
      if (viewer == null) Debug.LogWarning("Viewer is null");
      if (/*_frustumCullingSystem == null || */_planetManager == null || viewer == null) return;


      _planetManager.Update(viewer.transform.position);

      if (drawMesh) DrawChunks();
    }


    private void DrawChunks()
    {
      int maxDepth = _planetManager.Octree.MaxDepth;
      float3 min = _planetManager.Octree.Min;
      float3 max = _planetManager.Octree.Max;

      int maxOctreeSize = 1 << maxDepth;

      int drawCalls = 0;

      foreach (var (chunkMeshesCoord, mesh) in _chunkMeshes)
      {
        byte depth = chunkMeshesCoord.GetDepth();
        if (depth < minDrawDepth || depth > maxDrawDepth || chunkMeshesCoord.Lod != drawLod) continue;

        int logicalNodeSize = 1 << (maxDepth - depth);
        float3 nodeSize = (max - min) * ((float)logicalNodeSize / maxOctreeSize);

        float3 localPos = chunkMeshesCoord.DecodeToCoord();
        float3 worldPos = min + localPos * nodeSize;

        if (mesh.vertexCount == 0) continue;

        float3 size = max - min;


        int submeshCount = _chunkMeshes[chunkMeshesCoord].subMeshCount;
        for (int submeshIndex = 0; submeshIndex < submeshCount; submeshIndex++)
        {
          Material material = _materialDatabase.GetMaterial((VoxelMaterial)submeshIndex);
          if (material == null)
          {
            continue;
          }
          Bounds chunkBounds = new(
              (Vector3)(worldPos + nodeSize * 0.5f),
              (Vector3)nodeSize
          );

          var renderParams = new RenderParams(material)
          {
            worldBounds = chunkBounds
          };

          Graphics.RenderMesh(
              renderParams,
              _chunkMeshes[chunkMeshesCoord],
              submeshIndex,
              Matrix4x4.Translate(new Vector3(worldPos.x, worldPos.y, worldPos.z))
          );
          drawCalls++;
        }
      }

      Debug.Log($"Draw calls: {drawCalls}");
    }

    private void OnDrawGizmos()
    {
      if (_planetManager == null || (!drawGizmosPoints && !drawGizmosOutlines))
        return;

      int maxDepth = _planetManager.Octree.MaxDepth;
      float3 min = _planetManager.Octree.Min;
      float3 max = _planetManager.Octree.Max;

      int maxOctreeSize = 1 << maxDepth;

      foreach (Morton128 chunkMeshesCoord in _chunkMeshes.Keys)
      {
        byte depth = chunkMeshesCoord.GetDepth();
        if (depth < minDrawDepth || depth > maxDrawDepth) continue;

        int logicalNodeSize = 1 << (maxDepth - depth);
        float3 nodeSize = (max - min) * ((float)logicalNodeSize / maxOctreeSize);

        float3 localPos = chunkMeshesCoord.DecodeToCoord();
        float3 worldPos = min + localPos * nodeSize;

        /*float3 pos =
            _planetManager.Octree.Min +
            chunkMeshesCoord.DecodeToCoord() * nodeSize;
        Gizmos.DrawWireCube(new Vector3(pos.x + (nodeSize / 2f), pos.y + (nodeSize / 2f), pos.z +
            (nodeSize / 2f)), new Vector3(nodeSize, nodeSize, nodeSize));*/
        if (drawGizmosPoints)
        {
          OctreeNode? node = _planetManager.Octree.GetNodeAtPositionAndLod(chunkMeshesCoord);
          if (node == null) continue;
          OctreeNodeState state = node.Value.State;
          Color gizmosColor = state switch
          {
            OctreeNodeState.Empty => Color.red,
            OctreeNodeState.Full => Color.green,
            OctreeNodeState.Mixed => Color.yellow,
            OctreeNodeState.Unknown => Color.blue,
            _ => throw new ArgumentOutOfRangeException()
          };
          Gizmos.color = gizmosColor;
          Gizmos.DrawSphere(worldPos, 1);
        }

        if (drawGizmosOutlines)
        {
          Gizmos.DrawWireCube(worldPos + new float3(nodeSize / 2f), new float3(nodeSize));
        }
      }
    }

    private void OnDestroy()
    {
      _planetManager.ChunkChange -= OnChunkChange;
      _planetManager.Dispose();
    }
  }
}
