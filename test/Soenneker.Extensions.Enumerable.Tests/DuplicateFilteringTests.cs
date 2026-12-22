using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;

namespace Soenneker.Extensions.Enumerable.Tests;

public sealed class DuplicateFilteringTests
{
    [Test]
    public void Byte_streams_stop_on_the_first_duplicate_and_dispose_the_iterator()
    {
        bool disposed = false;
        IEnumerable<sbyte> Source()
        {
            try
            {
                yield return -128;
                yield return 127;
                yield return -128;
                throw new InvalidOperationException();
            }
            finally
            {
                disposed = true;
            }
        }

        Source().ContainsDuplicates().Should().BeTrue();
        disposed.Should().BeTrue();
        var queue = new Queue<byte>(System.Linq.Enumerable.Range(0, 256).Select(x => (byte)x));
        queue.ContainsDuplicates().Should().BeFalse();
        queue.Enqueue(255);
        queue.ContainsDuplicates().Should().BeTrue();
    }

    [Test]
    public void Large_inputs_cover_the_full_sixteen_bit_domain()
    {
        var numbers = System.Linq.Enumerable.Range(short.MinValue, 65536).Select(x => (short)x).ToArray();
        numbers.ContainsDuplicates().Should().BeFalse();
        numbers[^1] = numbers[0];
        numbers.ContainsDuplicates().Should().BeTrue();

        var letters = System.Linq.Enumerable.Range(0, 65536).Select(x => (char)x).ToList();
        letters.ContainsDuplicates().Should().BeFalse();
        letters.Add('a');
        letters.ContainsDuplicates().Should().BeTrue();
    }

    [Test]
    public void Removing_duplicates_respects_default_equality_even_with_a_custom_set_comparer()
    {
        var source = new HashSet<string>(ReferenceEqualityComparer.Instance) { new string('a', 2), new string('a', 2) };
        source.RemoveDuplicates().Should().Equal("aa");
        source.ContainsDuplicates().Should().BeTrue();

        var unique = new HashSet<int> { 1, 2 };
        unique.RemoveDuplicates().Should().BeSameAs(unique);
        unique.ContainsDuplicates().Should().BeFalse();
    }

    [Test]
    public void Filtering_IsLazy_AndPreservesFirstOccurrences()
    {
        int enumerations = 0;
        IEnumerable<string> Source()
        {
            enumerations++;
            yield return "first";
            yield return "second";
            yield return "first";
        }

        IEnumerable<string> result = Source().RemoveDuplicates();
        enumerations.Should().Be(0);
        result.Should().Equal("first", "second");
        enumerations.Should().Be(1);
        result.Should().Equal("first", "second");
        enumerations.Should().Be(2);
    }

    [Test]
    public void KeyFiltering_PreservesFirstValue_ForNullAndRepeatedKeys()
    {
        (string? Key, int Value)[] source = [(null, 1), ("a", 2), (null, 3), ("a", 4), ("b", 5)];
        source.RemoveDuplicates(item => item.Key).Select(item => item.Value).Should().Equal(1, 2, 5);
    }

    [Test]
    public void NullArguments_AreRejectedBeforeEnumeration()
    {
        Action nullSource = () => ((IEnumerable<string>)null!).RemoveDuplicates();
        Action nullSelector = () => Array.Empty<string>().RemoveDuplicates<string, int>(null!);
        nullSource.Should().Throw<ArgumentNullException>();
        nullSelector.Should().Throw<ArgumentNullException>();
    }

    [Test]
    public void Singleton_DoesNotInvokeKeySelector()
    {
        int[] source = [1];
        source.RemoveDuplicates<int, int>(_ => throw new InvalidOperationException()).Should().BeSameAs(source);
    }

    [Test]
    public void ContainsDuplicates_HandlesNullsAndBothSidesOfTheSmallSequenceThreshold()
    {
        foreach (int size in new[] { 2, 8, 9, 64 })
        {
            string?[] items = System.Linq.Enumerable.Range(0, size).Select(i => i.ToString()).ToArray();
            items[0] = null;
            items.ContainsDuplicates().Should().BeFalse();
            items[^1] = null;
            items.ContainsDuplicates().Should().BeTrue();
            items.ToList().ContainsDuplicates().Should().BeTrue();
        }
    }

    [Test]
    public void Byte_domain_is_unique_until_a_value_repeats()
    {
        byte[] all = System.Linq.Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        all.ContainsDuplicates().Should().BeFalse();
        all.Append((byte)42).ToList().ContainsDuplicates().Should().BeTrue();
        all[^1] = 63;
        all.ContainsDuplicates().Should().BeTrue();
    }

    [Test]
    public void Repeated_string_samples_still_compare_entire_values()
    {
        string[] items = System.Linq.Enumerable.Range(0, 300)
            .Select(i => "common" + i.ToString("D3") + new string('x', 64)).ToArray();
        items.ContainsDuplicates().Should().BeFalse();
        items[5] = new string(items[3].ToCharArray());
        items.ContainsDuplicates().Should().BeTrue();
        items[5] = "different";
        items[^1] = items[0];
        items.ToList().ContainsDuplicates().Should().BeTrue();
    }

    [Test]
    public void Reused_storage_preserves_default_equality_at_size_boundaries()
    {
        foreach (int size in new[] { 8, 9, 127, 128, 129, 255, 256, 257, 1024 })
        {
            int?[] items = System.Linq.Enumerable.Range(0, size).Select(i => (int?)(i << 16)).ToArray();
            items[0] = null;
            items.ContainsDuplicates().Should().BeFalse();
            items[^1] = null;
            items.ContainsDuplicates().Should().BeTrue();
            items[^1] = -1;
            items.ToList().ContainsDuplicates().Should().BeFalse();
        }
    }

    [Test]
    public void Word_queues_and_stacks_detect_repeats_across_the_full_range()
    {
        var queue = new Queue<short>(System.Linq.Enumerable.Range(0, 128).Select(i => (short)(i * 257)));
        queue.Enqueue(short.MinValue);
        queue.ContainsDuplicates().Should().BeFalse();
        queue.Enqueue(short.MinValue);
        queue.ContainsDuplicates().Should().BeTrue();

        var stack = new Stack<ushort>(System.Linq.Enumerable.Range(0, 128).Select(i => (ushort)i));
        stack.Push(ushort.MaxValue);
        stack.ContainsDuplicates().Should().BeFalse();
        stack.Push(0);
        stack.ContainsDuplicates().Should().BeTrue();
    }
}
