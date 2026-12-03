using System.Runtime.CompilerServices;

namespace Strata.Core;

/// <summary>
/// Cascade engine. Computes per-node matched rules and winning declarations, testing each node
/// only against the rules a subject-keyed rule index says could match it, and walking
/// the tree iteratively (any depth is safe).
/// </summary>
/// <remarks>
/// <para><b>Rule index</b> (tech-design §2.1). A rule whose selector implements
/// <see cref="ISummarizedSelector"/> is filed under one key of its subject compound: its id if it
/// has one, else its first class, else its type; every other rule (no key, or a selector language
/// such as JSONPath that gives no summary) goes in a universal bucket. A node's candidates are the
/// universal bucket plus the buckets for its id, its classes and its kinds
/// (<see cref="ITreeNode.Kind"/> and any <see cref="IKindHierarchy"/> entries), tested in
/// stylesheet order, so the matched rules and their precedence are exactly what testing every rule
/// gives. The index is built once per stylesheet and cached against the stylesheet reference and
/// its <see cref="IStylesheet.Version"/>.</para>
///
/// <para><b>Incremental update.</b> <see cref="Update"/> applies a batch of
/// <see cref="TreeChange"/>s that have already happened to the tree, recomputing only the nodes a
/// change can affect given what the stylesheet's selectors read (<see cref="SelectorReach"/>, the
/// union over all rules):</para>
/// <list type="bullet">
/// <item>A change to node N's classes, pseudo-states or attributes affects N; with
/// <see cref="SelectorReach.Ancestors"/> also N's descendants; with
/// <see cref="SelectorReach.PrecedingSiblings"/> also N's later siblings (and, with ancestors,
/// their descendants). That set is exactly the nodes that can reach N by parent and
/// previous-sibling steps.</item>
/// <item>An inserted node is computed with its whole subtree, and affects its later siblings as a
/// class change would. Under <see cref="SelectorReach.SiblingPosition"/> every child of the parent
/// is treated as changed; under <see cref="SelectorReach.ChildPresence"/> the parent is.</item>
/// <item>A removed node's results are dropped (its subtree as it now stands). Since its old
/// position is not known, sibling combinators or sibling positions treat every remaining child
/// of the old parent as changed (conservative); child presence treats the old parent as
/// changed.</item>
/// <item>Conservative fallbacks to a full recompute: any rule whose selector gives no summary or
/// reports <see cref="SelectorReach.Unbounded"/> (<c>:has()</c>, a caller-registered
/// pseudo-class, JSONPath), removal of the root, and a changed stylesheet.</item>
/// </list>
/// <para>Inherited values need no invalidation: a result stores only each node's own winning
/// declarations and resolves inheritance by walking ancestors on read, so a recomputed ancestor is
/// seen by every descendant. The updated result copies the prior per-node table (O(nodes) cheap
/// copies) and never mutates the prior result.</para>
/// </remarks>
public sealed class Cascade : ICascade
{
    private readonly IPropertyRegistry _properties;
    private readonly ConditionalWeakTable<IStylesheet, RuleIndex> _indexes = new();

    /// <summary>Create a cascade engine bound to a property registry.</summary>
    public Cascade(IPropertyRegistry properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        _properties = properties;
    }

    /// <inheritdoc/>
    public ICascadeResult Compute(ITreeNode root, IStylesheet stylesheet)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(stylesheet);

        var index = IndexFor(stylesheet);
        var byNode = new Dictionary<ITreeNode, NodeResult>();

        // Sibling questions (:last-child, A + B, :nth-child) are answered from a per-parent
        // index built once for the whole cascade instead of re-walking the parent each time.
        using (TreeQueryScope.Begin())
        {
            var walk = new SubtreeWalk(index, byNode);
            walk.Subtree(root);
        }

