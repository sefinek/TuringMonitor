using System.Drawing;
using System.Drawing.Imaging;

namespace TuringMonitor.Display;

internal static class ImageSerializer
{
	public static void WriteRgb565LittleEndian(Bitmap image, Rectangle region, byte[] output)
	{
		if (output.Length < region.Width * region.Height * 2)
			throw new ArgumentException("Destination buffer is too small.", nameof(output));

		BitmapData data = image.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
		try
		{
			unsafe
			{
				fixed (byte* outBase = output)
				{
					ushort* target = (ushort*)outBase;
					for (int y = 0; y < region.Height; y++)
					{
						uint* row = (uint*)((byte*)data.Scan0 + y * data.Stride);
						for (int x = 0; x < region.Width; x++)
						{
							uint p = row[x];
							*target++ = (ushort)(((p >> 8) & 0xF800) | ((p >> 5) & 0x07E0) | ((p >> 3) & 0x001F));
						}
					}
				}
			}
		}
		finally
		{
			image.UnlockBits(data);
		}
	}
}
