namespace Strata.Css;

internal static class SelectorMatcher
{
    /// <summary>Does <paramref name="node"/> match <paramref name="selector"/>?</summary>
    public static bool Matches(ComplexSelector selector, ITreeNode node, IPseudoClassRegistry pseudos)
        => Matches(selector, node, pseudos, anchor: null);

    /// <summary>
    /// Match right to left with backtracking, as browsers do: when the nearest ancestor (or
    /// sibling) that fits a compound does not lead to a full match, a farther one is tried.
    /// The failure kinds prune the search (WebKit/Blink's SelectorChecker): a part that ran out
    /// of ancestors fails "completely" — no farther ancestor can help — and one that ran out of
    /// siblings fails "all siblings" — only a farther ancestor can help. The walk keeps its own
    /// stack, so a selector with any number of compounds cannot overflow the call stack.
    /// </summary>
    /// <param name="selector">The compiled selector, subject first.</param>
    /// <param name="node">The candidate subject.</param>
    /// <param name="pseudos">Simple pseudo-class predicates.</param>
    /// <param name="anchor">The element a <c>:has()</c> relative selector is anchored at; the
    /// <see cref="CompoundSelector.Anchor"/> part matches only it.</param>
    private static bool Matches(ComplexSelector selector, ITreeNode node, IPseudoClassRegistry pseudos, ITreeNode? anchor)
        => MatchesFrom(selector, 0, node, pseudos, anchor);

    /// <summary>Does <paramref name="node"/> match <c>Parts[level]</c> and, from there, the rest
    /// of the selector to the left?</summary>
    private static bool MatchesFrom(ComplexSelector selector, int level, ITreeNode node, IPseudoClassRegistry pseudos, ITreeNode? anchor)
    {
        if (!MatchCompound(selector.Parts[level], node, pseudos, anchor))
        {
            return false;
        }

        if (selector.Combinators.Length == level)
        {
            return true;
        }

        // One frame stack per thread, shared by nested calls (:is/:not/:has re-enter here): each
        // call works above the depth it found and leaves the stack as it found it, so matching
        // allocates nothing per node.
        var frames = t_frames ??= new List<Frame>();
        var bottom = frames.Count;
        frames.Add(new Frame(level, node));

        // Inside a cascade, "does some ancestor match the rest of the selector" is memoised per
        // ancestor, so a descendant combinator costs O(1) amortised instead of a walk to the
        // root per candidate. Under :has() the rest may name the anchor, so the memo is kept per
        // anchor. Not nested too deep (each memo lookup may re-enter here one level further left).
        var scope = t_memoDepth < MaxMemoDepth ? TreeQueryScope.Current : null;

        // Under :has() every compound of a relative selector lies in the anchor's subtree or
        // among its later siblings' subtrees, so no ancestor walk need go above the anchor's
        // parent: stopping there keeps a walk to the depth below the anchor.
        var stop = anchor?.Parent;
        try
        {
            var result = Outcome.Matches;
            var haveResult = false;
            while (frames.Count > bottom)
            {
                var top = frames.Count - 1;
                var f = frames[top];
                var combinator = selector.Combinators[f.Level];

                if (haveResult)
                {
                    haveResult = false;
                    var done = combinator switch
                    {
                        Combinator.Descendant => result is Outcome.Matches or Outcome.FailsCompletely,
                        Combinator.GeneralSibling => result is not Outcome.FailsLocally,
                        _ => true, // child and adjacent sibling: one candidate only
                    };
                    if (done)
                    {
                        frames.RemoveAt(top);
                        haveResult = true;
                        continue;
                    }
                }

                // Next candidate for Parts[Level + 1].
                var next = selector.Parts[f.Level + 1];
                ITreeNode? candidate = null;
                var compoundChecked = false;
                switch (combinator)
                {
                    case Combinator.Descendant when scope is not null:
                        // One question, answered from the memo: the frames below already
                        // matched, so an ancestor matching the rest completes the selector, and
                        // none means no farther candidate below can help either (a farther
                        // ancestor or a sibling has a subset of these ancestors).
                        if (AncestorMatches(selector, f.Level + 1, f.Node.Parent, pseudos, scope, anchor, stop))
                        {
                            return true;
                        }

                        frames.RemoveAt(top);
                        result = Outcome.FailsCompletely;
                        haveResult = true;
                        continue;
                    case Combinator.Descendant:
                        candidate = Above((f.Cursor ?? f.Node).Parent, stop);
                        break;
                    case Combinator.Child:
                        candidate = f.Started ? null : Above(f.Node.Parent, stop);
                        break;
                    case Combinator.AdjacentSibling:
                        if (!f.Started && TryLocate(f.Node, out var adjacent, out var adjacentIndex) && adjacentIndex > 0)
                        {
                            candidate = adjacent[adjacentIndex - 1];
                        }

                        break;
                    case Combinator.GeneralSibling:
                        candidate = NextPreviousSibling(ref f, next, pseudos, anchor);
                        compoundChecked = true;
                        break;
                }

                f.Started = true;
                f.Cursor = candidate;
                frames[top] = f;

                if (candidate is null)
                {
                    frames.RemoveAt(top);
                    result = combinator switch
                    {
                        Combinator.Descendant or Combinator.Child => Outcome.FailsCompletely,
                        _ => Outcome.FailsAllSiblings,
                    };
                    haveResult = true;
                    continue;
                }

                if (!compoundChecked && !MatchCompound(next, candidate, pseudos, anchor))
                {
                    result = Outcome.FailsLocally;
                    haveResult = true;
                    continue;
                }

                if (f.Level + 1 == selector.Combinators.Length)
                {
                    return true;
                }

                frames.Add(new Frame(f.Level + 1, candidate));
            }

            return haveResult && result == Outcome.Matches;
        }
        finally
        {
            frames.RemoveRange(bottom, frames.Count - bottom);
        }
    }

