using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SuzuEmojy.WinUI.Services;

internal sealed record PanelPreferences(
    int? Dpi,
    bool RoundCorners,
    bool HideOnMouseLeave,
    bool HideOnFocusLost,
    bool HideOnDoubleClickBlank,
    bool HideOnDoubleClickPlaceholder,
    bool HideAfterInsert,
    string[] Favorites)
{
    internal static PanelPreferences Default { get; } = new(
        null, true, false, false, true, false, true, []);
}

/// <summary>Stores panel-only options in winui-panel.json next to the library.</summary>
internal static class PanelPreferencesStore
{
    private const string FileName = "winui-panel.json";
    private const int MinDpi = 48;
    private const int MaxDpi = 480;

    internal static PanelPreferences Read(string dataRoot)
    {
        var fallback = PanelPreferences.Default;
        try
        {
            var path = Path.Combine(dataRoot, FileName);
            if (!File.Exists(path)) return fallback;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return fallback;

            int? dpi = null;
            if (root.TryGetProperty("dpi", out var dpiValue) &&
                dpiValue.ValueKind == JsonValueKind.Number &&
                dpiValue.TryGetInt32(out int parsedDpi) &&
                parsedDpi is >= MinDpi and <= MaxDpi)
                dpi = parsedDpi;

            var favorites = new List<string>();
            if (root.TryGetProperty("favorites", out var favoritesValue) &&
                favoritesValue.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in favoritesValue.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String &&
                        item.GetString() is { Length: > 0 } name)
                        favorites.Add(name);
                }
            }

            return new PanelPreferences(
                dpi,
                ReadBool(root, "round_corners", fallback.RoundCorners),
                ReadBool(root, "hide_on_mouse_leave", fallback.HideOnMouseLeave),
                ReadBool(root, "hide_on_focus_lost", fallback.HideOnFocusLost),
                ReadBool(root, "hide_on_double_click_blank", fallback.HideOnDoubleClickBlank),
                ReadBool(root, "hide_on_double_click_placeholder", fallback.HideOnDoubleClickPlaceholder),
                ReadBool(root, "hide_after_insert", fallback.HideAfterInsert),
                favorites.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return fallback;
        }
    }

    internal static void Write(string dataRoot, PanelPreferences preferences)
    {
        if (preferences.Dpi is < MinDpi or > MaxDpi)
            throw new ArgumentOutOfRangeException(nameof(preferences), "面板 DPI 超出范围。");
        Directory.CreateDirectory(dataRoot);
        var path = Path.Combine(dataRoot, FileName);
        var temporary = path + ".tmp";
        try
        {
            using (var buffer = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("dpi");
                    if (preferences.Dpi is int dpi) writer.WriteNumberValue(dpi);
                    else writer.WriteNullValue();
                    writer.WriteBoolean("round_corners", preferences.RoundCorners);
                    writer.WriteBoolean("hide_on_mouse_leave", preferences.HideOnMouseLeave);
                    writer.WriteBoolean("hide_on_focus_lost", preferences.HideOnFocusLost);
                    writer.WriteBoolean("hide_on_double_click_blank", preferences.HideOnDoubleClickBlank);
                    writer.WriteBoolean("hide_on_double_click_placeholder", preferences.HideOnDoubleClickPlaceholder);
                    writer.WriteBoolean("hide_after_insert", preferences.HideAfterInsert);
                    writer.WriteStartArray("favorites");
                    foreach (var favorite in preferences.Favorites) writer.WriteStringValue(favorite);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                File.WriteAllBytes(temporary, buffer.ToArray());
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool ReadBool(JsonElement root, string property, bool fallback) =>
        root.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
