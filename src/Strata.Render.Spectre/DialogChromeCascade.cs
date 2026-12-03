using Strata.Core.Properties;
using Strata.Properties.Styling;
using System.Diagnostics.CodeAnalysis;

namespace Strata.Render.Spectre;

/// <summary>
/// The cascade as the layout pass sees it in <see cref="SpectreProjection.ComputeLayout"/>: every
/// dialog node (<c>Dialog</c>, <c>Modal</c>, <c>Popup</c>) carries the frame the projection draws
/// around it as extra padding, and is at least as wide as its title needs, so its box is the size
/// of the drawn panel. Everything else reads through unchanged.
/// </summary>
/// <remarks>
/// With a layout, a dialog draws as a rounded border with its title in the top edge and one blank
/// cell inside the border on every side: <see cref="Inset"/> cells (border + blank) on each edge,
/// which the layout pass reserves as padding on every side (one cell less where a CSS
/// <c>border</c> already takes the outer cell: the frame is drawn in it, not beside it). The title is drawn as
/// <c>╭─Title─…╮</c>, so the box needs the title's width plus 4.
/// </remarks>
internal sealed class DialogChromeCascade(ICascadeResult inner, Func<ITreeNode, bool> isDialog, Func<ITreeNode, int> titleWidth)
    : ICascadeResult
{
    /// <summary>Cells the dialog frame takes on each edge: the border and one blank cell.</summary>
    public const int Inset = 2;

    /// <summary>Cells a title needs beyond its own width: the two corners and the rule on each side of it.</summary>
    public const int TitleChrome = 4;

    public int StylesheetVersion => inner.StylesheetVersion;

    public TValue GetComputed<TValue>(ITreeNode node, string property)
        where TValue : IPropertyValue
        => WithChrome(node, property, inner.GetComputed<TValue>(node, property));

    public bool TryGetComputed<TValue>(ITreeNode node, string property, [MaybeNullWhen(false)] out TValue value)
        where TValue : IPropertyValue
    {
        if (!inner.TryGetComputed(node, property, out value))
        {
            return false;
        }

        value = WithChrome(node, property, value);
        return true;
    }

    public IReadOnlyList<RuleApplication> GetMatchedRules(ITreeNode node) => inner.GetMatchedRules(node);

    public PropertyOrigin GetOrigin(ITreeNode node, string property) => inner.GetOrigin(node, property);

    private bool HasCssBorder(ITreeNode node)
        => inner.TryGetComputed<EnumValue>(node, StylingProperties.BorderStyle, out var style) && style.Value != "none";

    private TValue WithChrome<TValue>(ITreeNode node, string property, TValue value)
        where TValue : IPropertyValue
    {
        if (value is not LengthValue length || !isDialog(node))
        {
            return value;
        }

        if (property is StylingProperties.PaddingTop or StylingProperties.PaddingRight
            or StylingProperties.PaddingBottom or StylingProperties.PaddingLeft)
        {
            // Declared padding sits inside the frame. A non-cell padding (a percentage) cannot be
            // added to, so the frame alone is reserved. A CSS border already takes one cell on
            // every side in the layout pass, and the frame's border is drawn in it, so only the
            // blank cell is added then.
            var declared = length.Unit == LengthUnit.Cells ? length.Value : 0;
            var frame = HasCssBorder(node) ? Inset - 1 : Inset;
            return (TValue)(IPropertyValue)new LengthValue(declared + frame, LengthUnit.Cells);
        }

        if (property == LayoutProperties.MinWidth)
        {
            var needed = titleWidth(node) + TitleChrome;
            return length.Unit switch
            {
                LengthUnit.Auto => (TValue)(IPropertyValue)new LengthValue(needed, LengthUnit.Cells),
                LengthUnit.Cells when length.Value < needed => (TValue)(IPropertyValue)new LengthValue(needed, LengthUnit.Cells),
                _ => value,
            };
        }

        return value;
    }
}
