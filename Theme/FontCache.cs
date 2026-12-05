using SkiaSharp;
using TuringMonitor.Logging;

namespace TuringMonitor.Theme;

public sealed class FontCache : IDisposable
{
	private readonly Dictionary<(string Path, float Size), SKFont> _fonts = new();
	private readonly Dictionary<string, SKTypeface> _typefaces = new();

	public void Dispose()
	{
		foreach (SKFont font in _fonts.Values)
			font.Dispose();
		_fonts.Clear();
		foreach (SKTypeface typeface in _typefaces.Values)
			typeface.Dispose();
		_typefaces.Clear();
	}

	public SKFont Get(string fontPath, float sizePx)
	{
		if (_fonts.TryGetValue((fontPath, sizePx), out SKFont? font))
			return font;

		font = new SKFont(GetTypeface(fontPath), sizePx)
		{
			Edging = SKFontEdging.Antialias,
			Hinting = SKFontHinting.None,
			LinearMetrics = true,
			Subpixel = true
		};
		_fonts[(fontPath, sizePx)] = font;
		return font;
	}

	private SKTypeface GetTypeface(string fontPath)
	{
		if (_typefaces.TryGetValue(fontPath, out SKTypeface? typeface))
			return typeface;

		typeface = SKTypeface.FromFile(fontPath);
		if (typeface is null)
		{
			AppLog.Warn($"Failed to load font '{fontPath}', using Consolas");
			typeface = SKTypeface.FromFamilyName("Consolas");
		}

		_typefaces[fontPath] = typeface;
		return typeface;
	}
}
