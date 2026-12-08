// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TiaMcpXE.UI
{
    /// <summary>
    /// Attached <c>IsSpinning</c> flag that rotates an element endlessly while true and leaves it static otherwise. Unlike a
    /// storyboard in a style trigger's enter/exit actions, the animation follows every value change of the property, also
    /// when the state changes while the element is not loaded or when its data context switches to another entry.
    /// </summary>
    internal static class GlyphSpin
    {
        public static readonly DependencyProperty IsSpinningProperty = DependencyProperty.RegisterAttached(
            "IsSpinning",
            typeof(bool),
            typeof(GlyphSpin),
            new PropertyMetadata(false, OnIsSpinningChanged));

        public static bool GetIsSpinning(DependencyObject element) => (bool)element.GetValue(IsSpinningProperty);

        public static void SetIsSpinning(DependencyObject element, bool value) => element.SetValue(IsSpinningProperty, value);

        private static void OnIsSpinningChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is UIElement element))
                return;

            if ((bool)e.NewValue)
            {
                // Own transform per element; RenderTransformOrigin (0.5,0.5 in SeverityGlyphStyle) keeps it rotating in place.
                var rotation = new RotateTransform();
                element.RenderTransform = rotation;
                rotation.BeginAnimation(
                    RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                if (element.RenderTransform is RotateTransform rotation && !rotation.IsFrozen)
                    rotation.BeginAnimation(RotateTransform.AngleProperty, null);
                element.ClearValue(UIElement.RenderTransformProperty);
            }
        }
    }
}
