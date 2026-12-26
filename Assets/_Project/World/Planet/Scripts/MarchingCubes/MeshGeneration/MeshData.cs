using _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration.Core;
using Unity.Collections;
using Unity.Mathematics;
using Vector3 = UnityEngine.Vector3;

namespace _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration
{
  /// <summary>
  /// a small class that stores vertices, normals and indices. 
  /// </summary>
  public struct MeshData
  {
    public NativeList<float3> Vertices;
    public NativeList<float3> Normals;
    public NativeList<Triangle> Triangles;

    public MeshData(NativeList<float3> vertices, NativeList<float3> normals, NativeList<Triangle> triangles)
    {
      Vertices = vertices;
      Normals = normals;
      Triangles = triangles;
    }

    public void Dispose()
    {
      if (Vertices.IsCreated)
        Vertices.Dispose();
      if (Normals.IsCreated)
        Normals.Dispose();
      if (Triangles.IsCreated)
        Triangles.Dispose();
    }
  }

  public class MeshDataManaged
  {
    public Vector3[] Vertices;
    public Vector3[] Normals;
    public Triangle[] Triangles;

    public MeshDataManaged(Vector3[] vertices, Vector3[] normals, Triangle[] triangles)
    {
      Vertices = vertices;
      Normals = normals;
      Triangles = triangles;
    }

    public static MeshDataManaged FromMeshData(MeshData data)
    {
      int normalsLength = data.Normals.Length;
      int verticesLength = data.Vertices.Length;
      int trianglesLength = data.Triangles.Length;

      Vector3[] normals = new Vector3[normalsLength];
      Vector3[] vertices = new Vector3[verticesLength];
      Triangle[] triangles = new Triangle[trianglesLength];

      for (int i = 0; i < normalsLength; i++)
      {
        normals[i] = data.Normals[i];
      }
      for (int i = 0; i < verticesLength; i++)
      {
        vertices[i] = data.Vertices[i];
      }
      for (int i = 0; i < trianglesLength; i++)
      {
        triangles[i] = data.Triangles[i];
      }

      return new MeshDataManaged(vertices, normals, triangles);

    }
  }
}
