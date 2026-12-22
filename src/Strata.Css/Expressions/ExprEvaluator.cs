using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace Strata.Css.Expressions;

/// <summary>
/// Tree-walking interpreter for <see cref="ExprNode"/> ASTs.
/// </summary>
/// <remarks>
/// AOT-compatible: no <c>LambdaExpression.Compile()</c>, no <c>Expression.Lambda</c>,
/// no dynamic code emission. Member lookups go through
/// <see cref="Type.GetProperty(string)"/> / <see cref="Type.GetMethod(string, Type[])"/>;
/// results are cached per <c>(Type, Name)</c>.
///
/// <para>Trim story: identifiers resolve against the runtime type of the supplied target
/// object. Stylesheets that use <c>[expr]</c> against types whose properties have been
/// trimmed do not match (the member is missing at match time). To preserve
/// members under trimming, annotate the source type with
/// <see cref="DynamicallyAccessedMembersAttribute"/> on the adapter registration site.</para>
///
/// <para><b>Untrusted stylesheets.</b> Evaluation is total: it returns <see langword="false"/>
/// (the node does not match) when the expression cannot be evaluated against the target — a
/// missing member, a getter that throws, a value that is not a number. A stylesheet may come from
/// a user's config file, so a method call is allowed only where it cannot act on the host:
/// <see cref="AllowedStringMethods"/> on a <see cref="string"/> receiver, and <c>ToString()</c>,
/// <c>Equals(x)</c> and <c>CompareTo(x)</c> on any receiver. Anything else
/// (<c>Kill()</c>, <c>GetType()</c>, <c>PadLeft(2000000000)</c>) does not match.</para>
/// </remarks>
internal sealed class ExprEvaluator
{
    private readonly ExprNode _root;
    private readonly ConcurrentDictionary<(Type, string), PropertyInfo?> _propCache = new();
    private readonly ConcurrentDictionary<(Type, string, int), MethodInfo?> _methodCache = new();

    public ExprEvaluator(ExprNode root)
    {
        _root = root;
    }

    [RequiresUnreferencedCode(
        "Strata.Css [expr] DSL uses reflection-based property/method lookup. " +
        "Trim-aware callers should preserve referenced members on the source type.")]
    public bool EvaluateBool(object target)
    {
        try
        {
            return Truthy(Evaluate(_root, target));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A predicate that cannot be evaluated against this node does not match it: a node
            // of another type lacks the member, a getter threw, a value was not a number. The
            // data may be hostile, and a cascade must not fail because of it.
            return false;
        }
    }