        return new CascadeResult(root, byNode, _properties, stylesheet, index.Version);
    }

    /// <inheritdoc/>
    /// <remarks>The changes describe mutations already applied to the tree under the prior
    /// result's root; see the class remarks for what each one recomputes.</remarks>
    public ICascadeResult Update(
        ICascadeResult prior,
        IReadOnlyList<TreeChange> treeChanges,
        IStylesheet? newStylesheet = null)
    {
        ArgumentNullException.ThrowIfNull(prior);
        ArgumentNullException.ThrowIfNull(treeChanges);

        if (prior is not CascadeResult cr)
        {
            throw new ArgumentException(
                "Update expects a CascadeResult produced by this Cascade instance.", nameof(prior));
        }

        // Hot reload: stylesheet changed (different reference or different version).
        var nextSheet = newStylesheet ?? cr.SourceStylesheet;
        if (!ReferenceEquals(nextSheet, cr.SourceStylesheet)
            || nextSheet.Version != cr.StylesheetVersion)
        {
            return Compute(cr.Root, nextSheet);
        }

        if (treeChanges.Count == 0)
        {
            return prior;
        }

        var index = IndexFor(nextSheet);
        var reach = index.CurrentReach();
        if ((reach & SelectorReach.Unbounded) != 0)
        {
            return Compute(cr.Root, nextSheet);
        }

        var plan = new Invalidation(cr, reach);
        foreach (var change in treeChanges)
        {
            ArgumentNullException.ThrowIfNull(change, nameof(treeChanges));
            plan.Add(change);
            if (plan.Everything)
            {
                return Compute(cr.Root, nextSheet);
            }
        }

        var byNode = cr.CopyTable();
        foreach (var removed in plan.Purge)
        {
            Forget(removed, byNode);
        }

        using (TreeQueryScope.Begin())
        {
            var walk = new SubtreeWalk(index, byNode);
            foreach (var (node, subtree) in plan.Roots)
            {
                if (subtree)
                {
                    walk.Subtree(node);
                }
                else
                {
                    walk.Single(node);
                }
            }
        }

        return new CascadeResult(cr.Root, byNode, _properties, nextSheet, cr.StylesheetVersion);
    }

    private RuleIndex IndexFor(IStylesheet stylesheet)
    {
        var version = stylesheet.Version;
        if (_indexes.TryGetValue(stylesheet, out var cached) && cached.Version == version)
        {
            return cached;
        }

        var built = RuleIndex.Build(stylesheet);
        _indexes.AddOrUpdate(stylesheet, built);
        return built;
    }

    // Drop the results of a node that left the tree, and of everything now below it.
    private static void Forget(ITreeNode removed, Dictionary<ITreeNode, NodeResult> byNode)
    {
        var pending = new Stack<ITreeNode>();
        pending.Push(removed);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!byNode.Remove(node))
            {
                // Not cascaded before (inserted and removed within this batch): nothing below it
                // was either, unless moved in from elsewhere, which its own change reports.
                continue;
            }

            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }
    }

    internal static NodeResult ComputeNode(ITreeNode node, RuleIndex index, List<int> candidates)
    {
        var matched = new List<MatchedRule>();

        // Candidates come back in stylesheet order, so the matched list (and the unstable sort
        // below) sees rules in the same order a scan of every rule would.
        index.Candidates(node, candidates);
        var rules = index.Rules;
        foreach (var i in candidates)
        {
            var rule = rules[i];
            if (rule.Selector.Matches(node, out var context))
            {
                matched.Add(new MatchedRule(rule, rule.Selector.Specificity, rule.SourceOrder, context));
            }
        }

        matched.Sort(RulePrecedenceComparer.Instance);

        var winning = new Dictionary<string, ResolvedDeclaration>(StringComparer.Ordinal);

        // Walk every (rule, declaration) pair; track per-property best per CompareForProperty.
        foreach (var mr in matched)
        {
            foreach (var d in mr.Rule.Declarations)
            {
                var candidate = new ResolvedDeclaration(mr.Rule, d, mr.Specificity, mr.SourceOrder);
                if (!winning.TryGetValue(d.Property, out var current))
                {
                    winning[d.Property] = candidate;
                }
                else if (RulePrecedenceComparer.CompareForProperty(candidate, current) <= 0)
                {
                    // A tie means the same rule (same importance, specificity and source order):
                    // the declaration later in the block wins (CSS Cascade 4 §6.1, order of
                    // appearance).
                    winning[d.Property] = candidate;
                }
            }
        }

        return new NodeResult(node.Parent, matched, winning);
    }

    /// <summary>Computes nodes into a table, each at most once per walk.</summary>
    private sealed class SubtreeWalk(RuleIndex index, Dictionary<ITreeNode, NodeResult> byNode)
    {
        private readonly HashSet<ITreeNode> _computed = new();
        private readonly HashSet<ITreeNode> _walked = new();
        private readonly Stack<ITreeNode> _pending = new();
        private readonly List<int> _candidates = new();

        public void Single(ITreeNode node)
        {
            if (_computed.Add(node))
            {
                byNode[node] = ComputeNode(node, index, _candidates);
            }
        }

        // Iterative pre-order walk: tree depth is data, and a recursive walk turns a deep tree
        // into an uncatchable StackOverflowException that takes the whole process down.
        public void Subtree(ITreeNode root)
        {
            _pending.Push(root);
            while (_pending.Count > 0)
            {
                var node = _pending.Pop();
                if (!_walked.Add(node))
                {
                    continue; // its whole subtree was (or is being) walked already
                }

                Single(node);
                foreach (var child in node.Children)
                {
                    _pending.Push(child);
                }
            }
        }
    }

    /// <summary>Turns a batch of tree changes into the nodes to recompute and forget.</summary>
    private sealed class Invalidation
    {
        private readonly CascadeResult _prior;
        private readonly bool _ancestors;
        private readonly bool _precedingSiblings;
        private readonly bool _siblingPosition;
        private readonly bool _childPresence;

        public Invalidation(CascadeResult prior, SelectorReach reach)
        {
            _prior = prior;
            _ancestors = (reach & SelectorReach.Ancestors) != 0;
            _precedingSiblings = (reach & SelectorReach.PrecedingSiblings) != 0;
            _siblingPosition = (reach & SelectorReach.SiblingPosition) != 0;
            _childPresence = (reach & SelectorReach.ChildPresence) != 0;
        }

        /// <summary>The nodes to recompute; <c>Subtree</c> means with all their descendants.</summary>
        public List<(ITreeNode Node, bool Subtree)> Roots { get; } = new();

        /// <summary>Detached nodes whose results (and their subtrees') must be dropped.</summary>
        public List<ITreeNode> Purge { get; } = new();

        /// <summary>A change this plan cannot bound: recompute the whole tree.</summary>
        public bool Everything { get; private set; }

        public void Add(TreeChange change)
        {
            var node = change.Node;
            switch (change)
            {
                case TreeChange.Inserted:
                    if (IsAttached(node))
                    {
                        Inserted(node);
                    }

                    break;

                case TreeChange.Removed:
                    Removed(node);
                    break;

                default:
                    // Class, pseudo-state or attribute change: the node's own state changed.
                    if (IsAttached(node))
                    {
                        Affected(node);
                    }

                    break;
            }
        }

        private void Inserted(ITreeNode node)
        {
            Roots.Add((node, true)); // new to the cascade, with everything under it
            Affected(node);
            if (node.Parent is { } parent)
            {
                ParentChildrenChanged(parent);
            }
        }

        private void Removed(ITreeNode node)
        {
            var attached = IsAttached(node);
            if (!_prior.TryGetNode(node, out var previous))
            {
                // Never cascaded: inserted and removed within this batch (nothing to undo), or
                // removed and re-inserted (handled as an insertion).
                if (attached)
                {
                    Inserted(node);
                }

                return;
            }

            if (previous.Parent is not { } oldParent)
            {
                Everything = true; // the root itself went away
                return;
            }

            if (!attached)
            {
                Purge.Add(node);
            }

            if (IsAttached(oldParent))
            {
                ParentChildrenChanged(oldParent);
                if (_precedingSiblings)
                {
                    // The removed node's later siblings lost an earlier sibling; where it stood
                    // is no longer known, so treat every remaining child as changed.
                    foreach (var child in oldParent.Children)
                    {
                        Affected(child);
                    }
                }
            }

            if (attached)
            {
                Inserted(node); // moved: removed here, inserted elsewhere
            }
        }

        // A child was added to or removed from parent.
        private void ParentChildrenChanged(ITreeNode parent)
        {
            if (_siblingPosition)
            {
                foreach (var child in parent.Children)
                {
                    Affected(child);
                }
            }

            if (_childPresence)
            {
                Affected(parent);
            }
        }

        // Node's own state changed: recompute every node whose match can read it, i.e. every node
        // that reaches it by parent steps (descendants, under Ancestors) and previous-sibling
        // steps (later siblings, under PrecedingSiblings), in any mix.
        private void Affected(ITreeNode node)
        {
            Roots.Add((node, _ancestors));
            if (!_precedingSiblings || node.Parent is not { } parent)
            {
                return;
            }

            var after = false;
            foreach (var sibling in parent.Children)
            {
                if (after)
                {
                    Roots.Add((sibling, _ancestors));
                }
                else if (ReferenceEquals(sibling, node) || sibling.Equals(node))
                {
                    after = true;
                }
            }
        }

        private bool IsAttached(ITreeNode node)
        {
            var root = _prior.Root;
            ITreeNode? cursor = node;
            while (cursor is not null)
            {
                if (ReferenceEquals(cursor, root) || cursor.Equals(root))
                {
                    return true;
                }

                cursor = cursor.Parent;
            }

            return false;
        }
    }
}

