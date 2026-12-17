using Vortice.DirectWrite;

namespace Dameview.UI.Foundation;

/// <summary>How a piece of text is set. The text layout cache owns the DirectWrite format behind it.</summary>
/// <param name="TabStop">The distance between tab stops, or <see langword="null"/> for the default.</param>
internal readonly record struct UiFont(
    float Size,
    FontWeight Weight = FontWeight.Normal,
    TextAlignment Alignment = TextAlignment.Leading,
    ParagraphAlignment VerticalAlignment = ParagraphAlignment.Center,
    WordWrapping Wrapping = WordWrapping.NoWrap,
    UiTextTrimming Trimming = UiTextTrimming.None,
    string Family = UiTypography.FontFamily,
    float? TabStop = null);
