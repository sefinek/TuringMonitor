using System.Globalization;
using SkiaSharp;

namespace TuringMonitor.Theme;

public static class ColorParser
{
	public static SKColor Parse(object? value, SKColor fallback)
	{
		switch (value)
		{
			case string text:
				return ParseString(text, fallback);
			case IEnumerable<object> list:
			{
				string[] parts = list.Select(v => v?.ToString() ?? string.Empty).ToArray();
				return FromParts(parts, fallback);
			}
			default:
				return fallback;
		}
	}

	private static SKColor ParseString(string text, SKColor fallback)
	{
		text = text.Trim();
		if (text.StartsWith('#'))
		{
			if (int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex))
				return new SKColor(0xFF000000 | (uint)hex);
			return fallback;
		}

		return FromParts(text.Split(','), fallback);
	}

	private static SKColor FromParts(string[] parts, SKColor fallback)
	{
		if (parts.Length >= 3
		    && int.TryParse(parts[0].Trim(), out int r)
		    && int.TryParse(parts[1].Trim(), out int g)
		    && int.TryParse(parts[2].Trim(), out int b))
			return new SKColor(Clamp(r), Clamp(g), Clamp(b));

		return fallback;
	}

	private static byte Clamp(int v)
	{
		return (byte)Math.Clamp(v, 0, 255);
	}
}