internal sealed class NodeResult
{
    public NodeResult(ITreeNode? parent, List<MatchedRule> matchedOrdered, Dictionary<string, ResolvedDeclaration> winningByProperty)
    {
        Parent = parent;
        MatchedOrdered = matchedOrdered;
        WinningByProperty = winningByProperty;
    }

    /// <summary>The node's parent when it was cascaded: where a later removal took it from.</summary>
    public ITreeNode? Parent { get; }

    public List<MatchedRule> MatchedOrdered { get; }

    public Dictionary<string, ResolvedDeclaration> WinningByProperty { get; }
}

internal sealed class CascadeResult : ICascadeResult
{
    private readonly Dictionary<ITreeNode, NodeResult> _byNode;
    private readonly IPropertyRegistry _properties;

    public CascadeResult(ITreeNode root, Dictionary<ITreeNode, NodeResult> byNode, IPropertyRegistry properties, IStylesheet stylesheet, int stylesheetVersion)
    {
        Root = root;
        _byNode = byNode;
        _properties = properties;
        SourceStylesheet = stylesheet;
        StylesheetVersion = stylesheetVersion;
    }

    public ITreeNode Root { get; }

    public IStylesheet SourceStylesheet { get; }

    public int StylesheetVersion { get; }

    public bool TryGetNode(ITreeNode node, out NodeResult result) => _byNode.TryGetValue(node, out result!);

