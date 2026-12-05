using SkiaSharp;
using TuringMonitor.Display;

namespace TuringMonitor.Theme;

public sealed class ThemePainter : IDisposable
{
	private static readonly SKSamplingOptions ImageSampling = new(SKCubicResampler.Mitchell);

	private readonly Dictionary<(int X, int Y), (int Fill, SKColor Color)> _barSig = new();
	private readonly SKCanvas _canvas;
	private readonly FontCache _fonts = new();
	private readonly Dictionary<string, SKImage> _images = new();
	private readonly Dictionary<(int X, int Y), SKRectI> _lastTextRect = new();
	private readonly SKPaint _paint = new();
	private readonly Dictionary<(int X, int Y), (int Sweep, string Text, SKColor Color)> _radialSig = new();
	private readonly TuringScreenRevA? _screen;
	private readonly Dictionary<(int X, int Y), (string Text, SKColor Fg, SKColor Bg, int W, int H, string? BgImage)> _textSig = new();

	public ThemePainter(TuringScreenRevA? screen, int width, int height)
	{
		_screen = screen;
		Frame = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		Frame.Erase(SKColors.Transparent);
		_canvas = new SKCanvas(Frame);
	}

	public SKBitmap Frame { get; }

	public void Dispose()
	{
		_fonts.Dispose();
		foreach (SKImage image in _images.Values)
			image.Dispose();
		_images.Clear();
		_paint.Dispose();
		_canvas.Dispose();
		Frame.Dispose();
	}

	public void DisplayImage(string path, int x, int y, int width, int height)
	{
		SKImage image = LoadImage(path);
		bool resize = width > 0 && height > 0;
		var region = SKRectI.Create(x, y, resize ? width : image.Width, resize ? height : image.Height);

		Prepare(SKColors.White, false);
		_canvas.DrawImage(image, region, ImageSampling, _paint);
		Push(region);
	}

	public void DisplayText(string text, int x, int y, int width, int height, string fontPath, float fontSize,
		SKColor fontColor, SKColor backgroundColor, string? backgroundImage, string align, string anchor)
	{
		if (string.IsNullOrEmpty(text))
			return;

		(string text, SKColor fontColor, SKColor backgroundColor, int width, int height, string? backgroundImage) sig = (text, fontColor, backgroundColor, width, height, backgroundImage);
		if (_textSig.TryGetValue((x, y), out (string Text, SKColor Fg, SKColor Bg, int W, int H, string? BgImage) prevSig) && prevSig == sig)
			return;
		_textSig[(x, y)] = sig;

		using SKPath path = _fonts.Get(fontPath, fontSize).GetTextPath(text, SKPoint.Empty);
		SKRect ink = path.TightBounds;

		int contentW = (int)Math.Ceiling(ink.Width);
		int contentH = (int)Math.Ceiling(ink.Height);
		int boxW = width > 0 ? width : contentW + 1;
		int boxH = height > 0 ? height : contentH + 1;

		char ah = anchor.Length > 0 ? anchor[0] : 'l';
		char av = anchor.Length > 1 ? anchor[1] : 't';
		int left = x - (ah == 'm' ? boxW / 2 : ah == 'r' ? boxW : 0);
		int top = y - (av == 'm' ? boxH / 2 : av is 'b' or 's' or 'd' ? boxH : 0);

		var current = SKRectI.Create(left, top, boxW, boxH);
		SKRectI region = _lastTextRect.TryGetValue((x, y), out SKRectI previous) ? SKRectI.Union(current, previous) : current;
		_lastTextRect[(x, y)] = current;

		float alignDx = align == "center" ? (boxW - contentW) / 2f
			: align == "right" ? boxW - contentW : 0f;

		BeginRegion(region, backgroundColor, backgroundImage);
		_canvas.Translate(left + alignDx - ink.Left, top - ink.Top);
		Prepare(fontColor, true);
		_canvas.DrawPath(path, _paint);
		EndRegion(region);
	}

	public void DisplayRadialBar(int xc, int yc, int radius, int barWidth, double minValue, double maxValue,
		double value, double angleStart, double angleEnd, bool clockwise, SKColor barColor, SKColor barBackgroundColor,
		bool drawBarBackground, string? text, string fontPath, float fontSize, SKColor fontColor,
		SKColor backgroundColor, string? backgroundImage)
	{
		if (radius <= 0 || barWidth <= 0)
			return;

		int diameter = radius * 2;
		value = Math.Clamp(value, minValue, maxValue);
		double fraction = maxValue > minValue ? (value - minValue) / (maxValue - minValue) : 0;
		int innerRadius = Math.Max(0, radius - barWidth);
		double span = AngularSpan(angleStart, angleEnd, clockwise);

		(int, string, SKColor barColor) sig = ((int)Math.Round(span * fraction * 10.0), text ?? string.Empty, barColor);
		if (_radialSig.TryGetValue((xc, yc), out (int Sweep, string Text, SKColor Color) prevSig) && prevSig == sig)
			return;
		_radialSig[(xc, yc)] = sig;

		var region = SKRectI.Create(xc - radius, yc - radius, diameter, diameter);
		BeginRegion(region, backgroundColor, backgroundImage);
		_canvas.Translate(region.Left, region.Top);

		if (drawBarBackground)
			FillRing(diameter, radius, innerRadius, angleStart, span, clockwise, barBackgroundColor);

		FillRing(diameter, radius, innerRadius, angleStart, span * fraction, clockwise, barColor);

		if (!string.IsNullOrEmpty(text))
		{
			SKFont font = _fonts.Get(fontPath, fontSize);
			SKFontMetrics metrics = font.Metrics;
			Prepare(fontColor, true);
			_canvas.DrawText(text, radius, radius - (metrics.Ascent + metrics.Descent) / 2f, SKTextAlign.Center, font, _paint);
		}

		EndRegion(region);
	}

