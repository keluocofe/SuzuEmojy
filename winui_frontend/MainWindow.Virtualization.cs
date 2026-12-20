using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SuzuEmojy.WinUI;

public sealed partial class MainWindow
{
    // The host represents the full extent. Only the viewport and two spare rows on
    // each side have children. Fixed margins avoid one RowDefinition per data row.
    private void RebuildStickerGrid()
    {
        ClearCards(StickerHost, _cards);
        StickerHost.Height = Math.Ceiling((double)_items.Count / Columns) * TileMetrics.TileHeight;
        UpdateQuickViewport();
    }

    private void UpdateQuickViewport()
    {
        if (_closed) return;
        if (RealizeCards(StickerScroll, StickerHost, _cards, _items.Count, Columns,
            TileWidth, TileMetrics.TileHeight, CreateCard, LoadCardThumbnailAsync))
            UpdateSelectionVisuals();
    }

    private void UpdateManagerViewport()
    {
        if (_closed || !IsManagerOpen) return;
        int columns = _managerGridView ? ManagerColumns : 1;
        double width = _managerGridView ? ManagerColumnWidth : ManagerListWidth;
        double height = _managerGridView ? ManagerTileHeight + 2 : 68;
        ManagerGalleryHost.Width = columns * width;
        ManagerGalleryHost.Height = Math.Ceiling((double)_managerItems.Count / columns) * height;
        if (RealizeCards(ManagerGalleryScroll, ManagerGalleryHost, _managerCards,
            _managerItems.Count, columns, width, height, CreateManagerCard, LoadManagerThumbnailAsync))
            UpdateManagerSelectionVisuals();
    }

    private void ScrollToQuickItem(int index)
    {
        double height = TileMetrics.TileHeight;
        double top = index / Columns * height;
        double viewport = StickerScroll.ViewportHeight;
        if (top < StickerScroll.VerticalOffset || viewport <= 0)
            StickerScroll.ChangeView(null, top, null, true);
        else if (top + height > StickerScroll.VerticalOffset + viewport)
            StickerScroll.ChangeView(null, top + height - viewport, null, true);
    }

    private bool RealizeCards(ScrollViewer scroll, Grid host, List<CardVisual> cards, int count,
        int columns, double width, double height, Func<int, CardVisual> create,
        Func<CardVisual, CancellationToken, System.Threading.Tasks.Task> load)
    {
        if (count == 0) return false;
        double viewport = scroll.ViewportHeight > 0 ? scroll.ViewportHeight : 640;
        double top = Math.Clamp(scroll.VerticalOffset - host.Margin.Top, 0, Math.Max(0, host.Height - viewport));
        int start = Math.Max(0, (int)Math.Floor(top / height) - 2) * columns;
        int end = Math.Min(count, ((int)Math.Ceiling((top + viewport) / height) + 2) * columns);

        bool quick = cards == _cards;
        bool changed = false;
        var retained = new HashSet<int>();
        for (int i = cards.Count - 1; i >= 0; i--)
        {
            var card = cards[i];
            // Keep the drag source alive until DropCompleted, including during edge scrolling.
            if ((card.Index >= start && card.Index < end) || (!quick && card.Item.Path == _dragGalleryPath))
            {
                retained.Add(card.Index);
                continue;
            }
            ReleaseCard(card);
            host.Children.Remove(card.Root);
            cards.RemoveAt(i);
            changed = true;
        }
        for (int index = start; index < end; index++)
        {
            if (retained.Contains(index)) continue;
            var card = create(index);
            card.Root.HorizontalAlignment = HorizontalAlignment.Left;
            card.Root.VerticalAlignment = VerticalAlignment.Top;
            card.Root.Margin = new Thickness(index % columns * width + (width - card.Root.Width) / 2,
                index / columns * height + (height - card.Root.Height) / 2, 0, 0);
            host.Children.Add(card.Root);
            cards.Add(card);
            if (quick) _cardRoots.Add(card.Root);
            _ = load(card, card.Lifetime.Token);
            changed = true;
        }
        if (changed) cards.Sort((a, b) => a.Index.CompareTo(b.Index));
        return changed;
    }

    private void ReleaseCard(CardVisual card)
    {
        card.Lifetime.Cancel();
        card.Lifetime.Dispose();
        _cardRoots.Remove(card.Root);
        card.Image.Source = null;
        card.Root.ContextFlyout = null;
        ToolTipService.SetToolTip(card.Root, null);
    }

    private void ClearCards(Grid host, List<CardVisual> cards)
    {
        foreach (var card in cards) ReleaseCard(card);
        cards.Clear();
        host.Children.Clear();
    }
}