    public Dictionary<ITreeNode, NodeResult> CopyTable() => new(_byNode, _byNode.Comparer);

    public TValue GetComputed<TValue>(ITreeNode node, string property)
        where TValue : IPropertyValue
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(property);

        // Declared, inherited (iteratively up the ancestors), or a CSS-wide keyword resolved.
        var descriptor = _properties.TryGet(property, out var registered) ? registered : null;
        if (TryResolve(node, property, descriptor, out var resolved))
        {
            return (TValue)resolved;
        }

        // Initial value.
        if (descriptor is not null)
        {
            return (TValue)descriptor.Initial;
        }

        throw new InvalidOperationException(
            $"Property '{property}' is not registered and has no declared value on this node.");
    }

    /// <summary>
    /// The value <paramref name="node"/> takes from the cascade: its own declared value, else an
    /// ancestor's for an inherited property. A CSS-wide keyword (<see cref="CascadeKeywordValue"/>)
    /// takes the parent's value (<c>inherit</c>, and <c>unset</c>/<c>revert</c> on an inherited
    /// property) or the initial value (<c>initial</c>, and <c>unset</c>/<c>revert</c> otherwise).
    /// <see langword="false"/> means the initial value. Iterative, so depth is not stack depth.
    /// </summary>
    private bool TryResolve(ITreeNode node, string property, IPropertyDescriptor? descriptor, out IPropertyValue value)
    {
        var inherits = descriptor?.Inherits == true;
        for (var cursor = node; cursor is not null; cursor = cursor.Parent)
        {
            if (_byNode.TryGetValue(cursor, out var result)
                && result.WinningByProperty.TryGetValue(property, out var declared))
            {
                if (declared.Value is not CascadeKeywordValue keyword)
                {
                    value = declared.Value;
                    return true;
                }

                if (!keyword.TakesParentValue(inherits))
                {
                    break;
                }
            }
            else if (!inherits)
            {
                break;
            }
        }

        value = null!;
        return false;
    }

    public bool TryGetComputed<TValue>(ITreeNode node, string property, out TValue value)
        where TValue : IPropertyValue
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(property);

        // Resolution succeeds only when the property is registered: an unregistered property has
        // no initial value to fall back to, so there is nothing meaningful to return.
        if (_properties.TryGet(property, out _))
        {
            value = GetComputed<TValue>(node, property);
            return true;
        }

        value = default!;
        return false;
    }

    public IReadOnlyList<RuleApplication> GetMatchedRules(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_byNode.TryGetValue(node, out var result))
        {
            return Array.Empty<RuleApplication>();
        }

        var applications = new RuleApplication[result.MatchedOrdered.Count];
        for (var i = 0; i < applications.Length; i++)
        {
            var mr = result.MatchedOrdered[i];
            applications[i] = new RuleApplication(mr.Rule, mr.Context);
        }

        return applications;
    }

    public PropertyOrigin GetOrigin(ITreeNode node, string property)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(property);

        if (_byNode.TryGetValue(node, out var local)
            && local.WinningByProperty.TryGetValue(property, out var rd))
        {
            return new PropertyOrigin(OriginKind.Declared, rd.Rule, null);
        }

        if (_properties.TryGet(property, out var descriptor) && descriptor.Inherits)
        {
            var cursor = node.Parent;
            while (cursor is not null)
            {
                if (_byNode.TryGetValue(cursor, out var ancestor)
                    && ancestor.WinningByProperty.ContainsKey(property))
                {
                    return new PropertyOrigin(OriginKind.Inherited, null, cursor);
                }

                cursor = cursor.Parent;
            }
        }

        return new PropertyOrigin(OriginKind.Initial, null, null);
    }
}
