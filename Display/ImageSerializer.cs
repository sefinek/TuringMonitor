using System.Runtime.InteropServices;
using SkiaSharp;

namespace TuringMonitor.Display;

internal static class ImageSerializer
{
	public static void WriteRgb565LittleEndian(SKBitmap image, SKRectI region, Span<byte> output)
	{
		if (image.ColorType != SKColorType.Bgra8888)
			throw new ArgumentException("Source bitmap must be BGRA8888.", nameof(image));
		if (output.Length < region.Width * region.Height * 2)
			throw new ArgumentException("Destination buffer is too small.", nameof(output));

		ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(image.GetPixelSpan());
		Span<ushort> target = MemoryMarshal.Cast<byte, ushort>(output);
		int stride = image.RowBytes / sizeof(uint);

		for (int y = 0; y < region.Height; y++)
		{
			ReadOnlySpan<uint> source = pixels.Slice((region.Top + y) * stride + region.Left, region.Width);
			Span<ushort> row = target.Slice(y * region.Width, region.Width);

			for (int x = 0; x < source.Length; x++)
			{
				uint p = source[x];
				row[x] = (ushort)(((p >> 8) & 0xF800) | ((p >> 5) & 0x07E0) | ((p >> 3) & 0x001F));
			}
		}
	}
}
