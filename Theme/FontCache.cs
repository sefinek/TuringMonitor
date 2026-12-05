using System.Drawing;
using System.Drawing.Text;
using TuringMonitor.Logging;

namespace TuringMonitor.Theme;

public sealed class FontCache : IDisposable
{
	// One collection per file: in a shared one, files of the same family merge and the first loaded style wins.
	private readonly List<PrivateFontCollection> _collections = new();
	private readonly Dictionary<string, FontFamily> _families = new();
	private readonly Dictionary<(string, float), Font> _fonts = new();

	public void Dispose()
	{
		foreach (Font font in _fonts.Values)
			font.Dispose();
		_fonts.Clear();
		foreach (PrivateFontCollection collection in _collections)
			collection.Dispose();
		_collections.Clear();
	}

	public Font Get(string fontPath, float sizePx)
	{
		(string fontPath, float sizePx) key = (fontPath, sizePx);
		if (_fonts.TryGetValue(key, out Font? font))
			return font;

		FontFamily family = GetFamily(fontPath);
		font = new Font(family, sizePx, FontStyle.Regular, GraphicsUnit.Pixel);
		_fonts[key] = font;
		return font;
	}

	private FontFamily GetFamily(string fontPath)
	{
		if (_families.TryGetValue(fontPath, out FontFamily? family))
			return family;

		var collection = new PrivateFontCollection();
		_collections.Add(collection);
		try
		{
			collection.AddFontFile(fontPath);
			family = collection.Families[0];
		}
		catch (Exception ex)
		{
			AppLog.Warn($"Failed to load font '{fontPath}', using a monospace fallback: {ex.Message}");
			family = FontFamily.GenericMonospace;
		}

		_families[fontPath] = family;
		return family;
	}
}
