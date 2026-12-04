using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace Astek.Algorithms.SpatialHashing
{
    public interface ISpatialVisitor
    {
        void Visit(int index, float3 position, float distanceSq);
    }

    internal static class GridMath
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 Cell(float3 p, float invCellSize) => new int3(math.floor(p * invCellSize));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Pack(int3 c) => (long)(c.x & 0x1FFFFF) | ((long)(c.y & 0x1FFFFF) << 21) | ((long)(c.z & 0x1FFFFF) << 42);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Slot(int3 c, int mask) => (int)(math.hash(c) & (uint)mask);
    }

    public struct SpatialHashGrid : IDisposable
    {
        public readonly int Capacity;
        private readonly int _tableSize;
        private float _invCellSize;

        // ── Arrays for Burst Job ────────────────────────────────────────────────────────────────
        private NativeArray<int> _cellStart; // tableSize + 1
        private NativeArray<int> _slots; // per particle, input order
        private NativeArray<long> _keys; // per particle, input order
        private NativeArray<float3> _sortedPositions; // cell order
        private NativeArray<int> _sortedIndices; // cell order -> original index
        private NativeArray<long> _sortedKeys; // cell order

        public bool IsCreated => _cellStart.IsCreated;

        public SpatialHashGrid(int capacity, Allocator allocator)
        {
            Capacity     = capacity;
            _tableSize   = math.max(16, math.ceilpow2(capacity * 2)); // load factor <= 0.5
            _invCellSize = 1f;

            const NativeArrayOptions u = NativeArrayOptions.UninitializedMemory;
            _cellStart       = new NativeArray<int>(_tableSize + 1, allocator, u);
            _slots           = new NativeArray<int>(capacity, allocator, u);
            _keys            = new NativeArray<long>(capacity, allocator, u);
            _sortedPositions = new NativeArray<float3>(capacity, allocator, u);
            _sortedIndices   = new NativeArray<int>(capacity, allocator, u);
            _sortedKeys      = new NativeArray<long>(capacity, allocator, u);
        }

        public JobHandle Build(NativeArray<float3> positions, int count, float cellSize, JobHandle dependency = default)
        {
            if (count > Capacity) throw new ArgumentOutOfRangeException(nameof(count));
            _invCellSize = 1f / cellSize;

            JobHandle keysHandle = new ComputeKeysJob
            {
                Positions   = positions,
                InvCellSize = _invCellSize,
                Mask        = _tableSize - 1,
                Slots       = _slots,
                Keys        = _keys
            }.Schedule(count, 256, dependency);

            return new CountingSortJob
            {
                Positions       = positions,
                Slots           = _slots,
                Keys            = _keys,
                Count           = count,
                CellStart       = _cellStart,
                SortedPositions = _sortedPositions,
                SortedIndices   = _sortedIndices,
                SortedKeys      = _sortedKeys
            }.Schedule(keysHandle);
        }

        public void Dispose()
        {
            // TODO release managed resources here
        }

        #region ── Parallel Jobs ────────────────────────────────────────────────────────────────

        [BurstCompile(FloatMode = FloatMode.Fast)]
        private struct ComputeKeysJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> Positions;
            [WriteOnly] public NativeArray<int> Slots;
            [WriteOnly] public NativeArray<long> Keys;
            public float InvCellSize;
            public int Mask;

            public void Execute(int i)
            {
                int3 c = GridMath.Cell(Positions[i], InvCellSize);
                Keys[i]  = GridMath.Pack(c);
                Slots[i] = GridMath.Slot(c, Mask);
            }
        }

        [BurstCompile]
        private struct CountingSortJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Positions;
            [ReadOnly] public NativeArray<int> Slots;
            [ReadOnly] public NativeArray<long> Keys;
            public int Count;
            public NativeArray<int> CellStart;
            [WriteOnly] public NativeArray<float3> SortedPositions;
            [WriteOnly] public NativeArray<int> SortedIndices;
            [WriteOnly] public NativeArray<long> SortedKeys;

            public void Execute()
            {
                int tableSize = CellStart.Length - 1;

                for (int s = 0; s <= tableSize; s++) CellStart[s] = 0;
                for (int i = 0; i < Count; i++) CellStart[Slots[i]]++; // histogram
                for (int s = 1; s < tableSize; s++) CellStart[s] += CellStart[s - 1]; // inclusive prefix = exclusive end
                CellStart[tableSize] = Count;

                // Scatter backwards: decrementing the end pointer leaves CellStart[s] = start of s
                for (int i = Count - 1; i >= 0; i--)
                {
                    int slot = Slots[i];
                    int dst = CellStart[slot] - 1;
                    CellStart[slot]      = dst;
                    SortedPositions[dst] = Positions[i];
                    SortedIndices[dst]   = i;
                    SortedKeys[dst]      = Keys[i];
                }
            }
        }

        #endregion
    }
}