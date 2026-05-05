---
id: patterns-dsa-perf/016-serialize-tree
title: "Serialize and deserialize a binary tree — and explain why null sentinels are mandatory"
topic: patterns-dsa-perf
subtopic: trees
difficulty: senior
companies: []
tags: [tree, serialization, recursion, null-sentinel]
estimated_minutes: 25
---

## Problem

Implement a pair of methods that round-trip any binary tree through a string representation:

```csharp
string Serialize(TreeNode? root);
TreeNode? Deserialize(string data);
```

Requirements:

- `Deserialize(Serialize(t))` reconstructs `t` exactly.
- Works for empty trees, single nodes, deeply skewed trees, and balanced trees.
- Handles negative values and `int.MinValue` / `int.MaxValue`.
- Self-delimiting — no length prefix, no external schema.

A common wrong approach: serialise the in-order traversal (`"3,2,1,5,4"` for some tree). Explain why that's not sufficient. Then build a representation that *is*.

## Clarifying Questions

- Pre-order, in-order, or level-order? Pre-order with null sentinels is the easiest.
- What value type? `int`, `string`, `T : ISerializable`?
- Allowed characters? CSV-style works for `int`; `string` values need escaping.
- Streaming or all-at-once? Affects API shape (`Stream` vs `string`).
- Compact or human-readable?

## Solution

Pre-order DFS with `#` as the null sentinel:

```csharp
private const string NullToken = "#";

public static string Serialize(TreeNode? root)
{
    var sb = new StringBuilder();
    SerializeRec(root, sb);
    return sb.ToString();
}

private static void SerializeRec(TreeNode? node, StringBuilder sb)
{
    if (node is null) { sb.Append(NullToken).Append(','); return; }
    sb.Append(node.Value).Append(',');
    SerializeRec(node.Left, sb);
    SerializeRec(node.Right, sb);
}

public static TreeNode? Deserialize(string data)
{
    if (string.IsNullOrEmpty(data)) return null;
    int idx = 0;
    return DeserializeRec(data, ref idx);
}

private static TreeNode? DeserializeRec(string data, ref int idx)
{
    int comma = data.IndexOf(',', idx);
    var token = data.AsSpan(idx, comma - idx);
    idx = comma + 1;
    if (token.SequenceEqual(NullToken)) return null;

    var node = new TreeNode(int.Parse(token));
    node.Left = DeserializeRec(data, ref idx);
    node.Right = DeserializeRec(data, ref idx);
    return node;
}
```

## Walkthrough

**Why in-order alone fails.** Multiple distinct trees produce the same in-order sequence:

```text
     1                  2
      \                /
       2              1
      /                \
     ...              ...

In-order of both: [1, 2, ...]
```

Without knowing where the recursion split, you can't tell which tree produced the sequence. Two distinct structures share one serialisation.

**Why pre-order *with null sentinels* works.** A pre-order traversal emits each non-null node before its children. Adding null markers tells the deserialiser exactly where each subtree ends:

```text
       1
      / \
     2   3
    /     \
   4       5

Pre-order with nulls:  1, 2, 4, #, #, #, 3, #, 5, #, #
                       ↑     ↑              ↑     ↑
                       root  left subtree   null  right subtree
```

The deserialiser walks the tokens left-to-right. For each token: if it's `#`, return null; otherwise create a node, recurse for left, recurse for right. This reconstructs the original structure unambiguously because every node "owns" exactly two child positions in the stream.

```text
Reconstruction trace for "1,2,4,#,#,#,3,#,5,#,#":
  consume "1" → node(1), recurse for left
    consume "2" → node(2), recurse for left
      consume "4" → node(4), recurse for left
        consume "#" → null
      recurse for right
        consume "#" → null
      return node(4)
    recurse for right
      consume "#" → null
    return node(2)
  recurse for right
    consume "3" → node(3), recurse for left
      consume "#" → null
    recurse for right
      consume "5" → node(5), recurse for left
        consume "#" → null
      recurse for right
        consume "#" → null
      return node(5)
    return node(3)
  return node(1)
```

**The unambiguous-ness comes from null sentinels.** Without them, in pre-order alone, you can't tell where each subtree ends — `1, 2, 4, 3, 5` could be many trees.

**Equivalent: level-order with nulls.** LeetCode's `[1,2,3,#,#,4,5]` format uses BFS with null sentinels. Same information density, slightly easier to read for humans, slightly more bookkeeping in code (queue instead of recursion).

**String values need escaping.** If values can contain commas or `#`, the format breaks. Production solutions use:

- Length-prefix per token (`5:hello` for "hello")
- Quote and escape (`"hello,world"` with backslash-escaping)
- Switch to a binary format with explicit field lengths

## Tradeoffs

- **Pre-order + null sentinels** — simplest, smallest, recursion-friendly. Use this unless you have a specific reason not to.
- **Level-order + null sentinels** — easier to debug visually; matches LeetCode notation. Slightly more code (queue + level tracking).
- **Two traversals (pre-order + in-order, or post + in)** — works for trees with *unique values* and no nulls. The null-sentinel version doesn't have those constraints.
- **Binary format (lengths + values)** — smallest on disk, fastest to parse, but unreadable. Right for high-volume serialisation pipelines.

## Alternatives

1. **JSON tree representation** — `{"v": 1, "l": {...}, "r": {...}}` or array form. Trades size for tooling; often the right choice when the consumer is JavaScript/Python/Java.
2. **Protocol Buffers / MessagePack** — binary, schema-aware, fast. Right for cross-service communication.
3. **`System.Text.Json` source generators** — for typed tree models, generate serialisers at build time. AOT-safe.
4. **Path-based encoding** (`L`, `R`, `LL`, `LR`, ...) — encode each value's path from root. Self-delimiting; useful for sparse trees.

## Follow-up Questions

- For an n-ary tree (variable children per node), what changes?
- How do you handle tree with cycles (which is no longer a tree, but a graph)? You need a visited set.
- The interviewer says "make the format streaming". Refactor `Serialize` to write to a `TextWriter` and `Deserialize` to read from a `TextReader`.
- For 1 million nodes, what's the size of the serialised string? How much can you save with binary?
- What if values are `string`? Show the escape-handling.

## Common Mistakes

- Forgetting null sentinels — multiple trees collapse to one string.
- Using a single delimiter that can appear in values (e.g., comma in CSV-of-strings).
- Not handling empty input on the deserialise side — null vs empty-string ambiguity.
- Recursive deserialiser without `ref int idx` — passing strings around and re-parsing each time. O(n²).
- Assuming the input is well-formed. Production code validates and throws on truncated input.