    [ThreadStatic]
    private static List<Frame>? t_frames;

    [ThreadStatic]
    private static int t_memoDepth;

    private const int MaxMemoDepth = 64;

    /// <summary>
    /// Does <paramref name="start"/> or one of its ancestors match <c>Parts[level]</c> and the
    /// rest of the selector to the left? Memoised in the scope per (selector, level, node): the
    /// walk up stops at the first node that matches or whose answer is known, and records the
    /// answer for every node it passed, so across a cascade each node is asked once per level.
    /// </summary>
    private static bool AncestorMatches(
        ComplexSelector selector, int level, ITreeNode? start, IPseudoClassRegistry pseudos, TreeQueryScope scope, ITreeNode? anchor, ITreeNode? stop)
    {
        // Under :has() the answer depends on the anchor too.
        var key = anchor is null ? selector.LevelKey(level) : (selector.LevelKey(level), anchor);
        var found = false;
        List<MemoCell>? passed = null;
        for (var cursor = Above(start, stop); cursor is not null; cursor = Above(cursor.Parent, stop))
        {
            var cell = scope.GetOrAdd(key, cursor, NewCell);
            if (cell.State != MemoCell.Unknown)
            {
                found = cell.State == MemoCell.Yes;
                break;
            }

            (passed ??= new List<MemoCell>()).Add(cell);

            t_memoDepth++;
            try
            {
                found = MatchesFrom(selector, level, cursor, pseudos, anchor);
            }
            finally
            {
                t_memoDepth--;
            }

            if (found)
            {
                break;
            }
        }

        if (passed is not null)
        {
            var state = found ? MemoCell.Yes : MemoCell.No;
            foreach (var cell in passed)
            {
                cell.State = state;
            }
        }

        return found;
    }

    /// <summary><paramref name="node"/>, or <see langword="null"/> once a walk up reaches
    /// <paramref name="stop"/> (the parent of a <c>:has()</c> anchor; null outside one).</summary>
    private static ITreeNode? Above(ITreeNode? node, ITreeNode? stop)
        => node is null || (stop is not null && (ReferenceEquals(node, stop) || node.Equals(stop))) ? null : node;

    private static readonly Func<MemoCell> NewCell = static () => new MemoCell();

    /// <summary>A memoised yes/no answer in a <see cref="TreeQueryScope"/>.</summary>
    private sealed class MemoCell
    {
        public const byte Unknown = 0;
        public const byte Yes = 1;
        public const byte No = 2;

        public byte State;
    }

    private enum Outcome
    {
        Matches,
        FailsLocally,
        FailsAllSiblings,
        FailsCompletely,
    }

    /// <summary>
    /// One combinator being resolved: <see cref="Node"/> matched <c>Parts[Level]</c>, and
    /// candidates for <c>Parts[Level + 1]</c> are being tried.
    /// </summary>
    private struct Frame(int level, ITreeNode node)
    {
        public readonly int Level = level;
        public readonly ITreeNode Node = node;
        public ITreeNode? Cursor;
        public bool Started;
        public IReadOnlyList<ITreeNode>? Siblings;
        public int[]? Nearest;
        public int Position;
    }

