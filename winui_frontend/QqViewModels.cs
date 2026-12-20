using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using SuzuEmojy.Windows;

namespace SuzuEmojy.WinUI;

public sealed record QqChoice(string Key, string Label);

public sealed class QqStickerRow : INotifyPropertyChanged
{
    private BitmapImage? _preview;

    internal QqStickerRow(ExternalSticker item)
    {
        Item = item;
        var details = new List<string>();
        if (item.Width > 0 && item.Height > 0) details.Add($"{item.Width}×{item.Height}");
        if (item.Animated) details.Add("动图");
        Details = string.Join(" · ", details);
    }

    internal ExternalSticker Item { get; }
    public string Label => Item.Label;
    public string Details { get; }

    public BitmapImage? Preview
    {
        get => _preview;
        set
        {
            if (ReferenceEquals(_preview, value)) return;
            _preview = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preview)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Label;
}
