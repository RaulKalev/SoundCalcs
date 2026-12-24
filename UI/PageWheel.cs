using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SoundCalcs.UI
{
    /// <summary>
    /// The mouse wheel over a page moves the page. Without this a table or a list keeps the wheel although everything in it is
    /// already in view, and a closed drop-down list changes its value. A table with more rows than it shows scrolls first, and
    /// so does an open drop-down list.
    /// </summary>
    public static class PageWheel
    {
        public static readonly DependencyProperty MovesPageProperty = DependencyProperty.RegisterAttached(
            "MovesPage", typeof(bool), typeof(PageWheel), new PropertyMetadata(false, OnChanged));

        public static bool GetMovesPage(DependencyObject d) => (bool)d.GetValue(MovesPageProperty);
        public static void SetMovesPage(DependencyObject d, bool value) => d.SetValue(MovesPageProperty, value);

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is ScrollViewer page)) return;
            page.PreviewMouseWheel -= OnWheel;
            if ((bool)e.NewValue) page.PreviewMouseWheel += OnWheel;
        }

        private static void OnWheel(object sender, MouseWheelEventArgs e)
        {
            var page = (ScrollViewer)sender;
            if (e.Handled || Mouse.Captured is ComboBox) return;
            for (var d = e.OriginalSource as DependencyObject; d != null && d != page; d = Parent(d))
                if (d is ScrollViewer inner && CanScroll(inner, e.Delta)) return;

            e.Handled = true;
            page.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = page });
        }

        private static bool CanScroll(ScrollViewer s, int delta) =>
            delta > 0 ? s.VerticalOffset > 0 : s.VerticalOffset < s.ScrollableHeight;

        // The text inside a TextBlock is in the logical tree only
        private static DependencyObject Parent(DependencyObject d) =>
            (d is Visual || d is Visual3D ? VisualTreeHelper.GetParent(d) : null) ?? LogicalTreeHelper.GetParent(d);
    }
}