    /// <summary>The next earlier sibling (nearest first) that matches <paramref name="compound"/>.</summary>
    private static ITreeNode? NextPreviousSibling(ref Frame f, CompoundSelector compound, IPseudoClassRegistry pseudos, ITreeNode? anchor)
    {
        if (!f.Started)
        {
            if (!TryLocate(f.Node, out var siblings, out var index) || index == 0)
            {
                return null;
            }

            f.Siblings = siblings;
            f.Position = index;
            var scope = TreeQueryScope.Current;
            if (scope is not null && !compound.IsAnchor)
            {
                // Inside a cascade every sibling asks the same question of the same list: answer
                // it for all of them in one pass ("nearest sibling at or before i matching").
                f.Nearest = scope.GetOrAdd(compound, f.Node.Parent!, () => NearestMatches(siblings, compound, pseudos));
            }
        }

        if (f.Nearest is not null)
        {
            var at = f.Position > 0 ? f.Nearest[f.Position - 1] : -1;
            f.Position = Math.Max(at, 0);
            return at < 0 ? null : f.Siblings![at];
        }

        for (var i = f.Position - 1; i >= 0; i--)
        {
            if (MatchCompound(compound, f.Siblings![i], pseudos, anchor))
            {
                f.Position = i;
                return f.Siblings[i];
            }
        }

        f.Position = 0;
        return null;
    }

    /// <summary>
    /// A node's position among its inclusive siblings. A node without a parent is the only
    /// one (Selectors 4 §13.3: the tree-structural pseudo-classes need no parent).
    /// </summary>
    internal static bool TryPosition(ITreeNode node, out int index, out int count)
    {
        if (node.Parent is null)
        {
            index = 0;
            count = 1;
            return true;
        }

        if (TreeQueryScope.TryLocate(node, out var siblings, out index))
        {
            count = siblings.Count;
            return true;
        }

        count = 0;
        return false;
    }

    private static bool TryLocate(ITreeNode node, out IReadOnlyList<ITreeNode> siblings, out int index)
        => TreeQueryScope.TryLocate(node, out siblings, out index);