    /// <summary>
    /// The <see cref="string"/> methods an expression may call: pure, and none returns a string
    /// longer than its receiver (so nested calls cannot grow a value without bound).
    /// </summary>
    internal static readonly IReadOnlySet<string> AllowedStringMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "StartsWith", "EndsWith", "Contains", "IndexOf", "LastIndexOf", "Equals", "CompareTo",
        "ToLower", "ToUpper", "ToLowerInvariant", "ToUpperInvariant", "Trim", "TrimStart",
        "TrimEnd", "Substring", "ToString",
    };

    /// <summary>May an expression call <paramref name="method"/> with <paramref name="arity"/>
    /// arguments on <paramref name="receiver"/>?</summary>
    internal static bool IsAllowedCall(object receiver, string method, int arity)
    {
        if (receiver is string)
        {
            return AllowedStringMethods.Contains(method);
        }

        return (arity == 0 && string.Equals(method, "ToString", StringComparison.OrdinalIgnoreCase))
            || (arity == 1 && string.Equals(method, "Equals", StringComparison.OrdinalIgnoreCase))
            || (arity == 1 && receiver is IComparable && string.Equals(method, "CompareTo", StringComparison.OrdinalIgnoreCase));
    }

    [RequiresUnreferencedCode("Reflection-based member access; preserve members via DynamicallyAccessedMembersAttribute on the source type.")]
    private object? Evaluate(ExprNode node, object target) => node switch
    {
        LiteralNode l => l.Value,
        IdentNode id => ResolveIdent(id.Name, target),
        MemberAccessNode m => Member(Evaluate(m.Target, target), m.Name),
        MethodCallNode call => Call(call, target),
        BinaryNode b => Compare(b.Op, Evaluate(b.Left, target), Evaluate(b.Right, target)),
        LogicalNode lg => Logical(lg, target),
        NotNode n => !Truthy(Evaluate(n.Operand, target)),
        _ => throw new InvalidOperationException($"Unknown expression node {node.GetType().Name}"),
    };

    [RequiresUnreferencedCode("Reflection-based property access.")]
    private object? ResolveIdent(string name, object target) => Member(target, name);

    [RequiresUnreferencedCode("Reflection-based property access.")]
    private object? Member(object? receiver, string name)
    {
        if (receiver is null)
        {
            return null;
        }

        var type = receiver.GetType();
        var prop = _propCache.GetOrAdd((type, name),
            static key => GetProperty(key.Item1, key.Item2));
        if (prop is null)
        {
            throw new MissingMemberException(type.FullName, name);
        }

        return prop.GetValue(receiver);
    }

    [RequiresUnreferencedCode("Reflection-based property lookup is not trim-safe by default.")]
    private static PropertyInfo? GetProperty(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type,
        string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    [RequiresUnreferencedCode("Reflection-based method dispatch.")]
    private object? Call(MethodCallNode call, object target)
    {
        var receiver = Evaluate(call.Target, target);
        if (receiver is null)
        {
            return null;
        }

        if (!IsAllowedCall(receiver, call.Method, call.Arguments.Length))
        {
            throw new MissingMethodException(receiver.GetType().FullName, call.Method);
        }

        var args = new object?[call.Arguments.Length];
        var argTypes = new Type[call.Arguments.Length];
        for (var i = 0; i < args.Length; i++)
        {
            args[i] = Evaluate(call.Arguments[i], target);
            argTypes[i] = args[i]?.GetType() ?? typeof(object);
        }

        var key = (receiver.GetType(), call.Method, args.Length);
        var method = _methodCache.GetOrAdd(key, _ => FindMethod(receiver.GetType(), call.Method, argTypes));
        if (method is null)
        {
            throw new MissingMethodException(receiver.GetType().FullName, call.Method);
        }

        return method.Invoke(receiver, args);
    }

    [RequiresUnreferencedCode("Reflection-based method lookup is not trim-safe by default.")]
    private static MethodInfo? FindMethod(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type,
        string name,
        Type[] argTypes)
    {
        // Try exact match first.
        var exact = type.GetMethod(
            name,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase,
            binder: null,
            types: argTypes,
            modifiers: null);
        if (exact is not null)
        {
            return exact;
        }

        // Loose match by name + arity.
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase))
        {
            if (!string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (m.GetParameters().Length == argTypes.Length)
            {
                return m;
            }
        }

        return null;
    }

    [RequiresUnreferencedCode("Inner evaluation chains reflection.")]
    private bool Logical(LogicalNode node, object target)
    {
        var left = Truthy(Evaluate(node.Left, target));
        return node.Op switch
        {
            LogicalOp.And => left && Truthy(Evaluate(node.Right, target)),
            LogicalOp.Or => left || Truthy(Evaluate(node.Right, target)),
            _ => false,
        };
    }

    private static bool Compare(BinaryOp op, object? left, object? right) => op switch
    {
        BinaryOp.Equals => ValuesEqual(left, right),
        BinaryOp.NotEquals => !ValuesEqual(left, right),
        BinaryOp.Less => Order(left, right) < 0,
        BinaryOp.LessOrEqual => Order(left, right) <= 0,
        BinaryOp.Greater => Order(left, right) > 0,
        BinaryOp.GreaterOrEqual => Order(left, right) >= 0,
        _ => false,
    };

    private static bool ValuesEqual(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (ExactNumber.TryFrom(left, out var l) && ExactNumber.TryFrom(right, out var r))
        {
            return ExactNumber.Compare(l, r) == 0;
        }

        return Equals(left, right);
    }

    private static int? Order(object? left, object? right) => ExactNumber.Compare(Numeric(left), Numeric(right));

    private static ExactNumber Numeric(object? o)
    {
        if (ExactNumber.TryFrom(o, out var number))
        {
            return number;
        }

        return o switch
        {
            null => throw new InvalidOperationException("Cannot compare null numerically."),
            string s => ExactNumber.TryParse(s, out var parsed)
                ? parsed
                : ExactNumber.FromDouble(double.Parse(s, CultureInfo.InvariantCulture)), // takes thousands separators too
            _ => throw new InvalidOperationException($"Cannot coerce '{o.GetType().Name}' to number."),
        };
    }

    private static bool Truthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        int i => i != 0,
        long l => l != 0,
        double d => d != 0,
        string s => s.Length > 0,
        _ => true,
    };
}
