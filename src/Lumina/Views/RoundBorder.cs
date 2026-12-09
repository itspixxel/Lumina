using System;
using System.Windows;
using System.Windows.Controls;

namespace Lumina.Views;

/// <summary>
/// A border whose corners never get rounder than half its shorter side. A plain Border given a radius bigger than
/// that (the 999 behind RadiusPill) shrinks each corner per side, so the corners turn into stretched ellipses and a
/// switch track or scroll thumb comes out as an oval instead of a pill. Clamping keeps a true pill (half-circle ends)
/// on any size, and leaves smaller radii untouched.
/// </summary>
public class RoundBorder : Border
{
    static RoundBorder()
    {
        CornerRadiusProperty.OverrideMetadata(typeof(RoundBorder),
            new FrameworkPropertyMetadata(new CornerRadius(), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                null, Clamp));
    }

    public RoundBorder()
    {
        SizeChanged += (_, _) => CoerceValue(CornerRadiusProperty);
    }

    private static object Clamp(DependencyObject d, object value)
    {
        var border = (RoundBorder)d;
        var r = (CornerRadius)value;
        double max = Math.Min(border.ActualWidth, border.ActualHeight) / 2;
        if (max <= 0) return r; // not laid out yet; clamped once it has a size
        return new CornerRadius(Math.Min(r.TopLeft, max), Math.Min(r.TopRight, max),
            Math.Min(r.BottomRight, max), Math.Min(r.BottomLeft, max));
    }
}
