using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;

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
/// <para><b>Ancestor filter.</b> While walking the tree the engine counts the kinds, ids and
/// classes of the current node's ancestors (<see cref="AncestorFilter"/>). A rule whose selector
/// needs an ancestor key that no ancestor carries (<see cref="SelectorSummary.Ancestors"/>, e.g.
/// <c>.dialog</c> in <c>.dialog Button</c>) is skipped without calling
/// <see cref="ISelector.Matches"/>.</para>
///
/// <para><b>Incremental update.</b> <see cref="Update"/> applies a batch of
/// <see cref="TreeChange"/>s that have already happened to the tree, recomputing only the nodes a
/// change can affect. When every rule describes its dependency paths
/// (<see cref="SelectorSummary.Paths"/>; CSS selectors do), they are merged into one trie and a
/// changed node N re-cascades N plus the nodes its paths reach:</para>
/// <list type="bullet">
/// <item>Paths start only at a node with the read compound's kind, id and classes (any kind, for
/// a compound with no type; a class the batch toggles counts as present, since the node may have
/// had it before). Each step lands only on nodes that satisfy the next compound's kind, id
/// and classes, the last step on the subject's. <c>A + B</c> reaches N's next sibling if it is a
/// <c>B</c>; <c>A ~ .b</c> reaches the later siblings with class <c>b</c>; <c>A + B C</c> the
/// <c>C</c> descendants of the next sibling; <c>A C</c> the <c>C</c> descendants of N.</item>
/// <item>A selector nested in <c>:is()</c>, <c>:not()</c> or <c>:where()</c> adds its own paths,
/// continued by the outer selector's path from the compound it sits in.</item>
/// <item>An inserted node is computed with its whole subtree, and its paths are followed as for a
/// changed node (which covers the sibling it now precedes). Under
/// <see cref="SelectorReach.SiblingPosition"/> every child of the parent counts as changed; under
/// <see cref="SelectorReach.ChildPresence"/> the parent does.</item>
/// <item>A removed node's results are dropped (its subtree as it now stands). <b>Conservative:</b>
/// its old position is not known, so every remaining child of the old parent that a path's first
/// sibling step admits is taken as the sibling that step reached. Sibling position and child
/// presence are handled as for an insertion.</item>
/// <item><b>Conservative:</b> which of a node's states a compound reads is not tracked, so a
/// pseudo-state change on a <c>Pane</c> follows every path out of a <c>Pane</c> compound, whatever
/// that compound's pseudo-classes.</item>
/// </list>
/// <para>If some rule does not describe its paths, the reach-based closure is used instead
/// (<see cref="SelectorReach"/>, the union over all rules): N; with
/// <see cref="SelectorReach.Ancestors"/> also N's descendants; with
/// <see cref="SelectorReach.PrecedingSiblings"/> also N's later siblings (and, with ancestors,
/// their descendants), and on removal every remaining child of the old parent. Conservative
/// fallbacks to a full recompute: any rule whose selector gives no summary or reports
/// <see cref="SelectorReach.Unbounded"/> (a caller-registered pseudo-class, a CSS <c>[expr]</c>
/// predicate, JSONPath, a
/// <c>:has()</c> whose argument reads outside its region), removal of the root, and a changed
/// stylesheet.</para>
/// <para><b><c>:has()</c></b> (<see cref="SelectorReach.Descendants"/>,
/// <see cref="SelectorReach.FollowingSiblings"/>). The compound holding a <c>:has()</c> reads
/// the state of nodes below (or after) the node it lands on. After a class, pseudo-state or
/// attribute change on N, each ancestor A of N (and, for <c>:has(+ x)</c>/<c>:has(~ x)</c>, each
/// earlier sibling of N and of its ancestors) is recomputed, and the paths whose source compound
/// holds a <c>:has()</c> (<see cref="SelectorPath.SourceReadsBelow"/>) are followed out of A. <b>Conservative:</b> an
/// insertion or removal in a batch under such a sheet recomputes the whole tree.</para>
/// <para>Inherited values need no invalidation: a result stores only each node's own winning
/// declarations and resolves inheritance on read from the nearest declaring ancestor, memoised per
/// (ancestor, property) for the life of that result (a thread-safe memo: results may be read
/// concurrently), so a recomputed ancestor is seen by every descendant of the new result. The
/// updated result copies the prior per-node table (O(nodes) cheap copies) and never mutates the
/// prior result. Read a result only while the tree has the shape it was computed for.</para>
/// <para><b>Threads.</b> <see cref="Compute"/> and <see cref="Update"/> run on the calling thread and
/// keep no state between calls but the per-stylesheet index cache, which is safe to share. Do not
/// change the tree, the stylesheet or the registry while a call runs.</para>
/// </remarks>
public sealed class Cascade : ICascade
{
    private readonly IPropertyRegistry _properties;
    private readonly ConditionalWeakTable<IStylesheet, RuleIndex> _indexes = new();

