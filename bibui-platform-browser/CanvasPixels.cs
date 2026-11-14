using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Bibui.Platform.Browser;

/// <summary>
/// A frame's pixels as a canvas takes them. Renderers draw BGRA with
/// premultiplied alpha (<see cref="Bibui.Core.Draw.RasterPixels"/>);
/// <c>ImageData</c> is RGBA with straight alpha.
/// </summary>
internal static class CanvasPixels
{
    // Red and blue swapped in each of four pixels: one i8x16.shuffle in WebAssembly.
    private static readonly Vector128<byte> Swap = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);

    /// <summary>
    /// <paramref name="bgra"/> (BGRA8888, premultiplied) as RGBA8888 with
    /// straight alpha, into <paramref name="rgba"/>, which is at least as long.
    /// An opaque pixel only swaps red and blue; a translucent one is divided by
    /// its alpha, rounded to nearest. Four opaque pixels (a page's ground, most
    /// of a frame) are swapped at once where the platform has SIMD.
    /// </summary>
    public static void BgraPremultipliedToRgba(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        if (rgba.Length < bgra.Length) throw new ArgumentException("The RGBA buffer is shorter than the BGRA one.", nameof(rgba));
        var src = MemoryMarshal.Cast<byte, uint>(bgra);
        var dst = MemoryMarshal.Cast<byte, uint>(rgba);
        int i = 0;
        if (Vector128.IsHardwareAccelerated)
        {
            ref byte from = ref MemoryMarshal.GetReference(bgra);
            ref byte to = ref MemoryMarshal.GetReference(rgba);
            var opaque = Vector128.Create(0xFF000000u);
            for (; i + 4 <= src.Length; i += 4)
            {
                var four = Vector128.LoadUnsafe(ref from, (nuint)i * 4);
                if (Vector128.EqualsAll(four.AsUInt32() & opaque, opaque))
                    Vector128.Shuffle(four, Swap).StoreUnsafe(ref to, (nuint)i * 4);
                else
                    for (int j = i; j < i + 4; j++) dst[j] = Pixel(src[j]);
            }
        }
        for (; i < src.Length; i++) dst[i] = Pixel(src[i]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Pixel(uint p)
    {
        // Little-endian: a BGRA pixel reads as 0xAARRGGBB, an RGBA one as 0xAABBGGRR.
        uint a = p >> 24;
        if (a == 255) return (p & 0xFF00FF00) | ((p >> 16) & 0xFF) | ((p & 0xFF) << 16);
        if (a == 0) return 0;
        uint half = a / 2;
        uint r = Math.Min(255u, (((p >> 16) & 0xFF) * 255 + half) / a);
        uint g = Math.Min(255u, (((p >> 8) & 0xFF) * 255 + half) / a);
        uint b = Math.Min(255u, ((p & 0xFF) * 255 + half) / a);
        return (a << 24) | (b << 16) | (g << 8) | r;
    }
}
