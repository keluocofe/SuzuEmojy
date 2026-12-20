using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using SuzuEmojy.WinUI.Native;
using SuzuEmojy.Windows.Desktop;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace SuzuEmojy.WinUI.Services;

/// <summary>
/// Writes a sticker to the Windows clipboard as a real file list, a DIBV5 with a
/// straight alpha channel, and (for PNG files) the original PNG bytes. This keeps
/// animations and transparency for chat clients, unlike a plain GDI bitmap.
/// </summary>
internal static class StickerClipboard
{
    private const uint CfHdrop = 15;
    private const uint CfDibv5 = 17;
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;
    private static readonly uint PngFormat = NativeMethods.RegisterClipboardFormatW("PNG");

    internal static async Task<(bool Ok, string? Error)> SetImageAsync(IntPtr owner, string path, uint expected)
    {
        byte[] fileBytes;
        try
        {
            fileBytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
        }
        catch (Exception readFailure) when (readFailure is IOException or UnauthorizedAccessException)
        {
            return (false, readFailure.Message);
        }

        byte[]? dib = null;
        string? decodeError = null;
        try
        {
            dib = await BuildDibV5Async(fileBytes).ConfigureAwait(true);
        }
        catch (Exception decodeFailure) when (decodeFailure is not OutOfMemoryException)
        {
            decodeError = decodeFailure.Message;
        }

        byte[] dropFiles = BuildDropFiles(path);
        byte[]? png = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                      Path.GetExtension(path).Equals(".apng", StringComparison.OrdinalIgnoreCase)
            ? fileBytes
            : null;

        var (ok, error) = WriteClipboard(owner, dropFiles, dib, png, expected);
        if (!ok) return (false, error);
        return (true, decodeError);
    }

    private static async Task<byte[]?> BuildDibV5Async(byte[] fileBytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(fileBytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);
        int width = checked((int)decoder.OrientedPixelWidth);
        int height = checked((int)decoder.OrientedPixelHeight);
        if (width <= 0 || height <= 0) return null;
        if ((long)width * height > 16_000_000L) return null; // Keep giant photos off the clipboard bitmap path.

        var provider = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
        var pixels = provider.DetachPixelData();
        if (pixels.Length != width * height * 4) return null;

        // DIBV5 rows are bottom-up and its alpha channel is straight, while WIC
        // hands us premultiplied BGRA. Convert while flipping the rows.
        var bottomUp = new byte[pixels.Length];
        for (int y = 0; y < height; y++)
        {
            int sourceRow = (height - 1 - y) * width * 4;
            int targetRow = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int source = sourceRow + x * 4;
                int target = targetRow + x * 4;
                byte alpha = pixels[source + 3];
                if (alpha == 0)
                {
                    bottomUp[target] = 0;
                    bottomUp[target + 1] = 0;
                    bottomUp[target + 2] = 0;
                    bottomUp[target + 3] = 0;
                }
                else if (alpha == 255)
                {
                    bottomUp[target] = pixels[source];
                    bottomUp[target + 1] = pixels[source + 1];
                    bottomUp[target + 2] = pixels[source + 2];
                    bottomUp[target + 3] = 255;
                }
                else
                {
                    bottomUp[target] = (byte)Math.Min(255, (pixels[source] * 255 + alpha / 2) / alpha);
                    bottomUp[target + 1] = (byte)Math.Min(255, (pixels[source + 1] * 255 + alpha / 2) / alpha);
                    bottomUp[target + 2] = (byte)Math.Min(255, (pixels[source + 2] * 255 + alpha / 2) / alpha);
                    bottomUp[target + 3] = alpha;
                }
            }
        }

        using var buffer = new MemoryStream(124 + bottomUp.Length);
        using var header = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        header.Write(124u);                         // bV5Size
        header.Write(width);                        // bV5Width
        header.Write(height);                       // bV5Height (positive: bottom-up)
        header.Write((ushort)1);                    // bV5Planes
        header.Write((ushort)32);                   // bV5BitCount
        header.Write(3u);                           // BI_BITFIELDS
        header.Write((uint)bottomUp.Length);        // bV5SizeImage
        header.Write(0);                            // bV5XPelsPerMeter
        header.Write(0);                            // bV5YPelsPerMeter
        header.Write(0u);                           // bV5ClrUsed
        header.Write(0u);                           // bV5ClrImportant
        header.Write(0x00FF0000u);                  // red mask
        header.Write(0x0000FF00u);                  // green mask
        header.Write(0x000000FFu);                  // blue mask
        header.Write(0xFF000000u);                  // alpha mask
        header.Write(0x73524742u);                  // LCS_sRGB
        for (int i = 0; i < 9; i++) header.Write(0u); // CIEXYZTRIPLE endpoints
        header.Write(0u);                           // gamma red
        header.Write(0u);                           // gamma green
        header.Write(0u);                           // gamma blue
        header.Write(0u);                           // bV5Intent
        header.Write(0u);                           // bV5ProfileData
        header.Write(0u);                           // bV5ProfileSize
        header.Write(0u);                           // bV5Reserved
        header.Write(bottomUp);
        header.Flush();
        return buffer.ToArray();
    }

    private static byte[] BuildDropFiles(string path)
    {
        var pathBytes = Encoding.Unicode.GetBytes(path + "\0\0");
        var drop = new byte[20 + pathBytes.Length];
        BitConverter.GetBytes(20).CopyTo(drop, 0);   // DROPFILES.pFiles
        BitConverter.GetBytes(1).CopyTo(drop, 16);   // DROPFILES.fWide
        pathBytes.CopyTo(drop, 20);
        return drop;
    }

    private static (bool Ok, string? Error) WriteClipboard(IntPtr owner, byte[] dropFiles, byte[]? dib, byte[]? png, uint expected)
    {
        if (!OpenClipboardWithRetry(owner))
            return (false, "剪贴板正被其他程序占用。");

        try
        {
            if (FileClipboard.Sequence != expected) return (false, "剪贴板已变化，已取消复制。");
            if (!NativeMethods.EmptyClipboard())
                return (false, "无法清空剪贴板。");

            bool any = false;
            string? error = null;
            if (SetBytes(CfHdrop, dropFiles, ref error)) any = true;

            if (dib is not null)
            {
                if (SetBytes(CfDibv5, dib, ref error)) any = true;
            }
            if (png is not null && PngFormat != 0)
            {
                if (SetBytes(PngFormat, png, ref error)) any = true;
            }
            return any ? (true, null) : (false, error ?? "无法写入剪贴板。");
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static bool SetBytes(uint format, byte[] bytes, ref string? error)
    {
        IntPtr memory = NativeMethods.GlobalAlloc(GmemMoveable | GmemZeroInit, (UIntPtr)bytes.Length);
        if (memory == IntPtr.Zero)
        {
            error = "内存不足，无法写入剪贴板。";
            return false;
        }
        IntPtr pointer = NativeMethods.GlobalLock(memory);
        if (pointer == IntPtr.Zero)
        {
            NativeMethods.GlobalFree(memory);
            error = "无法锁定剪贴板内存。";
            return false;
        }
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(memory);
        }

        if (NativeMethods.SetClipboardData(format, memory) == IntPtr.Zero)
        {
            int win32 = Marshal.GetLastWin32Error();
            NativeMethods.GlobalFree(memory);
            error = "SetClipboardData 失败（错误 " + win32 + "）。";
            return false;
        }
        return true;
    }

    private static bool OpenClipboardWithRetry(IntPtr owner)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (NativeMethods.OpenClipboard(owner)) return true;
            System.Threading.Thread.Sleep(45);
        }
        return false;
    }
}
