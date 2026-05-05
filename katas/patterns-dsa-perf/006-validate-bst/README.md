---
id: patterns-dsa-perf/006-validate-bst
title: "Validate that a binary tree is a BST — and explain why the obvious recursion is wrong"
topic: patterns-dsa-perf
subtopic: trees
difficulty: mid
companies: []
tags: [tree, bst, traversal, recursion]
estimated_minutes: 20
---

## Problem

A candidate writes this in 30 seconds:

```csharp
bool IsBst(TreeNode? n)
{
    if (n is null) return true;
    if (n.Left  is not null && n.Left.Value  >= n.Value) return false;
    if (n.Right is not null && n.Right.Value <= n.Value) return false;
    return IsBst(n.Left) && IsBst(n.Right);
}
```

Looks reasonable. Walk through this tree:

```text
        5
       / \
      3   8
         / \
        1   9
```

The function returns `true`. Is it correct? If not, fix it. Then handle the boundary case where node values include `int.MinValue` / `int.MaxValue`.

## Clarifying Questions

- Strict BST (`left < root < right`) or non-strict (`left ≤ root ≤ right`)? Most interview formulations are strict.
- What's the value type — `int`, `long`, generic `T : IComparable`? Affects how you encode the bounds.
- Tree depth — do we care about stack overflow on degenerate inputs? Suggests iterative.
- Are duplicates allowed anywhere? If yes, the comparison flips at one side.

## Solution

```csharp
public static bool IsValid(TreeNode? root) => Bounded(root, long.MinValue, long.MaxValue);

private static bool Bounded(TreeNode? node, long lo, long hi)
{
    if (node is null) return true;
    if (node.Value <= lo || node.Value >= hi) return false;
    return Bounded(node.Left, lo, node.Value)
        && Bounded(node.Right, node.Value, hi);
}
```

Iterative inorder version (for the senior interviewer who asks "without recursion?"):

```csharp
public static bool IsValidInorder(TreeNode? root)
{
    var stack = new Stack<TreeNode>();
    var current = root;
    long previous = long.MinValue;

    while (current is not null || stack.Count > 0)
    {
        while (current is not null) { stack.Push(current); current = current.Left; }
        current = stack.Pop();

        if (current.Value <= previous) return false;
        previous = current.Value;

        current = current.Right;
    }
    return true;
}
```

## Walkthrough

The naive version checks each node against its **immediate children**. That's a *local* property. BST is a *global* property: every node in the left subtree must be less than the root — including grandchildren and great-grandchildren.

```text
        5            local check at 5:  Left=3 < 5  ✓   Right=8 > 5  ✓
       / \           local check at 8:  Left=1 < 8  ✓   Right=9 > 8  ✓
      3   8          → naive returns true
         / \         but inorder traversal yields 3, 5, 1, 8, 9
        1   9        → not sorted → not a BST
```

The fix is to thread the *valid range* downward. At the root, the value can be anything (`-∞ < x < +∞`). At the left child, the upper bound becomes the root. At the right child, the lower bound becomes the root. As you descend, the window narrows.

```text
                          (-∞, +∞)
                              5
                          /       \
              (-∞, 5)                (5, +∞)
                3                       8
              /   \                  /     \
        (-∞, 3) (3, 5)        (5, 8)       (8, +∞)
                                 1   ← 1 ∉ (5, 8) → REJECT
                                       9
```

Why `long` bounds when values are `int`? Because the recursion compares `node.Value <= lo`. If `lo == int.MinValue` and a valid node's value *equals* `int.MinValue`, you'd reject incorrectly. Widening to `long` gives slack on both ends — `long.MinValue < int.MinValue < long.MaxValue` strictly.

The iterative inorder version exploits a property of BSTs: **inorder traversal of a valid BST produces a strictly ascending sequence**. So instead of carrying bounds, you walk inorder and check each value against its predecessor. Same O(n) time, O(h) space, but uses a heap-allocated stack instead of the call stack — survives deep/skewed trees that would blow recursion.

## Tradeoffs

- **Bounded recursion** is the cleanest mental model and what interviewers expect first. O(h) call-stack depth — fine for balanced trees, dangerous for skewed (e.g., insert-sorted data without rebalancing produces a linked list of depth N).
- **Iterative inorder** decouples from the call stack and is easier to early-exit on the first violation. Slight constant-factor overhead from `Stack<TreeNode>` allocation.
- **Inorder-collect-then-check** (build a List<int> via inorder, then verify it's sorted) is correct but allocates O(n) extra memory and can't early-exit cleanly. Skip it unless the interviewer specifically asks for it.
- **Generic `T : IComparable<T>`** generalises but loses the natural `long.MinValue` sentinel. Use `(T value, bool present)` tuples for bounds, or carry `T?` if `T` is reference-shaped.

## Alternatives

1. **In-order using Morris traversal.** O(n) time, O(1) space — temporarily mutates `Right` pointers to thread the tree, restores them on the way back. Fastest in space but mutates the input, which is awkward for a `IsValid` function.
2. **Carry-bounds with `T?` instead of `long`.** Works for any comparable type. Uses `null` sentinels for ±∞.
3. **Yield-return inorder.** Implement `IEnumerable<int> InOrder(TreeNode root)` and check `inorder.Zip(inorder.Skip(1), (a, b) => a < b).All(x => x)`. Clean LINQ but allocates iterator state and cannot early-exit until the first false.

## Follow-up Questions

- How would you adapt this to support `T : IComparable<T>` without losing the bounds idiom?
- The interviewer says "the tree has 50 million nodes". What changes? (Hint: recursion depth.)
- How would you write a *generator* that yields BST violations rather than just a bool?
- If duplicates are allowed on the left side, what changes? (Strict `<` becomes `≤` on one branch.)
- Why does the iterative version use `long previous = long.MinValue` instead of a nullable bool flag?

## Common Mistakes

- The "local check" bug above. Most common interview wrong-answer.
- `int.MinValue` and `int.MaxValue` as bounds when values can include them — false negative on a tree containing those values.
- Comparing only against the parent's value (forgetting to track the *narrower* of parent's bound and grandparent's bound).
- Using a single mutable `previous` field across recursive calls in a way that breaks for non-DFS traversal orders. (The carry-bounds version sidesteps this entirely.)
- Missing the `<=` vs `<` distinction on duplicates. If the spec is "no duplicates", use strict `<`; the test should cover `[5, 5]`.
