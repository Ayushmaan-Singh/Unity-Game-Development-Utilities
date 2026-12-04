using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Astek.DataStructures
{
    /// <summary>
    /// Use this when your custom IDs fall within a known, reasonable range (e.g., 0 to 50,000). It pre-allocates a single lookup array for maximum speed.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public sealed class SlotMap<T>
    {
        // Compile-time constant after JIT/AOT: unmanaged T never needs clearing on remove.
        private static readonly bool s_clearOnRemove = RuntimeHelpers.IsReferenceOrContainsReferences<T>();

        private T[] _items;
        private int[] _indexToId;
        private readonly int[] _idToSlot; // dense index + 1; 0 = not present
        private int _count;

        public int Count => _count;
        public int Capacity => _items.Length;
        public int MaxId => _idToSlot.Length - 1;

        /// <summary>Valid only up to Count. Invalidated if the map grows.</summary>
        public T[] RawItems => _items;
        public ReadOnlySpan<T> Items => new(_items, 0, _count);
        public Span<T> ItemsMutable => new(_items, 0, _count);
        /// <summary>IDs in the same order as Items.</summary>
        public ReadOnlySpan<int> Ids => new(_indexToId, 0, _count);

        public SlotMap(int initialCapacity, int maxPossibleId)
        {
            if (initialCapacity < 0) throw new ArgumentOutOfRangeException(nameof(initialCapacity));
            if (maxPossibleId < 0) throw new ArgumentOutOfRangeException(nameof(maxPossibleId));

            _idToSlot = new int[maxPossibleId + 1];
            int cap = Math.Min(initialCapacity, _idToSlot.Length);
            _items     = new T[cap];
            _indexToId = new int[cap];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(int id)
            => (uint)id < (uint)_idToSlot.Length && _idToSlot[id] != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(int id, T item)
        {
            if ((uint)id >= (uint)_idToSlot.Length) ThrowIdOutOfRange(id);

            int slot = _idToSlot[id];
            if (slot != 0)
            {
                _items[slot - 1] = item;
                return;
            }

            int index = _count;
            if (index == _items.Length) Grow(index + 1);

            _items[index]     = item;
            _indexToId[index] = id;
            _idToSlot[id]     = index + 1;
            _count            = index + 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Remove(int id)
        {
            if ((uint)id >= (uint)_idToSlot.Length) return false;

            int slot = _idToSlot[id];
            if (slot == 0) return false;

            int index = slot - 1;
            int last = --_count;

            if (index != last)
            {
                int lastId = _indexToId[last];
                _items[index]     = _items[last];
                _indexToId[index] = lastId;
                _idToSlot[lastId] = slot; // last item inherits the freed slot
            }

            if (s_clearOnRemove) _items[last] = default;
            _idToSlot[id] = 0;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Get(int id)
        {
            if ((uint)id >= (uint)_idToSlot.Length) ThrowNotFound(id);
            int slot = _idToSlot[id];
            if (slot == 0) ThrowNotFound(id);
            return _items[slot - 1];
        }

        /// <summary>Ref access, no struct copy. Invalid after Add (may grow) or Remove (swap-back).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T GetRef(int id)
        {
            if ((uint)id >= (uint)_idToSlot.Length) ThrowNotFound(id);
            int slot = _idToSlot[id];
            if (slot == 0) ThrowNotFound(id);
            return ref _items[slot - 1];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet(int id, out T item)
        {
            if ((uint)id < (uint)_idToSlot.Length)
            {
                int slot = _idToSlot[id];
                if (slot != 0)
                {
                    item = _items[slot - 1];
                    return true;
                }
            }

            item = default;
            return false;
        }

        /// <summary>O(Count), not O(maxId).</summary>
        public void Clear()
        {
            for (int i = 0; i < _count; i++)
                _idToSlot[_indexToId[i]] = 0;

            if (s_clearOnRemove) Array.Clear(_items, 0, _count);
            _count = 0;
        }

        public void EnsureCapacity(int capacity)
        {
            if (capacity > _items.Length) Grow(capacity);
        }

        private void Grow(int minCapacity)
        {
            int newCap = Math.Max(minCapacity, Math.Max(4, _items.Length * 2));
            newCap = Math.Min(newCap, _idToSlot.Length); // can never hold more items than IDs

            Array.Resize(ref _items, newCap);
            Array.Resize(ref _indexToId, newCap);
        }

        private static void ThrowIdOutOfRange(int id)
            => throw new ArgumentOutOfRangeException(nameof(id), id, "Id is outside [0, maxPossibleId].");

        private static void ThrowNotFound(int id)
            => throw new KeyNotFoundException($"Id {id} not found");
    }
}