    private static bool MatchCompound(CompoundSelector compound, ITreeNode node, IPseudoClassRegistry pseudos, ITreeNode? anchor = null)
    {
        if (compound.IsAnchor)
        {
            return anchor is not null && (ReferenceEquals(node, anchor) || node.Equals(anchor));
        }

        if (!compound.IsUniversal && compound.Kind is not null
            && !string.Equals(compound.Kind, node.Kind, StringComparison.Ordinal)
            && !MatchesKindHierarchy(compound.Kind, node))
        {
            return false;
        }

        if (compound.Id is not null && !string.Equals(compound.Id, node.Id, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var cls in compound.Classes)
        {
            if (!node.Classes.Contains(cls))
            {
                return false;
            }
        }

        foreach (var attr in compound.Attributes)
        {
            if (!MatchAttribute(attr, node))
            {
                return false;
            }
        }

        foreach (var pred in compound.TypedPredicates)
        {
            if (!pred.Evaluate(node.Underlying))
            {
                return false;
            }
        }

        foreach (var p in compound.Pseudos)
        {
            if (!MatchPseudo(p, node, pseudos))
            {
                return false;
            }
        }

        return true;
    }

    // A type selector matches a node not only by its primary Kind but by any entry in its
    // IKindHierarchy chain, so a base-type rule (FileSystemInfo) covers every derived kind
    // (FileInfo, DirectoryInfo). Nodes that don't implement IKindHierarchy keep exact-Kind-only
    // matching — the fast path above already returned on the primary-Kind compare for them.
    private static bool MatchesKindHierarchy(string kind, ITreeNode node)
    {
        if (node is not IKindHierarchy hierarchy)
        {
            return false;
        }

        var chain = hierarchy.KindHierarchy;
        for (var i = 0; i < chain.Count; i++)
        {
            if (string.Equals(kind, chain[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchPseudo(PseudoEntry pseudo, ITreeNode node, IPseudoClassRegistry pseudos)
        => pseudo switch
        {
            SimplePseudo sp => pseudos.Test(sp.Name, node),
            NotPseudo np => !AnyMatchOf(np.Inner, node, pseudos),
            IsPseudo ip => AnyMatchOf(ip.Inner, node, pseudos),
            WherePseudo wp => AnyMatchOf(wp.Inner, node, pseudos),
            HasPseudo hp => HasMatch(hp.Inner, node, pseudos),
            NthPseudo nth => MatchNth(nth, node),
            _ => false,
        };

    private static bool AnyMatchOf(ComplexSelector[] selectors, ITreeNode node, IPseudoClassRegistry pseudos)
    {
        foreach (var s in selectors)
        {
            if (Matches(s, node, pseudos))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>:has()</c>: does any relative selector match some element when anchored at
    /// <paramref name="node"/>? Only the elements a relative selector can reach are visited:
    /// descendants for a leading <c>&gt;</c> or descendant combinator, later siblings (and
    /// their descendants, if the selector goes down from them) for <c>+</c> and <c>~</c>; a
    /// selector that only goes down by <c>&gt;</c> stops at that depth. The walk is iterative,
    /// so a deep subtree cannot overflow the stack.
    /// </summary>
    private static bool HasMatch(ComplexSelector[] relatives, ITreeNode node, IPseudoClassRegistry pseudos)
    {
        foreach (var relative in relatives)
        {
            if (HasMatch(relative, node, pseudos))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasMatch(ComplexSelector relative, ITreeNode anchor, IPseudoClassRegistry pseudos)
    {
        // Inside a scope the answer for (relative selector, anchor) is memoised: it depends only
        // on the tree. Without it, :has() nested in :has() re-walks each subtree once per outer
        // candidate, O(nodes^k) for k levels; with it, each level walks each subtree once.
        if (TreeQueryScope.Current is { } memoScope)
        {
            var cell = memoScope.GetOrAdd(relative, anchor, NewCell);
            if (cell.State == MemoCell.Unknown)
            {
                cell.State = HasMatchUncached(relative, anchor, pseudos) ? MemoCell.Yes : MemoCell.No;
            }

            return cell.State == MemoCell.Yes;
        }

        return HasMatchUncached(relative, anchor, pseudos);
    }

    private static bool HasMatchUncached(ComplexSelector relative, ITreeNode anchor, IPseudoClassRegistry pseudos)
    {
        var combinators = relative.Combinators;
        var leading = combinators[^1];

        // ':has(x)' with one compound: does any descendant match x? Its answer for a subtree
        // does not depend on the anchor, so inside a cascade it is memoised per node, and
        // testing every ancestor of a deep node costs O(subtree) once rather than per ancestor.
        if (combinators.Length == 1 && leading == Combinator.Descendant
            && !relative.Parts[0].IsAnchor && TreeQueryScope.Current is { } scope)
        {
            return SubtreeHas(relative.Parts[0], anchor, pseudos, scope);
        }

        var siblingsFirst = leading is Combinator.AdjacentSibling or Combinator.GeneralSibling;

        // How far down the subject can be: the number of '>' steps, unless a descendant
        // combinator lets it be anywhere below.
        var maxDepth = 0;
        foreach (var c in combinators)
        {
            if (c == Combinator.Descendant)
            {
                maxDepth = int.MaxValue;
                break;
            }

            if (c == Combinator.Child)
            {
                maxDepth++;
            }
        }

        var pending = new Stack<(ITreeNode Node, int Depth)>();
        if (siblingsFirst)
        {
            if (!TryLocate(anchor, out var siblings, out var index))
            {
                return false;
            }

            // ':has(+ x)' can only be the next sibling; any longer selector may reach further.
            var last = leading == Combinator.AdjacentSibling && combinators.Length == 1
                ? Math.Min(index + 1, siblings.Count - 1)
                : siblings.Count - 1;
            for (var i = last; i > index; i--)
            {
                pending.Push((siblings[i], 0));
            }
        }
        else
        {
            PushChildren(pending, anchor, 1);
        }

        while (pending.Count > 0)
        {
            var (candidate, depth) = pending.Pop();
            if (Matches(relative, candidate, pseudos, anchor))
            {
                return true;
            }

            if (depth < maxDepth)
            {
                PushChildren(pending, candidate, depth + 1);
            }
        }

        return false;
    }

    /// <summary>
    /// Does a proper descendant of <paramref name="anchor"/> match <paramref name="compound"/>?
    /// Memoised per node as "it or a descendant matches", stopping at the first match. The walk
    /// keeps its own stack, so a deep subtree cannot overflow the call stack.
    /// </summary>
    private static bool SubtreeHas(CompoundSelector compound, ITreeNode anchor, IPseudoClassRegistry pseudos, TreeQueryScope scope)
    {
        var key = compound.SubtreeKey;

        // Frames: a node whose own compound test failed, and how far through its children.
        var frames = new Stack<(MemoCell Cell, IReadOnlyList<ITreeNode> Children, int Next)>();
        frames.Push((new MemoCell(), ChildrenOf(anchor), 0)); // the anchor itself is not a candidate
        var childResult = false;
        while (true)
        {
            var (cell, children, next) = frames.Pop();
            if (childResult || next == children.Count)
            {
                // Settled: a child's subtree matched, or none did.
                cell.State = childResult ? MemoCell.Yes : MemoCell.No;
                if (frames.Count == 0)
                {
                    return childResult;
                }

                continue; // childResult carries to the parent frame
            }

            frames.Push((cell, children, next + 1));
            var child = children[next];
            var childCell = scope.GetOrAdd(key, child, NewCell);
            if (childCell.State != MemoCell.Unknown)
            {
                childResult = childCell.State == MemoCell.Yes;
                continue;
            }

            if (MatchCompound(compound, child, pseudos))
            {
                childCell.State = MemoCell.Yes;
                childResult = true;
                continue;
            }

            frames.Push((childCell, ChildrenOf(child), 0));
            childResult = false;
        }
    }

    private static IReadOnlyList<ITreeNode> ChildrenOf(ITreeNode node)
        => node.Children as IReadOnlyList<ITreeNode> ?? node.Children.ToArray();

    private static void PushChildren(Stack<(ITreeNode, int)> pending, ITreeNode node, int depth)
    {
        // Push in reverse so children are visited in document order.
        var children = node.Children as IReadOnlyList<ITreeNode> ?? node.Children.ToArray();
        for (var i = children.Count - 1; i >= 0; i--)
        {
            pending.Push((children[i], depth));
        }
    }

    private static bool MatchNth(NthPseudo nth, ITreeNode node)
    {
        int position, count;
        var located = nth.OfType
            ? TryTypePosition(node, out position, out count)
            : TryPosition(node, out position, out count);
        if (!located)
        {
            return false;
        }

        if (nth.FromEnd)
        {
            position = count - 1 - position;
        }

        var index = (long)position + 1;

        // index is 1-based. We want (n-th index satisfies index = a*k + b for some k >= 0).
        var diff = index - nth.B; // long: B may be near int.MinValue
        if (nth.A == 0)
        {
            return diff == 0;
        }

        if (diff % nth.A != 0)
        {
            return false;
        }

        return diff / nth.A >= 0;
    }

    private static bool MatchAttribute(AttributeMatcher attr, ITreeNode node)
    {
        if (!node.TryGetAttribute(attr.Name, out var value))
        {
            // No such attribute: a comparison may still read the typed object, if the host
            // opted into reflection-based [expr] evaluation.
            return attr.Fallback is not null && CssPredicates.IsEnabled && attr.Fallback.Evaluate(node.Underlying);
        }

        if (attr.Op == AttrOp.Exists)
        {
            return true;
        }

        if (attr.Op is AttrOp.GreaterThan or AttrOp.GreaterOrEqual or AttrOp.LessThan or AttrOp.LessOrEqual)
        {
            if (!TryGetNumber(value, out var actual))
            {
                return false;
            }

            var operand = attr.Number!.Value;
            return attr.Op switch
            {
                AttrOp.GreaterThan => actual > operand,
                AttrOp.GreaterOrEqual => actual >= operand,
                AttrOp.LessThan => actual < operand,
                _ => actual <= operand,
            };
        }

        // A boolean reads as JSON/CSS spells it (`true`), and compares equal to PowerShell's
        // `True` too: bool.ToString() alone made [ok=true] never match a JSON true.
        var s = value switch
        {
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value?.ToString(),
        };
        if (s is null)
        {
            return false;
        }

        var expected = attr.Value ?? string.Empty;
        return attr.Op switch
        {
            AttrOp.Equals => string.Equals(s, expected, value is bool ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                || (attr.Number is { } n && TryGetNumber(value, out var v) && v == n),
            // Selectors 4 §6.2: an empty operand makes a substring selector match nothing.
            AttrOp.StartsWith => expected.Length > 0 && s.StartsWith(expected, StringComparison.Ordinal),
            AttrOp.EndsWith => expected.Length > 0 && s.EndsWith(expected, StringComparison.Ordinal),
            AttrOp.Contains => expected.Length > 0 && s.Contains(expected, StringComparison.Ordinal),
            AttrOp.Includes => IncludesWord(s, expected),
            AttrOp.DashMatch => s.StartsWith(expected, StringComparison.Ordinal)
                && (s.Length == expected.Length || s[expected.Length] == '-'),
            _ => false,
        };
    }

    /// <summary>
    /// <c>[attr~=word]</c> (Selectors 4 §6.1): <paramref name="word"/> is one of the value's words,
    /// split at CSS whitespace (space, tab, LF, CR, FF). An empty word, or one containing
    /// whitespace, matches nothing.
    /// </summary>
    private static bool IncludesWord(string value, string word)
    {
        if (word.Length == 0 || word.AsSpan().IndexOfAny(CssWhitespace) >= 0)
        {
            return false;
        }

        var rest = value.AsSpan();
        while (rest.Length > 0)
        {
            var end = rest.IndexOfAny(CssWhitespace);
            var token = end < 0 ? rest : rest[..end];
            if (token.SequenceEqual(word))
            {
                return true;
            }

            if (end < 0)
            {
                break;
            }

            rest = rest[(end + 1)..];
        }

        return false;
    }

    private static readonly System.Buffers.SearchValues<char> CssWhitespace = System.Buffers.SearchValues.Create(" \t\n\r\f");

    /// <summary>
    /// A node's position among its inclusive siblings of the same <see cref="ITreeNode.Kind"/>
    /// (Selectors 4 §13.4: "type" is the element's own name, so a node's kind-hierarchy entries do
    /// not count). Like <see cref="TryPosition"/>, a node without a parent is the only one. Inside
    /// a <see cref="TreeQueryScope"/> each parent's table is built once.
    /// </summary>
    internal static bool TryTypePosition(ITreeNode node, out int index, out int count)
    {
        index = 0;
        count = 1;
        if (node.Parent is null)
        {
            return true;
        }

        if (!TreeQueryScope.TryLocate(node, out var siblings, out var at))
        {
            count = 0;
            return false;
        }

        var scope = TreeQueryScope.Current;
        if (scope is not null)
        {
            var table = scope.GetOrAdd(TypePositionKey, node.Parent, () => TypePositions(siblings));
            index = table[at].Index;
            count = table[at].Count;
            return true;
        }

        index = 0;
        count = 0;
        for (var i = 0; i < siblings.Count; i++)
        {
            if (string.Equals(siblings[i].Kind, node.Kind, StringComparison.Ordinal))
            {
                if (i < at)
                {
                    index++;
                }

                count++;
            }
        }

        return true;
    }

    private static readonly object TypePositionKey = new();

    /// <summary>For each sibling: its index among, and the number of, siblings of its kind.</summary>
    private static (int Index, int Count)[] TypePositions(IReadOnlyList<ITreeNode> siblings)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var table = new (int Index, int Count)[siblings.Count];
        for (var i = 0; i < table.Length; i++)
        {
            var kind = siblings[i].Kind;
            seen.TryGetValue(kind, out var before);
            table[i].Index = before;
            seen[kind] = before + 1;
        }

        for (var i = 0; i < table.Length; i++)
        {
            table[i].Count = seen[siblings[i].Kind];
        }

        return table;
    }

    /// <summary>
    /// Read an attribute value as a number: any CLR numeric type, or text that parses as a
    /// number in the invariant culture. Anything else (null, a date, "n/a") is not a number,
    /// and a comparison against it does not match.
    /// </summary>
    private static bool TryGetNumber(object? value, out double number)
    {
        switch (value)
        {
            case null:
                number = 0;
                return false;
            case double d:
                number = d;
                return !double.IsNaN(d);
            case float f:
                number = f;
                return !float.IsNaN(f);
            case int or long or short or sbyte or byte or uint or ulong or ushort or decimal:
                number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            case string s:
                return double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out number);
            default:
                var text = value is IFormattable formattable
                    ? formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture)
                    : value.ToString();
                return double.TryParse(text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out number);
        }
    }

    private static int[] NearestMatches(IReadOnlyList<ITreeNode> siblings, CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        var nearest = new int[siblings.Count];
        var last = -1;
        for (var i = 0; i < nearest.Length; i++)
        {
            if (MatchCompound(compound, siblings[i], pseudos))
            {
                last = i;
            }

            nearest[i] = last;
        }

        return nearest;
    }
}