	private static double AngularSpan(double angleStart, double angleEnd, bool clockwise)
	{
		double start = ((angleStart % 360) + 360) % 360;
		double end = ((angleEnd % 360) + 360) % 360;
		double span = clockwise
			? end <= start ? 360 - start + end : end - start
			: start <= end
				? 360 - end + start
				: start - end;
		return span <= 0 ? 360 : span;
	}

	private void FillRing(int diameter, int outerRadius, int innerRadius,
		double startAngle, double sweep, bool clockwise, SKColor color)
	{
		if (sweep <= 0)
			return;

		bool full = sweep >= 360;
		float signedSweep = (float)(clockwise ? sweep : -sweep);
		float start = (float)startAngle;
		var outer = new SKRect(0, 0, diameter - 1, diameter - 1);
		int inset = outerRadius - innerRadius;
		var inner = new SKRect(inset, inset, diameter - 1 - inset, diameter - 1 - inset);

		using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
		if (full)
		{
			path.AddOval(outer);
			if (innerRadius > 0)
				path.AddOval(inner);
		}
		else if (innerRadius > 0)
		{
			path.ArcTo(outer, start, signedSweep, true);
			path.ArcTo(inner, start + signedSweep, -signedSweep, false);
			path.Close();
		}
		else
		{
			path.MoveTo(outer.MidX, outer.MidY);
			path.ArcTo(outer, start, signedSweep, false);
			path.Close();
		}

		Prepare(color, true);
		_canvas.DrawPath(path, _paint);
	}

	public void DisplayProgressBar(int x, int y, int width, int height, double minValue, double maxValue,
		double value, SKColor barColor, bool barOutline, SKColor backgroundColor, string? backgroundImage)
	{
		if (width <= 0 || height <= 0)
			return;

		value = Math.Clamp(value, minValue, maxValue);
		double fraction = maxValue > minValue ? (value - minValue) / (maxValue - minValue) : 0;
		bool horizontal = width > height;
		int fill = (int)(fraction * (horizontal ? width : height)) - 1;

		(int fill, SKColor barColor) sig = (fill, barColor);
		if (_barSig.TryGetValue((x, y), out (int Fill, SKColor Color) prevSig) && prevSig == sig)
			return;
		_barSig[(x, y)] = sig;

		var region = SKRectI.Create(x, y, width, height);
		BeginRegion(region, backgroundColor, backgroundImage);
		Prepare(barColor, false);

		if (fill > 0)
		{
			_canvas.DrawRect(horizontal
				? SKRect.Create(x, y, fill, height - 1)
				: SKRect.Create(x, y + height - 1 - fill, width - 1, fill), _paint);
		}

		if (barOutline)
		{
			_paint.Style = SKPaintStyle.Stroke;
			_canvas.DrawRect(new SKRect(x + 0.5f, y + 0.5f, x + width - 0.5f, y + height - 0.5f), _paint);
		}

		EndRegion(region);
	}

	// Clips to the widget's rectangle and restores what lies underneath it, so the new value replaces the old one.
	private void BeginRegion(SKRectI region, SKColor backgroundColor, string? backgroundImage)
	{
		_canvas.Save();
		_canvas.ClipRect(region);

		if (backgroundImage is null)
		{
			_canvas.Clear(backgroundColor);
			return;
		}

		SKImage background = LoadImage(backgroundImage);
		_canvas.Clear(SKColors.Black);
		Prepare(SKColors.White, false);
		_canvas.DrawImage(background, region, region, new SKSamplingOptions(SKFilterMode.Nearest), _paint);
	}

	private void EndRegion(SKRectI region)
	{
		_canvas.Restore();
		Push(region);
	}

	private void Push(SKRectI region)
	{
		_canvas.Flush();
		_screen?.DisplayRegion(Frame, region);
	}

	private void Prepare(SKColor color, bool antialias)
	{
		_paint.Color = color;
		_paint.IsAntialias = antialias;
		_paint.Style = SKPaintStyle.Fill;
		_paint.StrokeWidth = 1;
	}

	private SKImage LoadImage(string path)
	{
		if (_images.TryGetValue(path, out SKImage? image))
			return image;

		using SKBitmap bitmap = SKBitmap.Decode(path)
		                        ?? throw new InvalidDataException($"Cannot decode image: {path}");
		image = SKImage.FromBitmap(bitmap);
		_images[path] = image;
		return image;
	}
}
