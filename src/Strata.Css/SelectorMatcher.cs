namespace Strata.Css;

internal static class SelectorMatcher
{
    public static bool Matches(ComplexSelector selector, ITreeNode node, IPseudoClassRegistry pseudos)
    {
        if (!MatchCompound(selector.Parts[0], node, pseudos))
        {
            return false;
        }

        ITreeNode? cursor = node;
        for (var i = 0; i < selector.Combinators.Length; i++)
        {
            var combinator = selector.Combinators[i];
            var next = selector.Parts[i + 1];

            cursor = combinator switch
            {
                Combinator.Child => MatchParent(cursor, next, pseudos),
                Combinator.Descendant => FindAncestor(cursor, next, pseudos),
                Combinator.AdjacentSibling => MatchPrevSibling(cursor, next, pseudos),
                Combinator.GeneralSibling => FindPrevSibling(cursor, next, pseudos),
                _ => null,
            };

            if (cursor is null)
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchCompound(CompoundSelector compound, ITreeNode node, IPseudoClassRegistry pseudos)
    {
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
            HasPseudo hp => HasDescendantMatch(hp.Inner, node, pseudos),
            NthChildPseudo nth => MatchNthChild(nth, node),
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

    private static bool HasDescendantMatch(ComplexSelector relative, ITreeNode node, IPseudoClassRegistry pseudos)
    {
        // Treat :has(relative) as "exists a descendant that matches the inner selector
        // when evaluated with the descendant as the candidate". This is the lenient
        // interpretation per spec §3.1; the strict "relative selector" form (with
        // implicit anchor) is deferred until a real consumer demands it.
        // Iterative pre-order walk, so a deep subtree cannot overflow the stack.
        var pending = new Stack<IEnumerator<ITreeNode>>();
        pending.Push(node.Children.GetEnumerator());
        try
        {
            while (pending.Count > 0)
            {
                var top = pending.Peek();
                if (!top.MoveNext())
                {
                    pending.Pop().Dispose();
                    continue;
                }

                var child = top.Current;
                if (Matches(relative, child, pseudos))
                {
                    return true;
                }

                pending.Push(child.Children.GetEnumerator());
            }

            return false;
        }
        finally
        {
            while (pending.Count > 0)
            {
                pending.Pop().Dispose();
            }
        }
    }

    private static bool MatchNthChild(NthChildPseudo nth, ITreeNode node)
    {
        if (!TreeQueryScope.TryLocate(node, out _, out var position))
        {
            return false;
        }

        var index = position + 1;

        // index is 1-based. We want (n-th index satisfies index = a*k + b for some k >= 0).
        var diff = index - nth.B;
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
            AttrOp.StartsWith => s.StartsWith(expected, StringComparison.Ordinal),
            AttrOp.EndsWith => s.EndsWith(expected, StringComparison.Ordinal),
            AttrOp.Contains => s.Contains(expected, StringComparison.Ordinal),
            _ => false,
        };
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

    private static ITreeNode? MatchParent(ITreeNode? node, CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        var parent = node?.Parent;
        if (parent is null)
        {
            return null;
        }

        return MatchCompound(compound, parent, pseudos) ? parent : null;
    }

    private static ITreeNode? FindAncestor(ITreeNode? node, CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        var cursor = node?.Parent;
        while (cursor is not null)
        {
            if (MatchCompound(compound, cursor, pseudos))
            {
                return cursor;
            }

            cursor = cursor.Parent;
        }

        return null;
    }

    private static ITreeNode? MatchPrevSibling(ITreeNode? node, CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        if (node is null || !TreeQueryScope.TryLocate(node, out var siblings, out var index) || index == 0)
        {
            return null;
        }

        var prev = siblings[index - 1];
        return MatchCompound(compound, prev, pseudos) ? prev : null;
    }

    private static ITreeNode? FindPrevSibling(ITreeNode? node, CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        if (node is null || !TreeQueryScope.TryLocate(node, out var siblings, out var index) || index == 0)
        {
            return null;
        }

        var scope = TreeQueryScope.Current;
        if (scope is not null)
        {
            // Inside a cascade every sibling asks the same question of the same list: answer it
            // for all of them in one pass ("nearest sibling at or before i matching compound").
            var nearest = scope.GetOrAdd(compound, node.Parent!, () => NearestMatches(siblings, compound, pseudos));
            var at = nearest[index - 1];
            return at < 0 ? null : siblings[at];
        }

        for (var i = index - 1; i >= 0; i--)
        {
            if (MatchCompound(compound, siblings[i], pseudos))
            {
                return siblings[i];
            }
        }

        return null;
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
