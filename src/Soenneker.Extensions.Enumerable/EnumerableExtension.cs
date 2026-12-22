using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.Utils.Random;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

// ReSharper disable PossibleMultipleEnumeration

namespace Soenneker.Extensions.Enumerable;

/// <summary>
/// A collection of helpful enumerable extension methods
/// </summary>
public static class EnumerableExtension
{
    private static readonly ConditionalWeakTable<LambdaExpression, Delegate> _selectors = new();

    /// <summary>
    /// Determines whether the collection is null or contains no elements.
    /// </summary>
    /// <returns><see langword="true"/> when the collection is null or contains no elements; otherwise <see langword="false"/>.</returns>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNullOrEmpty<T>(
        [NotNullWhen(false)] this IEnumerable<T>? enumerable)
    {
        if (enumerable is null)
            return true;

        if (enumerable.TryGetNonEnumeratedCount(out int count))
            return count == 0;

        using IEnumerator<T> e = enumerable.GetEnumerator();
        return !e.MoveNext();
    }

    /// <summary>
    /// Determines whether the sequence is non-null and contains at least one element.
    /// </summary>
    /// <returns><see langword="true"/> when the sequence contains an element; otherwise <see langword="false"/>.</returns>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Populated<T>([NotNullWhen(true)] this IEnumerable<T>? enumerable)
        => !enumerable.IsNullOrEmpty();

    /// <summary>
    /// Determines whether the collection is empty. Assumes collection is non-null.
    /// </summary>
    /// <returns><see langword="true"/> when the collection is empty. Assumes collection is non-null; otherwise <see langword="false"/>.</returns>
    [Pure]
    public static bool Empty<T>(this IEnumerable<T> enumerable)
    {
        ArgumentNullException.ThrowIfNull(enumerable);

        if (enumerable.TryGetNonEnumeratedCount(out int count))
            return count == 0;

        using IEnumerator<T> e = enumerable.GetEnumerator();
        return !e.MoveNext();
    }

    /// <summary>
    /// Removes duplicate elements from the specified sequence, preserving the first occurrence order.
    /// </summary>
    /// <returns>Removes duplicate elements from the specified sequence, preserving the first occurrence order.</returns>
    public static IEnumerable<T> RemoveDuplicates<T>(this IEnumerable<T> enumerable)
    {
        ArgumentNullException.ThrowIfNull(enumerable);

        bool countKnown = enumerable.TryGetNonEnumeratedCount(out int count);
        if (countKnown && count <= 1)
            return enumerable;

        if (enumerable is HashSet<T> set && ReferenceEquals(set.Comparer, EqualityComparer<T>.Default))
            return set;

        return enumerable.Distinct();
    }

    /// <summary>
    /// Removes duplicate elements from the specified sequence based on a specified key.
    /// Preserves the first occurrence order.
    /// </summary>
    /// <returns>Removes duplicate elements from the specified sequence based on a specified key. Preserves the first occurrence order.</returns>
    [Pure]
    public static IEnumerable<T> RemoveDuplicates<T, TKey>(
        this IEnumerable<T> source,
        Func<T, TKey> keySelector)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);

        bool countKnown = source.TryGetNonEnumeratedCount(out int count);
        if (countKnown && count <= 1)
            return source;

        return source.DistinctBy(keySelector);
    }

    /// <summary>
    /// Preferably you should use the List extension if you have a list. This will not throw an exception due to null or empty.
    /// </summary>
    /// <returns>Preferably you should use the List extension if you have a list. This will not throw an exception due to null or empty.</returns>
    [Pure]
    public static T GetRandom<T>(this IEnumerable<T>? enumerable) => TryGetRandom(enumerable, out T value) ? value : default!;

    /// <summary>
    /// Throws an exception if the enumerable is null or empty.
    /// </summary>
    /// <returns>Throws an exception if the enumerable is null or empty.</returns>
    [Pure]
    public static T GetRandomStrict<T>(this IEnumerable<T> enumerable)
    {
        ArgumentNullException.ThrowIfNull(enumerable);

        if (!TryGetRandom(enumerable, out T value))
            throw new ArgumentOutOfRangeException(nameof(enumerable), "The collection cannot be empty.");

        return value;
    }

    /// <summary>
    /// Shared random selection logic with fast paths and reservoir sampling fallback.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetRandom<T>(IEnumerable<T>? enumerable, out T value)
    {
        value = default!;

        if (enumerable is null)
            return false;

        // Fast path: arrays
        if (enumerable is T[] array)
        {
            if ((uint)array.Length == 0)
                return false;

            value = array[RandomUtil.Next(0, array.Length)];
            return true;
        }

        // Fast path: IList<T>
        if (enumerable is IList<T> list)
        {
            int count = list.Count;
            if ((uint)count == 0)
                return false;

            value = list[RandomUtil.Next(0, count)];
            return true;
        }

        if (enumerable is IReadOnlyList<T> roList)
        {
            int count = roList.Count;

            if ((uint)count == 0)
                return false;

            value = roList[RandomUtil.Next(0, count)];
            return true;
        }

        // Count-known but not indexable: pick a target index then walk once
        if (enumerable is ICollection<T> collection)
        {
            int count = collection.Count;
            if ((uint)count == 0)
                return false;

            int target = RandomUtil.Next(0, count);

            var i = 0;
            foreach (T item in collection)
            {
                if (i++ == target)
                {
                    value = item;
                    return true;
                }
            }

            // Should not happen if Count is honest, but keep it safe.
            return false;
        }

        // Reservoir sampling: single pass, no buffering
        var seen = 0;
        foreach (T element in enumerable)
        {
            seen++;
            if (RandomUtil.Next(0, seen) == 0)
                value = element;
        }

        return seen != 0;
    }

    /// <summary>
    /// Determines whether the specified sequence contains any duplicate elements.
    /// </summary>
    /// <returns><see langword="true"/> when the specified sequence contains any duplicate elements; otherwise <see langword="false"/>.</returns>
    [Pure]
    public static bool ContainsDuplicates<T>(this IEnumerable<T>? enumerable)
    {
        if (enumerable is null)
            return false;

        if (enumerable is T[] array)
            return ContainsDuplicatesInSpan<T>(array);

        if (enumerable is List<T> list)
            return ContainsDuplicatesInSpan<T>(CollectionsMarshal.AsSpan(list));

        int count = enumerable.TryGetNonEnumeratedCount(out int c) ? c : -1;

        if (count is 0 or 1)
            return false;

        if (enumerable is HashSet<T> unique && ReferenceEquals(unique.Comparer, EqualityComparer<T>.Default))
            return false;

        if (typeof(T) == typeof(byte) || typeof(T) == typeof(sbyte) || (IsWord<T>() && count >= 64))
            return ContainsRepeatedSmallValue(enumerable);

        var set = count > 1 ? new HashSet<T>(count) : new HashSet<T>();

        foreach (T item in enumerable)
        {
            if (!set.Add(item))
                return true;
        }

        return false;
    }

    private static bool ContainsRepeatedSmallValue<T>(IEnumerable<T> source)
    {
        if (source.GetType() == typeof(Queue<T>))
            return ContainsRepeatedSmallValue<T, Queue<T>.Enumerator>(((Queue<T>)source).GetEnumerator());
        if (source.GetType() == typeof(Stack<T>))
            return ContainsRepeatedSmallValue<T, Stack<T>.Enumerator>(((Stack<T>)source).GetEnumerator());

        return ContainsRepeatedSmallValue<T, IEnumerator<T>>(source.GetEnumerator());
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool ContainsRepeatedSmallValue<T, TEnumerator>(TEnumerator iterator) where TEnumerator : IEnumerator<T>
    {
        ulong[]? rented = null;
        try
        {
            Span<ulong> bits = IsWord<T>()
                ? (rented = ArrayPool<ulong>.Shared.Rent(_wordCount)).AsSpan(0, _wordCount)
                : stackalloc ulong[4];
            bits.Clear();
            while (iterator.MoveNext())
            {
                T current = iterator.Current;
                if (IsWord<T>() ? !MarkWord(rented!, current) : !MarkByte(bits, current))
                    return true;
            }

            return false;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<ulong>.Shared.Return(rented);
            iterator.Dispose();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MarkByte<T>(Span<ulong> bits, T item)
    {
        byte value = typeof(T) == typeof(byte) ? (byte)(object)item! : unchecked((byte)(sbyte)(object)item!);
        ulong mask = 1UL << (value & 63);
        ref ulong word = ref bits[value >> 6];
        if ((word & mask) != 0)
            return false;

        word |= mask;
        return true;
    }

    private static bool ContainsDuplicatesInSpan<T>(ReadOnlySpan<T> items)
    {
        if (items.Length < 2)
            return false;

        if (typeof(T) == typeof(byte) || typeof(T) == typeof(sbyte))
        {
            // More than 256 bytes must repeat a value.
            if (items.Length > 256)
                return true;

            Span<ulong> bits = stackalloc ulong[4];
            bits.Clear();
            foreach (T item in items)
            {
                if (!MarkByte(bits, item))
                    return true;
            }

            return false;
        }

        if (items.Length <= (typeof(T) == typeof(int) ? 4 : 8))
        {
            for (int i = 1; i < items.Length; i++)
            {
                if (items[..i].Contains(items[i]))
                    return true;
            }

            return false;
        }

        if ((typeof(T) == typeof(short) || typeof(T) == typeof(ushort) || typeof(T) == typeof(char)) && items.Length >= 128)
            return ContainsRepeatedWord(items);

        return ContainsDuplicatesByHash(items);
    }

    private const int _wordCount = 65536 / 64;

    private static bool IsWord<T>() => typeof(T) == typeof(short) || typeof(T) == typeof(ushort) || typeof(T) == typeof(char);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MarkWord<T>(ulong[] bits, T item)
    {
        ushort value = typeof(T) == typeof(char) ? (char)(object)item! :
            typeof(T) == typeof(short) ? unchecked((ushort)(short)(object)item!) : (ushort)(object)item!;
        ulong mask = 1UL << (value & 63);
        ref ulong word = ref bits[value >> 6];
        if ((word & mask) != 0)
            return false;
        word |= mask;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool ContainsRepeatedWord<T>(ReadOnlySpan<T> items)
    {
        if (items.Length > 65536 || EqualityComparer<T>.Default.Equals(items[0], items[1]))
            return true;

        ulong[] bits = ArrayPool<ulong>.Shared.Rent(_wordCount);
        try
        {
            Array.Clear(bits, 0, _wordCount);
            foreach (T item in items)
            {
                if (!MarkWord(bits, item))
                    return true;
            }
            return false;
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(bits);
        }
    }

    private static bool ContainsDuplicatesByHash<T>(ReadOnlySpan<T> items)
    {
        // Limit pooled storage to 16 MiB per call. Larger inputs use the framework set.
        if (items.Length > (1 << 20))
            return ContainsDuplicatesWithSet(items);

        // Store one-based bucket heads and link back into the input instead of copying T.
        int bucketCount = (int)BitOperations.RoundUpToPowerOf2((uint)items.Length);
        int required = bucketCount + items.Length * 2;
        int[]? rented = null;
        Span<int> storage = required <= 384 ? stackalloc int[required] : (rented = ArrayPool<int>.Shared.Rent(required));
        try
        {
            Span<int> buckets = storage[..bucketCount];
            buckets.Clear();
            Span<int> hashes = storage.Slice(bucketCount, items.Length);
            Span<int> links = storage[(bucketCount + items.Length)..];
            int shift = 32 - BitOperations.Log2((uint)bucketCount);

            for (int i = 0; i < items.Length; i++)
            {
                T item = items[i];
                int hash = item is null ? 0 :
                    typeof(T) == typeof(string) ? GetStringHash((string)(object)item) : item.GetHashCode();

                // Use the high bits of a multiplicative hash so aligned values spread across buckets.
                int bucket = (int)(unchecked((uint)hash * 2_654_435_769u) >> shift);
                int collisions = 0;
                for (int j = buckets[bucket] - 1; j >= 0; j = links[j])
                {
                    if (hashes[j] == hash && EqualityComparer<T>.Default.Equals(items[j], item))
                        return true;
                    if (typeof(T) == typeof(string) && ++collisions >= 12)
                        return ContainsDuplicatesWithSet(items);
                }

                links[i] = buckets[bucket] - 1;
                hashes[i] = hash;
                buckets[bucket] = i + 1;
            }

            return false;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<int>.Shared.Return(rented);
        }
    }

    private static bool ContainsDuplicatesWithSet<T>(ReadOnlySpan<T> items)
    {
        var seen = new HashSet<T>(items.Length);
        foreach (T item in items)
        {
            if (!seen.Add(item))
                return true;
        }

        return false;
    }

    // Sample long strings before checking full ordinal equality. Repeated samples can
    // occur in structured data, so switch to full hashing if a chain gets long.
    private static int GetStringHash(string text)
    {
        if (text.Length < 12)
            return text.GetHashCode();

        ReadOnlySpan<char> chars = text;
        uint hash = Sample(chars);
        hash = unchecked(hash * 31 + Sample(chars[((chars.Length - 3) / 2)..]));
        hash = unchecked(hash * 31 + Sample(chars[^4..]));
        return unchecked((int)hash ^ text.Length);

        static uint Sample(ReadOnlySpan<char> span)
        {
            ulong block = MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(span));
            return unchecked((uint)block) ^ BitOperations.RotateLeft((uint)(block >> 32), 7);
        }
    }

    /// <summary>
    /// Determines whether the sequence contains any elements that satisfy the specified predicate.
    /// </summary>
    /// <returns><see langword="true"/> when the sequence contains any elements that satisfy the specified predicate; otherwise <see langword="false"/>.</returns>
    [Pure]
    public static bool Contains<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);

        if (source is T[] array)
        {
            for (var i = 0; i < array.Length; i++)
            {
                if (predicate(array[i]))
                    return true;
            }

            return false;
        }

        if (source is List<T> list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (predicate(list[i]))
                    return true;
            }

            return false;
        }

        if (source is IReadOnlyList<T> readOnlyList)
        {
            for (var i = 0; i < readOnlyList.Count; i++)
            {
                if (predicate(readOnlyList[i]))
                    return true;
            }

            return false;
        }

        return ContainsNonIndexed(source, predicate);
    }

    private static bool ContainsNonIndexed<T>(IEnumerable<T> source, Func<T, bool> predicate)
    {
        if (source.GetType() == typeof(Queue<T>))
        {
            foreach (T item in (Queue<T>)source)
                if (predicate(item)) return true;
        }
        else if (source.GetType() == typeof(Stack<T>))
        {
            foreach (T item in (Stack<T>)source)
                if (predicate(item)) return true;
        }
        else if (source.GetType() == typeof(HashSet<T>))
        {
            foreach (T item in (HashSet<T>)source)
                if (predicate(item)) return true;
        }
        else
        {
            foreach (T item in source)
                if (predicate(item)) return true;
        }

        return false;
    }

    /// <summary>
    /// Removes null elements from the specified sequence of items. If the source sequence is null, it returns null.
    /// </summary>
    /// <returns>Removes null elements from the specified sequence of items. If the source sequence is null, it returns null.</returns>
    [Pure]
    [return: NotNullIfNotNull("source")]
    public static IEnumerable<T>? RemoveNulls<T>(this IEnumerable<T?>? source) where T : class
    {
        if (source is null)
            return null;

        return source.Where(static item => item is not null)!;
    }

    /// <summary>
    /// Filters null elements from a nullable sequence and preserves a null source as null.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="source">The source sequence or query.</param>
    /// <returns>A filtered lazy sequence, or null when the source is null.</returns>
    [Pure]
    [return: NotNullIfNotNull("source")]
    public static IEnumerable<T>? RemoveNulls<T>(this IEnumerable<T?>? source) where T : struct
    {
        if (source is null)
            return null;

        if (source is T?[] array)
            return RemoveNullsFromArray(array);
        if (source is List<T?> list)
            return RemoveNullsFromList(list);

        return RemoveNullsNullableStructInternal(source);

        static IEnumerable<T> RemoveNullsFromArray(T?[] array)
        {
            foreach (T? item in array)
                if (item.HasValue)
                    yield return item.GetValueOrDefault();
        }

        static IEnumerable<T> RemoveNullsFromList(List<T?> list)
        {
            foreach (T? item in list)
                if (item.HasValue)
                    yield return item.GetValueOrDefault();
        }
    }

    private static IEnumerable<T> RemoveNullsNullableStructInternal<T>(IEnumerable<T?> source) where T : struct
    {
        foreach (T? item in source)
        {
            if (item.HasValue)
                yield return item.GetValueOrDefault();
        }
    }

    /// <summary>
    /// Attempts to retrieve the count of elements in the specified enumerable without fully enumerating it. This is NOT an actual count, it's a preallocation hint.
    /// </summary>
    /// <remarks>This method uses efficient mechanisms to obtain the count, such as checking for
    /// implementations of <c>ICollection&lt;T&gt;</c>, <c>IReadOnlyCollection&lt;T&gt;</c>, or <c>TryGetNonEnumeratedCount</c>. If the count cannot be
    /// determined without enumeration, the method returns 0 and does not enumerate the collection.</remarks>
    /// <typeparam name="T">The type of elements in the enumerable.</typeparam>
    /// <param name="enumerable">The enumerable collection whose element count is to be determined. Cannot be null.</param>
    /// <returns>The number of elements in the enumerable if the count can be determined without enumeration; otherwise, 0.</returns>
    [Pure, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetNonEnumeratedCount<T>(this IEnumerable<T> enumerable)
    {
        ArgumentNullException.ThrowIfNull(enumerable);
        return enumerable.TryGetNonEnumeratedCount(out int count) ? count : 0;
    }

    /// <summary>
    /// Computes a hash code for an IEnumerable that incorporates the hash codes of all elements
    /// and optionally the runtime identity of the collection instance.
    /// </summary>
    /// <returns>Computes a hash code for an IEnumerable that incorporates the hash codes of all elements and optionally the runtime identity of the collection instance.</returns>
    [Pure]
    public static int GetAggregateHashCode<T>(this IEnumerable<T>? enumerable, bool includeIdentity = true)
    {
        if (enumerable is null)
            return -1;

        var hc = new HashCode();

        if (includeIdentity)
            hc.Add(RuntimeHelpers.GetHashCode(enumerable));

        if (enumerable is T[] array)
        {
            foreach (T item in array)
                hc.Add(item);
        }
        else if (enumerable is List<T> list)
        {
            foreach (T item in list)
                hc.Add(item);
        }
        else
            AddNonIndexed(ref hc, enumerable);

        return hc.ToHashCode();
    }

    private static void AddNonIndexed<T>(ref HashCode hc, IEnumerable<T> enumerable)
    {
        if (enumerable.GetType() == typeof(Queue<T>))
        {
            foreach (T item in (Queue<T>)enumerable)
                hc.Add(item);
        }
        else if (enumerable.GetType() == typeof(Stack<T>))
        {
            foreach (T item in (Stack<T>)enumerable)
                hc.Add(item);
        }
        else if (enumerable.GetType() == typeof(HashSet<T>))
        {
            foreach (T item in (HashSet<T>)enumerable)
                hc.Add(item);
        }
        else
        {
            foreach (T item in enumerable)
                hc.Add(item);
        }
    }

    /// <summary>
    /// Flattens and returns a collection of recursive children. Preserves underlying references even though it's a new list.
    /// </summary>
    /// <returns>Flattens and returns a collection of recursive children. Preserves underlying references even though it's a new list.</returns>
    [Pure]
    [return: NotNullIfNotNull("enumerable")]
    public static List<T>? ToFlattenedFromRecursive<T>(this IEnumerable<T>? enumerable, Func<T, IEnumerable<T>?> childSelector)
    {
        if (enumerable is null)
            return null;

        ArgumentNullException.ThrowIfNull(childSelector);

        int estimatedCapacity = enumerable is ICollection<T> c ? c.Count : enumerable is IReadOnlyCollection<T> rc ? rc.Count : 16;

        var result = new List<T>(estimatedCapacity);

        result.AddRange(enumerable);

        // The accumulated result also holds the pending breadth-first traversal.
        for (var index = 0; index < result.Count; index++)
        {
            T current = result[index];

            IEnumerable<T>? children = childSelector(current);
            if (children is null)
                continue;

            result.AddRange(children);
        }

        return result;
    }

    /// <summary>
    /// Flattens a tree using a compiled selector cached for the lifetime of the expression.
    /// </summary>
    /// <returns>The nodes in breadth-first order, or null for a null source.</returns>
    [Pure]
    [return: NotNullIfNotNull("enumerable")]
    public static List<T>? ToFlattenedFromRecursiveExpr<T>(this IEnumerable<T>? enumerable, Expression<Func<T, IEnumerable<T>?>> childCollection)
    {
        if (enumerable is null)
            return null;

        ArgumentNullException.ThrowIfNull(childCollection);

        var selector = (Func<T, IEnumerable<T>?>)_selectors.GetValue(childCollection, static expression => expression.Compile());
        return enumerable.ToFlattenedFromRecursive(selector);
    }

    /// <summary>
    /// Lazily yields the elements for which the asynchronous predicate returns true.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="source">The source sequence or query.</param>
    /// <param name="filter">The asynchronous predicate evaluated for each element.</param>
    /// <param name="cancellationToken">Signals that the asynchronous operation should stop.</param>
    /// <returns>An asynchronous sequence containing accepted elements.</returns>
    [Pure]
    public static async IAsyncEnumerable<T> WhereAsync<T>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<bool>> filter,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filter);

        if (cancellationToken.IsCancellationRequested)
            yield break;

        foreach (T item in source)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            bool include;
            try
            {
                Task<bool> task = filter(item, cancellationToken);
                include = task.IsCompletedSuccessfully
                    ? task.Result
                    : await task.NoSync();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (include)
                yield return item;
        }
    }

    /// <summary>
    /// Lazily yields the elements for which the asynchronous predicate returns true.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="source">The source sequence or query.</param>
    /// <param name="filter">The asynchronous predicate evaluated for each element.</param>
    /// <param name="cancellationToken">Signals that the asynchronous operation should stop.</param>
    /// <returns>An asynchronous sequence containing accepted elements.</returns>
    public static async IAsyncEnumerable<T> WhereAsync<T>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, ValueTask<bool>> filter,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filter);

        if (cancellationToken.IsCancellationRequested)
            yield break;

        foreach (T item in source)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            bool include;
            try
            {
                ValueTask<bool> task = filter(item, cancellationToken);
                include = task.IsCompletedSuccessfully
                    ? task.Result
                    : await task.NoSync();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (include)
                yield return item;
        }
    }

    /// <summary>
    /// Lazily yields elements accepted by the asynchronous predicate and propagates predicate failures to the consumer.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="source">The source sequence or query.</param>
    /// <param name="filter">The asynchronous predicate evaluated for each element.</param>
    /// <param name="cancellationToken">Signals that the asynchronous operation should stop.</param>
    /// <returns>An asynchronous sequence containing accepted elements.</returns>
    [Pure]
    public static async IAsyncEnumerable<T> WhereAsyncOrThrow<T>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, Task<bool>> filter,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (T item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Task<bool> task = filter(item, cancellationToken);
            bool include = task.IsCompletedSuccessfully
                ? task.Result
                : await task.NoSync();

            if (include)
                yield return item;
        }
    }

    /// <summary>
    /// Lazily yields elements accepted by the asynchronous predicate and propagates predicate failures to the consumer.
    /// </summary>
    /// <typeparam name="T">The sequence element or result type.</typeparam>
    /// <param name="source">The source sequence or query.</param>
    /// <param name="filter">The asynchronous predicate evaluated for each element.</param>
    /// <param name="cancellationToken">Signals that the asynchronous operation should stop.</param>
    /// <returns>An asynchronous sequence containing accepted elements.</returns>
    [Pure]
    public static async IAsyncEnumerable<T> WhereAsyncOrThrow<T>(
        this IEnumerable<T> source,
        Func<T, CancellationToken, ValueTask<bool>> filter,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (T item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ValueTask<bool> task = filter(item, cancellationToken);
            bool include = task.IsCompletedSuccessfully
                ? task.Result
                : await task.NoSync();

            if (include)
                yield return item;
        }
    }
}
