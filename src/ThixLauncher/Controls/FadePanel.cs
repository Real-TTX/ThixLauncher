using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ThixLauncher.Controls;

/// <summary>
/// A panel whose children fade out at its foot (<see cref="FadeLength"/> pixels, eased, so no edge shows): the cover of a tile
/// runs out into the band under it, whatever colour the band has in its state (at rest, under the pointer, chosen) and theme.
/// The fade is an opacity mask – only its alpha counts, it adds no colour of its own; the colour it is built from is the theme's
/// text colour, never a literal. It takes no pointer.
/// </summary>
public sealed class FadePanel : Panel
{
    /// <summary>How the fade runs over its length (0 the top of the fade … 1 the foot): from opaque to clear.</summary>
    private static readonly (double At, double Alpha)[] Fade = [(0, 1), (0.25, 0.9), (0.5, 0.62), (0.75, 0.26), (0.9, 0.07), (1, 0)];

    public FadePanel()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => Paint();
    }

    /// <summary>The height of the fade at the foot of the panel.</summary>
    public double FadeLength { get; init; } = 56;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Paint();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Paint();
    }

    private void Paint()
    {
        var height = Bounds.Height > 0 ? Bounds.Height : Height;
        if (double.IsNaN(height) || height <= 0 || !this.TryFindResource("Mat.Text.Color", ActualThemeVariant, out var value) || value is not Color color)
        {
            OpacityMask = null;
            return;
        }

        var start = Math.Clamp(1 - FadeLength / height, 0, 1);
        var mask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        };
        mask.GradientStops.Add(new GradientStop(color, 0));
        foreach (var (at, alpha) in Fade)
        {
            mask.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * alpha), color.R, color.G, color.B), start + (1 - start) * at));
        }

        OpacityMask = mask;
    }
}
