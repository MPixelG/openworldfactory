using System;
using Unity.Mathematics;

using System;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.MarchingCubes.MeshGeneration.Core
{
  public readonly struct VertexKey : IEquatable<VertexKey>
  {
    private readonly int _x;
    private readonly int _y;
    private readonly int _z;
    private readonly byte _direction;

    public VertexKey(int3 a, int3 b)
    {
      _x = math.min(a.x, b.x);
      _y = math.min(a.y, b.y);
      _z = math.min(a.z, b.z);

      _direction = (byte)(
          a.x != b.x ? 0 :
          a.y != b.y ? 1 : 2
      );
    }

    public bool Equals(VertexKey other)
    {
      return _x == other._x &&
             _y == other._y &&
             _z == other._z &&
             _direction == other._direction;
    }

    public override int GetHashCode()
    {
      return (int)math.hash(new int4(_x, _y, _z, _direction));
    }
  }
}
