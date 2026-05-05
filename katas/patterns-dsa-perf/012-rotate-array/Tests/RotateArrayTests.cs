using Solution;
using Xunit;

namespace Tests;

public class RotateArrayTests
{
    [Fact]
    public void Rotate_by_three()
    {
        var arr = new[] { 1, 2, 3, 4, 5, 6, 7 };
        RotateArray.RotateInPlace(arr, 3);
        Assert.Equal(new[] { 5, 6, 7, 1, 2, 3, 4 }, arr);
    }

    [Fact]
    public void Rotate_by_zero_is_no_op()
    {
        var arr = new[] { 1, 2, 3 };
        RotateArray.RotateInPlace(arr, 0);
        Assert.Equal(new[] { 1, 2, 3 }, arr);
    }

    [Fact]
    public void Rotate_by_length_is_no_op()
    {
        var arr = new[] { 1, 2, 3, 4 };
        RotateArray.RotateInPlace(arr, 4);
        Assert.Equal(new[] { 1, 2, 3, 4 }, arr);
    }

    [Fact]
    public void Rotate_by_more_than_length_normalises()
    {
        var arr = new[] { 1, 2, 3, 4, 5 };
        RotateArray.RotateInPlace(arr, 7);   // 7 % 5 = 2 → same as rotate by 2
        Assert.Equal(new[] { 4, 5, 1, 2, 3 }, arr);
    }

    [Fact]
    public void Rotate_by_negative_normalises_to_left_rotation()
    {
        var arr = new[] { 1, 2, 3, 4, 5 };
        RotateArray.RotateInPlace(arr, -1);   // -1 → 4 → rotate right by 4 = left by 1
        Assert.Equal(new[] { 2, 3, 4, 5, 1 }, arr);
    }

    [Fact]
    public void Empty_and_single_are_handled()
    {
        var empty = Array.Empty<int>();
        RotateArray.RotateInPlace(empty, 3);
        Assert.Empty(empty);

        var one = new[] { 99 };
        RotateArray.RotateInPlace(one, 5);
        Assert.Equal(new[] { 99 }, one);
    }

    [Fact]
    public void Reverse_method_agrees_with_naive_on_random_inputs()
    {
        var rng = new Random(11);
        for (int trial = 0; trial < 20; trial++)
        {
            int n = rng.Next(0, 12);
            var arr = Enumerable.Range(0, n).ToArray();
            int k = rng.Next(-5, 15);

            var fast = (int[])arr.Clone();
            RotateArray.RotateInPlace(fast, k);

            var slow = RotateArray.RotateOneAtATime(arr, k);

            Assert.Equal(slow, fast);
        }
    }

    [Fact]
    public void Copy_form_does_not_mutate_input()
    {
        var src = new[] { 1, 2, 3, 4, 5 };
        var rotated = RotateArray.RotateCopy(src, 2);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, src);
        Assert.Equal(new[] { 4, 5, 1, 2, 3 }, rotated);
    }
}
