using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Widgates
{
    internal sealed class RimOverlayImage : Image
    {
        internal RimOverlayImage()
        {
            IsHitTestVisible = false;
            Stretch = Stretch.Fill;
            Visibility = Visibility.Collapsed;
        }

        protected override Size MeasureOverride(Size constraint)
        {
            return new Size(0, 0);
        }
    }

    internal static class LiquidGlassRim
    {
        internal static void Update(Image target, double width, double height, CornerRadius cornerRadius, bool dark, bool visible)
        {
            if (target == null) return;
            target.Visibility = Visibility.Collapsed;
            target.Source = null;
        }
    }
}
