---
id: patterns-dsa-perf/009-lowest-common-ancestor
title: "Find the lowest common ancestor of two nodes — and explain why the BST version is much faster"
topic: patterns-dsa-perf
subtopic: trees
difficulty: mid
companies: []
tags: [tree, bst, recursion, lca]
estimated_minutes: 15
---

## Problem

Given a tree and two node references `p` and `q`, find their lowest common ancestor (LCA): the deepest node that has both `p` and `q` in its subtree.

```text
       6
      / \
     2   8
    / \ / \
   0  4 7  9
     / \
    3   5

LCA(0, 5) = 2
LCA(3, 5) = 4
LCA(2, 8) = 6
LCA(2, 4) = 2  (one is ancestor of the other)
```

Two variants:

1. The tree is a **BST**. Use the ordering. O(h) time, O(1) space.
2. The tree is **arbitrary**. No ordering. O(n) time, O(h) stack.

Both must handle the case where `p` is an ancestor of `q` (or vice versa).

## Clarifying Questions

- BST or general binary tree? Different algorithms.
- Are `p` and `q` guaranteed to exist in the tree?
- Do we receive references to nodes, or values? (Affects equality.)
- Does the tree have parent pointers? If yes, the algorithm becomes "find paths from each up to root, find first common".

## Solution

```csharp
// BST: descend until current.Value lies between p and q (or equals one).
public static TreeNode? InBst(TreeNode? root, int p, int q)
{
    var (lo, hi) = p < q ? (p, q) : (q, p);
    var current = root;
    while (current is not null)
    {
        if (current.Value > hi) current = current.Left;
        else if (current.Value < lo) current = current.Right;
        else return current;
    }
    return null;
}

// General tree: post-order — propagate the found node up.
public static TreeNode? InBinaryTree(TreeNode? root, TreeNode p, TreeNode q)
{
    if (root is null || root == p || root == q) return root;
    var left  = InBinaryTree(root.Left,  p, q);
    var right = InBinaryTree(root.Right, p, q);
    if (left is not null && right is not null) return root;
    return left ?? right;
}
```

## Walkthrough

**BST version.** The BST invariant lets you decide direction at each level: if both target values are smaller than the current node, go left; if both are bigger, go right; otherwise, the current node is the split point — it must be the LCA, because going either direction would skip one of the targets.

```text
Find LCA(3, 5) in:
       6              current=6: both targets (3,5) < 6 → go left
      /
     2                current=2: both > 2 → go right
      \
       4              current=4: 3 ≤ 4 ≤ 5 → split point → LCA
      / \
     3   5
```

This is `O(h)` time. For a balanced BST, `h = log n`. For a degenerate (sorted-insert) BST, `h = n`. Iterative form uses `O(1)` extra space.

**General binary tree.** Without ordering you can't decide direction. Instead, do a post-order DFS. The recursion returns:

- `null` if the subtree contains neither target,
- `p` or `q` if it contains exactly one,
- *the LCA* if it contains both (and the LCA was already found inside this subtree).

The trick is that the moment a node sees both children return non-null, that node *is* the LCA — it's the lowest one that "sees" both targets through its subtrees. If only one child returns non-null, propagate that up; the LCA is somewhere higher.

```text
LCA(7, 4) in:                   p=7 q=4
        3                         post-order:
       / \                        - leaf 7 returns 7
      5   1                       - leaf 4 returns 4
     / \ / \                      - 2 sees {null, 7} → returns 7
    6  2 0  8                     - 5 sees {6's null, 7} → returns 7
       / \   /                    - 8 sees {4, null} → returns 4
      7   0 4                     - 1 sees {0's null, 4} → returns 4
                                  - 3 sees {7, 4} from L,R → returns 3   ← LCA
```

The "ancestor of the other" case falls out: if `p` is an ancestor of `q`, then walking up from `q` we hit `p`, and the recursion at `p` returns `p` directly (the early-exit `if root == p`). The other branch returns `null`. So `p` propagates all the way up — which is correct, since LCA(p, descendant-of-p) = p.

## Tradeoffs

- **BST version is dramatically simpler and faster** when the BST invariant holds. Don't write the general version when the BST one applies.
- **Recursion vs iteration:** the general version's recursion mirrors the algorithm cleanly. An iterative version requires building a parent map (DFS to find `p` and `q`, then walk up sets) — more code, same big-O.
- **Parent pointers** turn this into a linked-list intersection problem: two pointers, advance the longer first to align, then advance both until they meet. O(h) time, O(1) space.
- **Multiple queries** on a static tree: precompute Euler tour + range minimum query (RMQ) for O(1) LCA per query after O(n log n) preprocessing. Only worth it for ≥ ~1000 queries.

## Alternatives

1. **Path-from-root approach.** Find paths to both nodes, then walk both lists in parallel until they diverge. Easy to explain, O(n) time, O(h) extra memory for the path lists.
2. **Tarjan's offline LCA** — for batch queries, with union-find. O((n+q) α(n)) total. Senior-level whiteboard topic.
3. **Eulerian tour + sparse table for RMQ** — O(1) per query, O(n log n) preprocessing. Standard competitive programming.

## Follow-up Questions

- How does the algorithm change if the tree allows duplicate values?
- What if `p` or `q` is not present in the tree? The general version returns the one it found; should it return null instead? How would you know?
- How do you find LCA in a tree with N-ary children (not just binary)?
- The interviewer asks for LCA of *k* nodes, not 2. What changes?
- For a 1-billion-node tree streamed on disk, what algorithm survives?

## Common Mistakes

- Using value equality (`current.Value == p`) when you have node references. Fails on trees with duplicate values.
- Forgetting the "one is ancestor of the other" case. Some implementations explicitly check; the post-order recursion handles it for free.
- Returning the deepest match in BST instead of the split point. Always trace through `LCA(node, itself)` to verify.
- Using BFS for the general case. BFS doesn't give you post-order semantics; you'd need a parent-map approach instead.
- Recursive version blowing stack on degenerate trees. For 50M-node skewed trees, the iterative parent-walk version is required.
