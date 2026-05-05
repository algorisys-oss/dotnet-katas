---
id: patterns-dsa-perf/015-symmetric-tree
title: "Check whether a binary tree is its own mirror image — and explain the two-pointer trick"
topic: patterns-dsa-perf
subtopic: trees
difficulty: mid
companies: []
tags: [tree, recursion, symmetry, traversal]
estimated_minutes: 12
---

## Problem

A tree is **symmetric** if it equals its own mirror image around the root.

```text
       1                       1
      / \                     / \
     2   2                   2   2
    / \ / \                   \   \
   3  4 4  3                   3   3
   ── symmetric ──             ── NOT symmetric ──
```

Most candidates start writing "compare in-order traversal of left to reverse-in-order of right" and hit subtle bugs. There's a cleaner two-pointer recursion. Implement both recursive and iterative versions.

## Clarifying Questions

- Are values used in the comparison, or is structure-only enough?
- Empty tree — symmetric or undefined? (Standard answer: symmetric.)
- Are duplicate values across subtrees a problem? (No — comparison is positional, not multiset-based.)
- Iterative version: BFS or DFS?

## Solution

```csharp
public static bool IsSymmetric(TreeNode? root) =>
    root is null || Mirror(root.Left, root.Right);

private static bool Mirror(TreeNode? a, TreeNode? b)
{
    if (a is null && b is null) return true;
    if (a is null || b is null) return false;
    if (a.Value != b.Value) return false;
    return Mirror(a.Left, b.Right) && Mirror(a.Right, b.Left);
}
```

Iterative form using a queue of pairs:

```csharp
var queue = new Queue<(TreeNode?, TreeNode?)>();
queue.Enqueue((root.Left, root.Right));
while (queue.Count > 0)
{
    var (a, b) = queue.Dequeue();
    if (a is null && b is null) continue;
    if (a is null || b is null) return false;
    if (a.Value != b.Value) return false;
    queue.Enqueue((a.Left, b.Right));     // pair outer with outer
    queue.Enqueue((a.Right, b.Left));     // pair inner with inner
}
return true;
```

## Walkthrough

The two-pointer trick: walk *two* pointers simultaneously — one descending the left subtree, one descending the right. At each step, the left's left-child must mirror the right's right-child, and the left's right-child must mirror the right's left-child.

```text
                    1
                   / \
        a ←──    2     2     ──→ b
                / \   / \
               3   4 4   3
                       
recursion:
  Mirror(2, 2):
    values match
    Mirror(a.Left=3, b.Right=3):     value match → recurse on null/null pair → ok
    Mirror(a.Right=4, b.Left=4):     value match → recurse on null/null pair → ok
  Returns true.
```

The key swap is in the recursive arguments: you pair `a.Left` with `b.Right`, not `b.Left`. That's what makes it a *mirror* check — outer-with-outer, inner-with-inner — instead of a normal "are these subtrees identical?" check.

**Why "convert to in-order and reverse" is fragile.**

```csharp
// fragile approach
var inorder = InOrderList(root.Left);
var reverseInorder = InOrderList(root.Right).AsEnumerable().Reverse();
return inorder.SequenceEqual(reverseInorder);
```

This compares value sequences — but two non-symmetric trees can have the same in-order sequence:

```text
     1                      1
    / \                    / \
   2   2                  2   2
    \   \                  \   /
     3   3                  3 3
```

Both have in-order `[2, 3, 1, 2, 3]` and `[2, 3, 1, 3, 2]` respectively — they differ here, but you can construct examples where they match. Sequence comparison is *necessary but not sufficient*. The structural recursion is correct.

**Iterative form trade-offs.** The queue-based BFS uses heap memory but doesn't blow the stack on deep trees. For a 50M-node skewed tree, recursion fails with `StackOverflowException` — the iterative version survives.

```text
Time complexity:  O(n) — every node visited once
Space complexity:
  Recursive:   O(h) call stack
  Iterative:   O(w) queue, where w is max width
```

For a complete tree, `h = log n` and `w = n/2` — recursive is leaner. For a skewed (linked-list-like) tree, `h = n` and `w = 1` — iterative is leaner.

## Tradeoffs

- **Recursive is cleaner** — the algorithm reads exactly as the property does.
- **Iterative is stack-safe** — necessary for deep or adversarial inputs.
- **Stack-of-pairs vs queue-of-pairs.** Both work. Queue gives BFS (level-order pairing); stack gives DFS. Same answer.
- **Don't compare in-order sequences** unless you store position markers — basic sequence equality is unsound.

## Alternatives

1. **Compare with mirrored copy.** `Mirror(root)` produces a new mirrored tree; `Equal(root, mirror(root))`. Correct but allocates a full tree copy. Useful if you need the mirror anyway.
2. **Hash each subtree** and compare. O(n) per call but allocates per-node hash. Useful for tree equality checks more broadly.
3. **Morris traversal** — O(1) space but mutates pointers temporarily. Awkward for a yes/no check; useful only when you need in-order without recursion AND you can mutate.

## Follow-up Questions

- Modify it to return the *first violating pair* of nodes when not symmetric. How does the structure change?
- For an n-ary tree (k children per node), what's the symmetry check?
- How does this differ from "two trees are identical"? (Pair `a.Left` with `b.Left`, not `b.Right`.)
- What if the tree allows null *anywhere* — can you compute symmetry without null-checking at every step?
- Iteratively check symmetry without a queue or stack. (Hint: requires mutating the tree.)

## Common Mistakes

- Pairing `a.Left` with `b.Left` (and `a.Right` with `b.Right`) — that's the "trees are identical" check, not symmetry.
- Returning `true` when one of the pair is null but not the other.
- Trusting in-order sequence equality. Two non-symmetric trees can produce equal sequences.
- Recursing without the explicit `if (a is null && b is null)` short-circuit — accidentally compares null.Value.
- Iterative version using a single queue holding individual nodes instead of pairs — loses the pairing relationship.
