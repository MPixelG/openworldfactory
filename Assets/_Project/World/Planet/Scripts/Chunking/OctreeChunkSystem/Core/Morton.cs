using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace _Project.World.Planet.Scripts.Chunking.OctreeChunkSystem.Core
{
  public struct Morton128 : IEquatable<Morton128>
  {
    // because there is no native type in c# that contains 128 bits we have to build our own type containing two ulongs
    public ulong Low;
    public ulong High; // Bits 0 - 121: morton + sentinel, 122 - 127: lod

    public const int LodShift = 58; // the top 6 bits (from 58 to 64) are used for the lod val. this value is only used for the second ulong
    public const ulong LodMaskHigh = 0xFC00000000000000ul;
    public const ulong DataMaskHigh = ~LodMaskHigh; // the reverse of the lod mask of the high ulong

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Morton128(ulong low, ulong high)
    {
      Low = low;
      High = high;
    }


    public byte Lod
    {
      [MethodImpl(MethodImplOptions.AggressiveInlining)]
      readonly get => (byte)(High >> LodShift);
      [MethodImpl(MethodImplOptions.AggressiveInlining)]
      set => High = (High & DataMaskHigh) | ((ulong)(value & 0x3F) << LodShift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 operator <<(Morton128 a, int shift) // because its now 2 values we need to handle bit shifts for ourselves
    {
      if (shift == 0) return a;
      if (shift >= 64) return new Morton128(0, a.Low << (shift - 64)); // for the second half of this type we need to create a new morton
      return new Morton128(a.Low << shift, (a.High << shift) | (a.Low >> (64 - shift)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 operator >>(Morton128 a, int shift)
    {
      if (shift == 0) return a;
      if (shift >= 64) return new Morton128(a.High >> (shift - 64), 0);
      return new Morton128((a.Low >> shift) | (a.High << (64 - shift)), a.High >> shift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 operator |(Morton128 a, Morton128 b) => new(a.Low | b.Low, a.High | b.High); // same for bit or operators

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Morton128 operator &(Morton128 a, Morton128 b) => new(a.Low & b.Low, a.High & b.High);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool Equals(Morton128 other) => Low == other.Low && High == other.High;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override readonly bool Equals(object obj) => obj is Morton128 other && Equals(other);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override readonly int GetHashCode() => (int)math.hash(new uint4(
        (uint)Low, (uint)(Low >> 32),
        (uint)High, (uint)(High >> 32)
    ));

    public static bool operator ==(Morton128 left, Morton128 right)
    {
      return left.Equals(right);
    }

    public static bool operator !=(Morton128 left, Morton128 right)
    {
      return !(left == right);
    }
  }
}
