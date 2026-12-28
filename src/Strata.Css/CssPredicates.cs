using System.Diagnostics.CodeAnalysis;
using Strata.Css.Expressions;

namespace Strata.Css;

/// <summary>
/// Opt-in switch for the <c>[expr]</c> typed-predicate evaluator.
/// </summary>
/// <remarks>
/// The <c>[expr]</c> form (e.g. <c>Process[CPU &gt; 50 and Name.StartsWith("chr")]</c>) is
/// evaluated by a reflection-based tree-walking interpreter. Reflection over arbitrary
/// source types is not trim-safe, so the evaluator is <b>off by default</b>: until
/// <see cref="Enable"/> is called, <see cref="CssSelectorLanguage.Parse"/> rejects a selector
/// with an <c>[expr]</c> predicate (a <see cref="CssParseException"/>), and a stylesheet parser
/// drops its rule with a diagnostic.
///
/// <para>This keeps <c>Strata.Css</c> fully AOT- and trim-clean for the common case
/// (plain selectors, attribute matchers, pseudo-classes). Callers that genuinely need
/// typed predicates call <see cref="Enable"/> once at startup and accept the
/// <see cref="RequiresUnreferencedCodeAttribute"/> contract — at which point the trimmer
/// keeps the evaluator and the reflection it relies on.</para>
///
/// <para>The switch is process-wide and cannot be turned off again. Selectors parsed before
/// <see cref="Enable"/> are not affected (they were rejected); parse them again.</para>
/// </remarks>
public static class CssPredicates
{
    internal static Func<ExprNode, ITreeNode, bool>? Evaluator;

    /// <summary>Whether <see cref="Enable"/> has been called in this process.</summary>
    public static bool IsEnabled => Evaluator is not null;

    /// <summary>
    /// Enable reflection-based evaluation of <c>[expr]</c> typed predicates. Call once at
    /// application startup, before parsing stylesheets that use them. Idempotent and safe to call
    /// from any thread.
    /// </summary>
    [RequiresUnreferencedCode(
        "Enables the [expr] predicate evaluator, which reflects over arbitrary source " +
        "types. Preserve referenced members via DynamicallyAccessedMembers on the source " +
        "type, or avoid [expr] selectors in trimmed/AOT builds.")]
    public static void Enable()
    {
        Evaluator = static (ast, target) => new ExprEvaluator(ast).EvaluateBool(target);
    }
}