    /// <summary>Create a cascade engine bound to a property registry.</summary>
    /// <param name="properties">The registry results read descriptors from (initial values,
    /// inheritance). It is read, not copied, so later registrations are seen.</param>
    /// <exception cref="ArgumentNullException"><paramref name="properties"/> is <see langword="null"/>.</exception>
    public Cascade(IPropertyRegistry properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        _properties = properties;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="stylesheet"/>
    /// is <see langword="null"/>.</exception>
    public ICascadeResult Compute(ITreeNode root, IStylesheet stylesheet)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(stylesheet);

        var index = IndexFor(stylesheet);
        var byNode = new Dictionary<ITreeNode, NodeResult>();

        // Sibling questions (:last-child, A + B, :nth-child) are answered from a per-parent
        // index built once for the whole cascade instead of re-walking the parent each time. The
        // scope is the cascade's own: one the caller holds open may keep selector answers from
        // before the tree last changed.
        using (TreeQueryScope.BeginIsolated())
        {
            var walk = new SubtreeWalk(index, byNode, fresh: true);
            walk.Subtree(root);
        }

        return new CascadeResult(root, byNode, _properties, stylesheet, index.Version);
    }

    /// <inheritdoc/>
    /// <remarks>The changes describe mutations already applied to the tree under the prior
    /// result's root; see the class remarks for what each one recomputes.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="prior"/> or <paramref name="treeChanges"/>
    /// is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="prior"/> was not produced by a
    /// <see cref="Cascade"/>.</exception>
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

        // A :has() reads what is below or after a node: the structure there is not described,
        // so an insertion or removal recomputes everything.
        if ((reach & (SelectorReach.Descendants | SelectorReach.FollowingSiblings)) != 0)
        {
            foreach (var change in treeChanges)
            {
                if (change is TreeChange.Inserted or TreeChange.Removed)
                {
                    return Compute(cr.Root, nextSheet);
                }
            }
        }

        // The tree already has its new shape, so one scope serves the plan's sibling lookups and
        // the re-cascade: its own scope, not the caller's, whose answers may predate the changes.
        using var scope = TreeQueryScope.BeginIsolated();
        var plan = new Invalidation(cr, reach, index.Paths, ToggledClasses(treeChanges));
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

