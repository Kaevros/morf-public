using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Widgates
{
    internal sealed partial class TaskbarQuickSettingsWindow
    {
        private readonly Func<bool> saveTileOrder;
        private Button editTilesButton;
        private TextBlock editTilesStatus;
        private bool editingTiles;
        private UIElement draggedTile, destinationTile;
        private Point dragStart;

        private void AddTile(string id, UIElement tile)
        {
            AutomationProperties.SetAutomationId(tile, id);
            tiles.Children.Add(tile);
        }

        private void AddTileOrdering(DockPanel footer)
        {
            editTilesStatus = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 11,
                Margin = new Thickness(8, 0, 8, 5), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            AutomationProperties.SetLiveSetting(editTilesStatus, AutomationLiveSetting.Polite);
            Grid.SetRow(editTilesStatus, 1);
            overview.Children.Add(editTilesStatus);
            editTilesButton = QuickButton("Kartları düzenle", () => SetTileEditing(!editingTiles), navigation: true);
            editTilesButton.Width = 28;
            editTilesButton.Height = 27;
            editTilesButton.Padding = new Thickness(0);
            SetTileEditing(false);
            DockPanel.SetDock(editTilesButton, Dock.Right);
            footer.Children.Add(editTilesButton);

            tiles.PreviewMouseLeftButtonDown += OnTilePress;
            tiles.PreviewMouseMove += OnTileDrag;
            tiles.PreviewMouseLeftButtonUp += OnTileRelease;
            tiles.LostMouseCapture += (_, e) => { if (e.OriginalSource == tiles) ClearTileDrag(); };
            tiles.PreviewKeyDown += OnTileKey;
            tiles.ContextMenuOpening += (_, e) => { if (editingTiles) e.Handled = true; };
        }

        private void SetTileEditing(bool enabled)
        {
            if (!enabled) ClearTileDrag();
            editingTiles = enabled;
            tiles.Cursor = enabled ? Cursors.SizeAll : null;
            tiles.ForceCursor = enabled;
            string label = enabled ? "Düzenlemeyi bitir" : "Kartları düzenle";
            editTilesButton.Content = enabled ? Glyph("\uE73E", 14) : NeutralGlyph("\uE70F", 14);
            editTilesButton.ToolTip = label;
            AutomationProperties.SetName(editTilesButton, label);
            editTilesStatus.Text = enabled ? "Kartları sürükle veya ok tuşlarını kullan." : "";
            editTilesStatus.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyTileOrder(string value)
        {
            ClearTileDrag();
            var current = tiles.Children.Cast<UIElement>().ToArray();
            var byId = current.ToDictionary(element => AutomationProperties.GetAutomationId(element), StringComparer.Ordinal);
            var ordered = QuickTileOrder.Read(value).Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
            if (current.SequenceEqual(ordered)) return;
            tiles.Children.Clear();
            foreach (var element in ordered) tiles.Children.Add(element);
            ArrangeTiles(Math.Max(1, tiles.ColumnDefinitions.Count / 2));
        }

        private UIElement TileAt(Point point)
        {
            foreach (FrameworkElement tile in tiles.Children)
            {
                var bounds = new Rect(tile.TranslatePoint(new Point(), tiles), tile.RenderSize);
                if (bounds.Contains(point)) return tile;
            }
            return null;
        }

        private void OnTilePress(object sender, MouseButtonEventArgs e)
        {
            if (!editingTiles) return;
            dragStart = e.GetPosition(tiles);
            var tile = TileAt(dragStart);
            if (tile != null && Mouse.Capture(tiles)) draggedTile = tile;
            e.Handled = true;
        }

        private void OnTileDrag(object sender, MouseEventArgs e)
        {
            if (draggedTile == null || e.LeftButton != MouseButtonState.Pressed) return;
            var position = e.GetPosition(tiles);
            if (Math.Abs(position.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(position.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            draggedTile.Opacity = 0.55;
            var target = TileAt(position);
            if (target == draggedTile) target = null;
            if (destinationTile == target) return;
            if (destinationTile != null) destinationTile.Opacity = 1;
            destinationTile = target;
            if (destinationTile != null) destinationTile.Opacity = 0.8;
        }

        private void OnTileRelease(object sender, MouseButtonEventArgs e)
        {
            if (!editingTiles) return;
            var source = draggedTile;
            var target = destinationTile == null ? null : (TileAt(e.GetPosition(tiles)) ?? destinationTile);
            ClearTileDrag();
            e.Handled = true;
            if (source != null && target != null && !ReferenceEquals(source, target))
                MoveTile(tiles.Children.IndexOf(source), tiles.Children.IndexOf(target));
        }

        private void ClearTileDrag()
        {
            if (draggedTile != null) draggedTile.Opacity = 1;
            if (destinationTile != null) destinationTile.Opacity = 1;
            draggedTile = destinationTile = null;
            if (Mouse.Captured == tiles) Mouse.Capture(null);
        }

        private void OnTileKey(object sender, KeyEventArgs e)
        {
            if (!editingTiles) return;
            if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; return; }
            int columns = Math.Max(1, tiles.ColumnDefinitions.Count / 2);
            int move;
            switch (e.Key)
            {
                case Key.Left: move = -1; break;
                case Key.Right: move = 1; break;
                case Key.Up: move = -columns; break;
                case Key.Down: move = columns; break;
                default: return;
            }
            var tile = tiles.Children.Cast<UIElement>().FirstOrDefault(item => item.IsKeyboardFocusWithin);
            if (tile == null) return;
            int index = tiles.Children.IndexOf(tile);
            var focus = Keyboard.FocusedElement;
            MoveTile(index, index + move);
            if (focus != null) Keyboard.Focus(focus);
            e.Handled = true;
        }

        private void MoveTile(int from, int to)
        {
            if (!editingTiles || from < 0 || to < 0 || from >= tiles.Children.Count || to >= tiles.Children.Count || from == to) return;
            var tile = tiles.Children[from];
            tiles.Children.RemoveAt(from);
            tiles.Children.Insert(to, tile);
            ArrangeTiles(Math.Max(1, tiles.ColumnDefinitions.Count / 2));
            if (settings == null) return;
            settings.TaskbarQuickTileOrder = string.Join(",", tiles.Children.Cast<UIElement>().Select(AutomationProperties.GetAutomationId));
            if (saveTileOrder != null && !saveTileOrder()) editTilesStatus.Text = "Kart sırası bu oturumda uygulandı. Ayar dosyası kaydedilemedi.";
        }
    }
}