        {
            var walk = new SubtreeWalk(index, byNode, fresh: false);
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

    // Every class a batch adds or removes: a node's classes before the batch differ from its
    // classes now only by these.
    private static HashSet<string>? ToggledClasses(IReadOnlyList<TreeChange> changes)
    {
        HashSet<string>? toggled = null;
        foreach (var change in changes)
        {
            if (change is TreeChange.ClassChanged classChanged)
            {
                (toggled ??= new HashSet<string>(StringComparer.Ordinal)).Add(classChanged.Class);
            }
        }

        return toggled;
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

    /// <summary>Match <paramref name="node"/> against its candidate rules and pick each property's
    /// winning declaration. The work lists are reused from node to node; the result keeps exact-size
    /// arrays only, so a node costs its matched rules and winning declarations and little else.</summary>
    internal static NodeResult ComputeNode(ITreeNode node, ITreeNode? parent, RuleIndex index, NodeScratch scratch, AncestorFilter? ancestors)
    {
        var matched = scratch.Matched;
        matched.Clear();

        // Candidates come back in stylesheet order, so the matched list (and the unstable sort
        // below) sees rules in the same order a scan of every rule would.
        var candidates = scratch.Candidates;
        index.Candidates(node, candidates);
        var rules = index.Rules;
        var required = index.Ancestors;
        foreach (var i in candidates)
        {
            var rule = rules[i];

            // A rule whose selector needs an ancestor with a kind, id or class that no ancestor
            // has cannot match: skip it without walking the ancestors.
            if (ancestors is not null && required[i] is { } keys && !ancestors.MayContain(keys))
            {
                continue;
            }

            if (rule.Selector.Matches(node, out var context))
            {
                matched.Add(new MatchedRule(rule, rule.Selector.Specificity, rule.SourceOrder, context));
            }
        }

        if (matched.Count == 0)
        {
            return new NodeResult(parent, Array.Empty<RuleApplication>(), Array.Empty<Winner>());
        }

        matched.Sort(RulePrecedenceComparer.Instance);

        // Nodes that match the same rules in the same order get the same winners: share one
        // immutable pair of arrays between them (most rows of a table, most cells of a column).
        if (scratch.TryShared(matched, out var shared))
        {
            return new NodeResult(parent, shared.MatchedOrdered, shared.Winning);
        }

        // Walk every (rule, declaration) pair; track per-property best per CompareForProperty.
        var winners = scratch.Winners;
        var slots = scratch.Slots;
        winners.Clear();
        slots.Clear();
        foreach (var mr in matched)
        {
            foreach (var d in mr.Rule.Declarations)
            {
                var candidate = new ResolvedDeclaration(mr.Rule, d, mr.Specificity, mr.SourceOrder);
                if (!slots.TryGetValue(d.Property, out var slot))
                {
                    slots[d.Property] = winners.Count;
                    winners.Add(candidate);
                }
                else if (RulePrecedenceComparer.CompareForProperty(candidate, winners[slot]) <= 0)
                {
                    // A tie means the same rule (same importance, specificity and source order):
                    // the declaration later in the block wins (CSS Cascade 4 §6.1, order of
                    // appearance).
                    winners[slot] = candidate;
                }
            }
        }

        var applications = new RuleApplication[matched.Count];
        for (var i = 0; i < applications.Length; i++)
        {
            applications[i] = new RuleApplication(matched[i].Rule, matched[i].Context);
        }

        var result = new NodeResult(parent, applications, NodeResult.Freeze(winners));
        scratch.Share(matched, result);
        return result;
    }

    /// <summary>Work lists <see cref="ComputeNode"/> reuses from node to node within a walk.</summary>
    internal sealed class NodeScratch
    {
        public List<int> Candidates { get; } = new();

        public List<MatchedRule> Matched { get; } = new();

        public List<ResolvedDeclaration> Winners { get; } = new();

        public Dictionary<string, int> Slots { get; } = new(StringComparer.Ordinal);

        // Shared results by a hash of their matched-rule sequence. Bounded, so a walk over a tree
        // whose nodes all match differently does not keep a second table of everything.
        private const int MaxShared = 4096;
        private readonly Dictionary<int, List<NodeResult>> _shared = new();
        private int _sharedCount;

        public bool TryShared(List<MatchedRule> matched, out NodeResult shared)
        {
            if (Shareable(matched, out var hash) && _shared.TryGetValue(hash, out var bucket))
            {
                foreach (var candidate in bucket)
                {
                    if (SameRules(candidate.MatchedOrdered, matched))
                    {
                        shared = candidate;
                        return true;
                    }
                }
            }

            shared = null!;
            return false;
        }

        public void Share(List<MatchedRule> matched, NodeResult result)
        {
            if (_sharedCount >= MaxShared || !Shareable(matched, out var hash))
            {
                return;
            }

            if (!_shared.TryGetValue(hash, out var bucket))
            {
                bucket = new List<NodeResult>(1);
                _shared[hash] = bucket;
            }

            bucket.Add(result);
            _sharedCount++;
        }

        // Only matches without captures are shared: a capture belongs to its node.
        private static bool Shareable(List<MatchedRule> matched, out int hash)
        {
            var h = new HashCode();
            foreach (var mr in matched)
            {
                if (mr.Context != MatchContext.Empty)
                {
                    hash = 0;
                    return false;
                }

                h.Add(RuntimeHelpers.GetHashCode(mr.Rule));
            }

            hash = h.ToHashCode();
            return true;
        }

        private static bool SameRules(RuleApplication[] stored, List<MatchedRule> matched)
        {
            if (stored.Length != matched.Count)
            {
                return false;
            }

            for (var i = 0; i < stored.Length; i++)
            {
                if (!ReferenceEquals(stored[i].Rule, matched[i].Rule) || stored[i].Context != MatchContext.Empty)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Computes nodes into a table, each at most once per walk.</summary>
    /// <remarks>Keeps an <see cref="AncestorFilter"/> of the current node's ancestors: a pre-order
    /// walk adds a node before its children and drops nodes as it leaves their subtrees, so the
    /// filter costs O(1) amortised per node; a single node elsewhere rebuilds it
    /// from its ancestors (O(depth)), and siblings computed one after another share it. On a fresh
    /// table (<c>fresh</c>: a full cascade) the table itself records what was computed and walked,
    /// since every walked node is computed as it is reached; an update's table holds the prior
    /// results, so it keeps its own sets.</remarks>
    private sealed class SubtreeWalk(RuleIndex index, Dictionary<ITreeNode, NodeResult> byNode, bool fresh)
    {
        private readonly HashSet<ITreeNode>? _computed = fresh ? null : new();
        private readonly HashSet<ITreeNode>? _walked = fresh ? null : new();
        private readonly Stack<ITreeNode> _pending = new();
        private readonly NodeScratch _scratch = new();
        private readonly AncestorFilter? _filter = index.HasAncestorKeys ? new AncestorFilter() : null;

        public void Single(ITreeNode node) => Single(node, node.Parent);

        private void Single(ITreeNode node, ITreeNode? parent)
        {
            _filter?.Align(parent);
            if (_computed is null ? !byNode.ContainsKey(node) : _computed.Add(node))
            {
                byNode[node] = ComputeNode(node, parent, index, _scratch, _filter);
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
                if (_walked is null ? byNode.ContainsKey(node) : !_walked.Add(node))
                {
                    continue; // its whole subtree was (or is being) walked already
                }

                Single(node, node.Parent);

                var pushed = false;
                foreach (var child in node.Children)
                {
                    if (!pushed)
                    {
                        // The filter is aligned to node's parent: add node for its children.
                        _filter?.Enter(node);
                        pushed = true;
                    }

                    _pending.Push(child);
                }
            }
        }
    }

    /// <summary>Turns a batch of tree changes into the nodes to recompute and forget.</summary>
    /// <remarks>With dependency paths (every rule's <see cref="SelectorSummary.Paths"/>, merged in
    /// a <see cref="PathTrie"/>), a changed node re-cascades only the nodes its paths reach, each
    /// step filtered by the keys of the compound it lands on. Without them (some rule does not
    /// describe its paths), the reach-based closure is used: every node that reaches the changed
    /// node by parent and previous-sibling steps.</remarks>
    private sealed class Invalidation
    {
        private readonly CascadeResult _prior;
        private readonly PathTrie? _paths;
        private readonly bool _ancestors;
        private readonly bool _precedingSiblings;
        private readonly bool _siblingPosition;
        private readonly bool _childPresence;
        private readonly bool _descendants;
        private readonly bool _followingSiblings;
        private readonly HashSet<(ITreeNode Node, PathTrie.Node State)> _visited = new();
        private readonly Stack<(ITreeNode Node, PathTrie.Node State)> _work = new();
        private readonly Stack<ITreeNode> _descend = new();
        private readonly List<PathTrie.Node> _starts = new();
        private readonly HashSet<string>? _toggled;

        public Invalidation(CascadeResult prior, SelectorReach reach, PathTrie? paths, HashSet<string>? toggled)
        {
            _prior = prior;
            _paths = paths;
            _toggled = toggled;
            _ancestors = (reach & SelectorReach.Ancestors) != 0;
            _precedingSiblings = (reach & SelectorReach.PrecedingSiblings) != 0;
            _siblingPosition = (reach & SelectorReach.SiblingPosition) != 0;
            _childPresence = (reach & SelectorReach.ChildPresence) != 0;
            _descendants = (reach & SelectorReach.Descendants) != 0;
            _followingSiblings = (reach & SelectorReach.FollowingSiblings) != 0;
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
                        if (_descendants || _followingSiblings)
                        {
                            HasReaders(node);
                        }
                    }

                    break;
            }
        }

        // A :has() compound landing on A reads the state of A's descendants (and, for '+' and
        // '~' arguments, of A's later siblings and their descendants). To it, a change of node is
        // a change of every such A: node's ancestors, and the earlier siblings of node and of
        // each ancestor. Only state changes come here; structure changes recompute everything.
        private void HasReaders(ITreeNode node)
        {
            for (var x = node; x is not null; x = x.Parent)
            {
                if (_descendants && !ReferenceEquals(x, node))
                {
                    ChangedBelow(x);
                }

                if (_followingSiblings && TreeQueryScope.TryLocate(x, out var siblings, out var index))
                {
                    for (var i = 0; i < index; i++)
                    {
                        ChangedBelow(siblings[i]);
                    }
                }
            }
        }

        // What is below or after reader changed, not reader itself: a :has() on its own compound
        // may now match differently (recompute it), and so may every :has() compound a path
        // starts from (follow those paths). Without paths, as a change of reader.
        private void ChangedBelow(ITreeNode reader)
        {
            if (_paths is null)
            {
                Affected(reader);
                return;
            }

            Roots.Add((reader, false));
            _paths.StartsReadingBelow(reader, _starts, _toggled);
            foreach (var start in _starts)
            {
                _work.Push((reader, start));
            }

            Drain();
        }

        private void Inserted(ITreeNode node)
        {
            Roots.Add((node, true)); // new to the cascade, with everything under it
            Affected(node);
            if (_paths is not null)
            {
                NewPreviousSibling(node);
            }

            if (node.Parent is { } parent)
            {
                ParentChildrenChanged(parent);
            }
        }

        // The node now stands between two siblings that were adjacent: its next sibling has a
        // new previous sibling, so every path's '+' step that reached it from its old previous
        // sibling (whatever that one's kind) may now fail. Later siblings stay later ('~'), and
        // paths through the new node itself were followed as a change of it.
        private void NewPreviousSibling(ITreeNode node)
        {
            if (!TreeQueryScope.TryLocate(node, out var siblings, out var index) || index + 1 >= siblings.Count)
            {
                return;
            }

            var next = siblings[index + 1];
            foreach (var start in _paths!.AllStarts)
            {
                foreach (var edge in start.Edges)
                {
                    if (edge.Combinator == SelectorCombinator.NextSibling)
                    {
                        Land(next, edge);
                    }
                }
            }

            Drain();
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
                if (_paths is not null)
                {
                    LostSibling(node, oldParent);
                }
                else if (_precedingSiblings)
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

        // Node's own state changed: recompute every node whose match can read it.
        private void Affected(ITreeNode node)
        {
            if (_paths is not null)
            {
                Roots.Add((node, false));
                _paths.Starts(node, _starts, _toggled);
                foreach (var start in _starts)
                {
                    _work.Push((node, start));
                }

                Drain();
                return;
            }

            // No paths: every node that reaches it by parent steps (descendants, under
            // Ancestors) and previous-sibling steps (later siblings, under PrecedingSiblings),
            // in any mix.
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

        // A node left parent's children from a position no longer known. Its old next sibling
        // now follows its old previous sibling, so a '+' step from any node may now reach it; and
        // a path out of the removed node by '+' or '~' reached its next or a later sibling. Any
        // remaining child may be that one, so each remaining child a step admits continues the
        // path. A path whose first step goes down went into the removed subtree, which left.
        private void LostSibling(ITreeNode removed, ITreeNode parent)
        {
            foreach (var start in _paths!.AllStarts)
            {
                foreach (var edge in start.Edges)
                {
                    if (edge.Combinator == SelectorCombinator.NextSibling)
                    {
                        LandOnEveryChild(parent, edge);
                    }
                }
            }

            _paths.Starts(removed, _starts, _toggled);
            foreach (var start in _starts)
            {
                foreach (var edge in start.Edges)
                {
                    if (edge.Combinator == SelectorCombinator.SubsequentSibling)
                    {
                        LandOnEveryChild(parent, edge);
                    }
                }
            }

            Drain();
        }

        private void LandOnEveryChild(ITreeNode parent, PathTrie.Edge edge)
        {
            foreach (var child in parent.Children)
            {
                Land(child, edge);
            }
        }

        private void Drain()
        {
            while (_work.Count > 0)
            {
                var (node, state) = _work.Pop();
                foreach (var edge in state.Edges)
                {
                    switch (edge.Combinator)
                    {
                        case SelectorCombinator.Child:
                            foreach (var child in node.Children)
                            {
                                Land(child, edge);
                            }

                            break;

                        case SelectorCombinator.Descendant:
                            Descendants(node, edge);
                            break;

                        case SelectorCombinator.NextSibling:
                            if (TreeQueryScope.TryLocate(node, out var siblings, out var index)
                                && index + 1 < siblings.Count)
                            {
                                Land(siblings[index + 1], edge);
                            }

                            break;

                        case SelectorCombinator.SubsequentSibling:
                            if (TreeQueryScope.TryLocate(node, out var later, out var at))
                            {
                                for (var i = at + 1; i < later.Count; i++)
                                {
                                    // Already reached by this edge from an earlier sibling, which
                                    // went on through every sibling after this one.
                                    if (Land(later[i], edge) == Landing.Known)
                                    {
                                        break;
                                    }
                                }
                            }

                            break;
                    }
                }
            }
        }

        private void Descendants(ITreeNode node, PathTrie.Edge edge)
        {
            foreach (var child in node.Children)
            {
                _descend.Push(child);
            }

            while (_descend.Count > 0)
            {
                var next = _descend.Pop();

                // Already reached by this edge from an ancestor, which went on through its whole
                // subtree: skip the subtree.
                if (Land(next, edge) == Landing.Known)
                {
                    continue;
                }

                foreach (var child in next.Children)
                {
                    _descend.Push(child);
                }
            }
        }

        private enum Landing
        {
            Rejected,
            Known,
            New,
        }

        private Landing Land(ITreeNode node, PathTrie.Edge edge)
        {
            if (!edge.Target.AdmitsNode(node))
            {
                return Landing.Rejected;
            }

            var state = edge.Next;
            if (!_visited.Add((node, state)))
            {
                return Landing.Known;
            }

            if (state.IsSubject)
            {
                Roots.Add((node, false));
            }

            if (state.Edges.Count > 0)
            {
                _work.Push((node, state));
            }

            return Landing.New;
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
    // Up to this many winning declarations are searched in order; more are sorted by property
    // name and binary-searched.
    private const int LinearLimit = 8;

    public NodeResult(ITreeNode? parent, RuleApplication[] matchedOrdered, Winner[] winning)
    {
        Parent = parent;
        MatchedOrdered = matchedOrdered;
        Winning = winning;
    }

    /// <summary>The node's parent when it was cascaded: where a later removal took it from.</summary>
    public ITreeNode? Parent { get; }

    /// <summary>The matched rules, winner first. Shared between nodes: never mutated.</summary>
    public RuleApplication[] MatchedOrdered { get; }

    /// <summary>Each declared property's winning declaration (see <see cref="Freeze"/>). Shared
    /// between nodes: never mutated.</summary>
    public Winner[] Winning { get; }

    /// <summary>The winners as an exact-size array: in first-declared order when short, sorted
    /// by property name (ordinal) when longer than <see cref="LinearLimit"/>.</summary>
    public static Winner[] Freeze(List<ResolvedDeclaration> winners)
    {
        var array = new Winner[winners.Count];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new Winner(winners[i].Rule, winners[i].Declaration);
        }

        if (array.Length > LinearLimit)
        {
            Array.Sort(array, static (a, b) => string.CompareOrdinal(a.Property, b.Property));
        }

        return array;
    }

    public bool TryGetWinning(string property, out Winner declaration)
    {
        var winning = Winning;
        if (winning.Length <= LinearLimit)
        {
            foreach (var w in winning)
            {
                if (string.Equals(w.Property, property, StringComparison.Ordinal))
                {
                    declaration = w;
                    return true;
                }
            }
        }
        else
        {
            int lo = 0, hi = winning.Length - 1;
            while (lo <= hi)
            {
                var mid = lo + ((hi - lo) >> 1);
                var c = string.CompareOrdinal(winning[mid].Property, property);
                if (c == 0)
                {
                    declaration = winning[mid];
                    return true;
                }

                if (c < 0)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
        }

        declaration = default;
        return false;
    }
}

/// <summary>A property's winning declaration on a node and the rule it came from.</summary>
internal readonly record struct Winner(IRule Rule, Declaration Declaration)
{
    public string Property => Declaration.Property;

    public IPropertyValue Value => Declaration.Value;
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
        if (inherits)
        {
            value = ResolveInherited(node, property)!;
            return value is not null;
        }

        for (var cursor = node; cursor is not null; cursor = cursor.Parent)
        {
            if (_byNode.TryGetValue(cursor, out var result)
                && result.TryGetWinning(property, out var declared))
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

    /// <summary>
    /// <see cref="TryResolve"/> for an inherited property, memoised per (node, property) for the
    /// life of this result: the value a node resolves to, or <see langword="null"/> for the
    /// initial value. The walk up stops at the first node that settles the value (a declared
    /// value, a keyword that does not take the parent's value) or whose answer is known, and
    /// records the answer for every node it passed, so reading a property on every node of a tree
    /// of depth d costs O(nodes) ancestor steps, not O(nodes × d). The result may be read from
    /// several threads: the memo is a concurrent dictionary, and a race computes an equal entry.
    /// </summary>
    private IPropertyValue? ResolveInherited(ITreeNode node, string property)
    {
        var memo = _resolved;
        if (memo is null)
        {
            Interlocked.CompareExchange(ref _resolved, new ConcurrentDictionary<(ITreeNode, string), Resolution>(), null);
            memo = _resolved;
        }

        List<ITreeNode>? passed = null;
        IPropertyValue? found = null;
        for (var cursor = node; cursor is not null; cursor = cursor.Parent)
        {
            if (memo.TryGetValue((cursor, property), out var known))
            {
                found = known.Value;
                break;
            }

            (passed ??= new List<ITreeNode>()).Add(cursor);
            if (_byNode.TryGetValue(cursor, out var result)
                && result.TryGetWinning(property, out var declared))
            {
                if (declared.Value is not CascadeKeywordValue keyword)
                {
                    found = declared.Value;
                    break;
                }

                if (!keyword.TakesParentValue(inherit: true))
                {
                    break; // initial
                }
            }
        }

        if (passed is not null)
        {
            var resolution = found is null ? Resolution.Initial : new Resolution(found);
            foreach (var n in passed)
            {
                memo.TryAdd((n, property), resolution);
            }
        }

        return found;
    }

    private ConcurrentDictionary<(ITreeNode, string), Resolution>? _resolved;

    /// <summary>A memoised resolved value; <see langword="null"/> means the initial value.</summary>
    private sealed class Resolution(IPropertyValue? value)
    {
        public static readonly Resolution Initial = new(null);

        public IPropertyValue? Value { get; } = value;
    }

    public bool TryGetComputed<TValue>(ITreeNode node, string property, [MaybeNullWhen(false)] out TValue value)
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

    /// <summary>
    /// The nearest proper ancestor of <paramref name="node"/> with a winning declaration for
    /// <paramref name="property"/>, or <see cref="Inherited.None"/>.
    /// </summary>
    /// <remarks>Memoised per (ancestor, property) for the life of this result, so reading a
    /// property on every node of a tree of depth d costs O(nodes) ancestor steps in all, not
    /// O(nodes × d). The result is immutable and may be read from several threads: the memo is a
    /// concurrent dictionary, and a race only computes the same entry twice.</remarks>
    private Inherited NearestDeclaring(ITreeNode node, string property)
    {
        var memo = _inherited;
        if (memo is null)
        {
            Interlocked.CompareExchange(ref _inherited, new ConcurrentDictionary<(ITreeNode, string), Inherited>(), null);
            memo = _inherited;
        }

        // memo[(x, p)]: the nearest of x and its ancestors that declares p.
        List<ITreeNode>? unresolved = null;
        var found = Inherited.None;
        for (var cursor = node.Parent; cursor is not null; cursor = cursor.Parent)
        {
            if (_byNode.TryGetValue(cursor, out var ancestor)
                && ancestor.TryGetWinning(property, out var declared))
            {
                found = new Inherited(cursor, declared);
                break;
            }

            if (memo.TryGetValue((cursor, property), out var known))
            {
                found = known;
                break;
            }

            (unresolved ??= new List<ITreeNode>()).Add(cursor);
        }

        if (unresolved is not null)
        {
            foreach (var n in unresolved)
            {
                memo.TryAdd((n, property), found);
            }
        }

        return found;
    }

    private ConcurrentDictionary<(ITreeNode, string), Inherited>? _inherited;

    /// <summary>Where an inherited value comes from: the ancestor and its declaration.</summary>
    private sealed class Inherited(ITreeNode? from, Winner? declaration)
    {
        public static readonly Inherited None = new(null, null);

        public ITreeNode? From { get; } = from;

        public Winner? Declaration { get; } = declaration;
    }

    public IReadOnlyList<RuleApplication> GetMatchedRules(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_byNode.TryGetValue(node, out var result) || result.MatchedOrdered.Length == 0)
        {
            return Array.Empty<RuleApplication>();
        }

        // The stored array is shared between nodes: hand out a copy.
        return (RuleApplication[])result.MatchedOrdered.Clone();
    }

    public PropertyOrigin GetOrigin(ITreeNode node, string property)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(property);

        if (_byNode.TryGetValue(node, out var local)
            && local.TryGetWinning(property, out var rd))
        {
            return new PropertyOrigin(OriginKind.Declared, rd.Rule, null);
        }

        if (_properties.TryGet(property, out var descriptor) && descriptor.Inherits
            && NearestDeclaring(node, property) is { From: { } from })
        {
            return new PropertyOrigin(OriginKind.Inherited, null, from);
        }

        return new PropertyOrigin(OriginKind.Initial, null, null);
    }
}
