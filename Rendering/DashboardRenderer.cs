using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using TuringMonitor.Sensors;
using TuringMonitor.Theme;

namespace TuringMonitor.Rendering;

public sealed class DashboardRenderer : IDisposable
{
	public const int ClassicStyle = 1;
	public const int LargeStyle = 2;

	private const int HeaderHeight = 64;
	private const int Gap = 8;
	private const int ClassicNetCardHeight = 34;
	private const int TileHeight = 88;
	private const int SideBySideMinWidth = 400;

	private static readonly Color Background = Color.FromArgb(16, 18, 24);
	private static readonly Color CardColor = Color.FromArgb(26, 30, 40);
	private static readonly Color TrackColor = Color.FromArgb(44, 50, 64);
	private static readonly Color TextColor = Color.FromArgb(235, 238, 245);
	private static readonly Color MutedColor = Color.FromArgb(150, 158, 175);

	private static readonly Color CpuColor = ColorTranslator.FromHtml(AccentPalette.Cpu);
	private static readonly Color RamColor = ColorTranslator.FromHtml(AccentPalette.Ram);
	private static readonly Color GpuColor = ColorTranslator.FromHtml(AccentPalette.Gpu);
	private static readonly Color DiskColor = ColorTranslator.FromHtml(AccentPalette.Disk);
	private static readonly Color NetColor = ColorTranslator.FromHtml(AccentPalette.Net);

	private static readonly (double Pos, Color Color)[] GradientStops =
	{
		(0.0, Color.FromArgb(95, 220, 130)),
		(0.5, Color.FromArgb(235, 215, 90)),
		(0.8, Color.FromArgb(245, 160, 70)),
		(1.0, Color.FromArgb(240, 85, 85))
	};

	private readonly Dictionary<Color, SolidBrush> _brushes = new();
	private readonly Font _dateFont = new("Segoe UI", 30f, FontStyle.Regular, GraphicsUnit.Pixel);
	private readonly Font _labelFont = new("Segoe UI Semibold", 18f, FontStyle.Bold, GraphicsUnit.Pixel);
	private readonly StringFormat _labelFormat = new() { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
	private readonly GraphicsPath _path = new();

	private readonly Font _percentFont = new("Segoe UI", 28f, FontStyle.Bold, GraphicsUnit.Pixel);
	private readonly Font _largeStyleValueFont = new("Segoe UI Semibold", 17f, FontStyle.Regular, GraphicsUnit.Pixel);
	private readonly Font _tileDetailFont = new("Segoe UI Semibold", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
	private readonly Font _tileValueFont = new("Segoe UI", 40f, FontStyle.Bold, GraphicsUnit.Pixel);
	private readonly SolidBrush _segmentBrush = new(Color.White);
	private readonly Font _titleFont = new("Segoe UI", 30f, FontStyle.Bold, GraphicsUnit.Pixel);
	private readonly Font _valueFont = new("Segoe UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel);

	private Bitmap? _bitmap;
	private string _cpuLabel = "CPU";

	private string _cpuName = "";
	private MetricSignature? _cpuSig, _ramSig, _gpuSig, _diskSig, _netSig, _uploadSig;
	private string _gpuLabel = "GPU";
	private string _gpuName = "";
	private Graphics? _graphics;

	private (string Time, string Date)? _headerSig;
	private int _height;
	private int _style = LargeStyle;
	private int _width;

	public string TimeFormat { get; set; } = "HH:mm:ss";
	public string DateFormat { get; set; } = "ddd, dd MMM";
	public string Culture { get; set; } = "";
	public int NetLinkMbps { get; set; }
	public string NetUnits { get; set; } = "bytes";

	public int Style
	{
		get => _style;
		set
		{
			if (_style == value)
				return;
			_style = value;
			// Forces a clean canvas, because the other layout leaves its cards behind.
			_width = 0;
		}
	}

	public void Dispose()
	{
		_graphics?.Dispose();
		_bitmap?.Dispose();
		_path.Dispose();
		_labelFormat.Dispose();
		_percentFont.Dispose();
		_largeStyleValueFont.Dispose();
		_tileDetailFont.Dispose();
		_tileValueFont.Dispose();
		_titleFont.Dispose();
		_dateFont.Dispose();
		_labelFont.Dispose();
		_valueFont.Dispose();
		_segmentBrush.Dispose();
		foreach (SolidBrush brush in _brushes.Values)
			brush.Dispose();
		_brushes.Clear();
	}

	public Bitmap Render(SystemStats s, int width, int height)
	{
		Graphics g = EnsureCanvas(width, height);

		DrawHeader(g, width, s.Timestamp);

		bool classic = Style == ClassicStyle;
		bool sideBySide = width >= SideBySideMinWidth;
		int cardW = width - 32;

		int barCards = classic ? 4 : 3;
		int bottomH = classic ? ClassicNetCardHeight : sideBySide ? TileHeight : 2 * TileHeight + Gap;
		int barCardH = Math.Max(34, (height - HeaderHeight - bottomH - (barCards + 1) * Gap) / barCards);

		int y = HeaderHeight;
		CultureInfo culture = ResolveCulture();
		var cpu = new List<(string, Color)> { (FormatClock(s.CpuClockMhz, culture), TextColor) };
		if (s.CpuTempAvailable)
			cpu.Add(($"{s.CpuTempC:0}°C", TempColor(s.CpuTempC)));
		DrawMetric(ref _cpuSig, g, 16, y, cardW, barCardH, CpuLabel(s.CpuName), cpu, s.CpuLoadPercent, CpuColor);
		y += barCardH + Gap;

		DrawMetric(ref _ramSig, g, 16, y, cardW, barCardH, "RAM",
			new[] { (string.Create(culture, $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0.0} GB"), TextColor) }, s.RamUsedPercent, RamColor);
		y += barCardH + Gap;

		if (s.GpuAvailable)
		{
			DrawMetric(ref _gpuSig, g, 16, y, cardW, barCardH, GpuLabel(s.GpuName),
				new[] { ($"{s.GpuTempC:0}°C", TempColor(s.GpuTempC)) }, s.GpuLoadPercent, GpuColor);
		}
		else
		{
			DrawMetric(ref _gpuSig, g, 16, y, cardW, barCardH, "GPU", new[] { ("not detected", TextColor) }, 0, GpuColor, false);
		}

		y += barCardH + Gap;

		string diskLabel = string.IsNullOrEmpty(s.DiskName) ? "DISK" : $"DISK {s.DiskName}";
		string diskUsage = $"{s.DiskUsedGb:0}/{s.DiskTotalGb:0} GB";
		double linkKBps = (NetLinkMbps > 0 ? NetLinkMbps : s.NetLinkMbps) * 125.0;
		(string Text, Color Color) down = (NetRateFormatter.Format(s.NetDownKbps, NetUnits, culture), RateColor(s.NetDownKbps, linkKBps));
		(string Text, Color Color) up = (NetRateFormatter.Format(s.NetUpKbps, NetUnits, culture), RateColor(s.NetUpKbps, linkKBps));

		if (classic)
		{
			DrawMetric(ref _diskSig, g, 16, y, cardW, barCardH, diskLabel,
				new[] { (diskUsage, TextColor) }, s.DiskUsedPercent, DiskColor);
			y += barCardH + Gap;

			DrawMetric(ref _netSig, g, 16, y, cardW, ClassicNetCardHeight, "NETWORK",
				new[] { ($"↓ {down.Text}", down.Color), ($"↑ {up.Text}", up.Color) }, 0, NetColor, false);
		}
		else
		{
			// Wide screens fit all three tiles in one row; narrow ones put the disk above the network pair.
			int diskW = sideBySide ? (cardW - 2 * Gap) / 3 : cardW;
			int netX = sideBySide ? 16 + diskW + Gap : 16;
			int netY = sideBySide ? y : y + TileHeight + Gap;
			int netW = 16 + cardW - netX;
			int downW = (netW - Gap) / 2;

			// Disk usage barely changes, so it gets a large number instead of a progress bar.
			DrawTile(ref _diskSig, g, new Rectangle(16, y, diskW, TileHeight), diskLabel, DiskColor,
				($"{s.DiskUsedPercent:0}%", LoadColor(s.DiskUsedPercent)), diskUsage);
			DrawRateTile(ref _netSig, g, new Rectangle(netX, netY, downW, TileHeight), "↓ DOWN", down);
			DrawRateTile(ref _uploadSig, g, new Rectangle(netX + downW + Gap, netY, netW - downW - Gap, TileHeight), "↑ UP", up);
		}

		return _bitmap!;
	}

	private Graphics EnsureCanvas(int width, int height)
	{
		if (_bitmap is not null && _width == width && _height == height)
			return _graphics!;

		_graphics?.Dispose();
		_bitmap?.Dispose();

		_bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
		_graphics = Graphics.FromImage(_bitmap);
		_graphics.SmoothingMode = SmoothingMode.AntiAlias;
		_graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		_graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
		_graphics.Clear(Background);
		_width = width;
		_height = height;

		_headerSig = null;
		_cpuSig = _ramSig = _gpuSig = _diskSig = _netSig = _uploadSig = null;

		return _graphics;
	}

	private void DrawHeader(Graphics g, int width, DateTime now)
	{
		(string, string) sig = (FormatTime(now), FormatDate(now));
		if (_headerSig is { } prev && prev == sig)
			return;
		_headerSig = sig;

		g.FillRectangle(Brush(Background), 0, 0, width, HeaderHeight);
		DrawString(g, sig.Item2, _dateFont, MutedColor, 16, 8);
		DrawStringRight(g, sig.Item1, _titleFont, TextColor, width - 16, 8);
	}

	private void DrawMetric(ref MetricSignature? cache, Graphics g, int x, int y, int w, int h,
		string label, IReadOnlyList<(string Text, Color Color)> value, double percent, Color accent, bool drawBar = true)
	{
		const int pad = 14;
		const int percentZone = 78;
		const int barH = 10;

		int infoRight = x + w - pad - percentZone;
		int barX = x + pad;
		int barW = infoRight - barX;

		string percentText = drawBar ? $"{percent:0}%" : string.Empty;
		int percentColorArgb = drawBar ? LoadColor(percent).ToArgb() : 0;
		int fillPx = drawBar && barW >= barH ? (int)Math.Round(barW * Math.Clamp(percent, 0, 100) / 100.0) : 0;

		var sig = new MetricSignature(label, BuildValuesKey(value), percentText, percentColorArgb, fillPx);
		if (cache is { } prevSig && prevSig == sig)
			return;
		cache = sig;

		FillRoundedRect(g, new Rectangle(x, y, w, h), 8, CardColor);

		// Narrow cards keep the small values, otherwise the hardware names get cut off.
		bool largeValues = Style != ClassicStyle && _width >= SideBySideMinWidth;
		Font valueFont = largeValues ? _largeStyleValueFont : _valueFont;

		if (!drawBar)
		{
			DrawString(g, label, _labelFont, accent, x + pad, y + (h - _labelFont.GetHeight()) / 2f);
			DrawSegmentsRight(g, value, valueFont, x + w - pad, y + (h - valueFont.GetHeight()) / 2f);
			return;
		}

		_segmentBrush.Color = Color.FromArgb(percentColorArgb);
		float percentW = MeasureWidth(g, percentText, _percentFont);
		g.DrawString(percentText, _percentFont, _segmentBrush,
			x + w - pad - percentW, y + (h - _percentFont.GetHeight()) / 2f - 2, StringFormat.GenericTypographic);

		float valuesLeft = DrawSegmentsRight(g, value, valueFont, infoRight, y + (largeValues ? 2 : 4));
		g.DrawString(label, _labelFont, Brush(accent), new RectangleF(x + pad, y + 2, valuesLeft - x - pad - 4, _labelFont.GetHeight(g) + 1), _labelFormat);

		int barY = y + h - 15;
		if (barW < barH)
			return;

		FillRoundedRect(g, new Rectangle(barX, barY, barW, barH), 5, TrackColor);

		if (fillPx > 0)
			FillRoundedRect(g, new Rectangle(barX, barY, Math.Max(fillPx, barH), barH), 5, accent);
	}

	private void DrawRateTile(ref MetricSignature? cache, Graphics g, Rectangle card, string label, (string Text, Color Color) rate)
	{
		int space = rate.Text.LastIndexOf(' ');
		DrawTile(ref cache, g, card, label, NetColor, (rate.Text[..space], rate.Color), rate.Text[(space + 1)..]);
	}

	private void DrawTile(ref MetricSignature? cache, Graphics g, Rectangle card, string label, Color accent,
		(string Text, Color Color) value, string detail)
	{
		var sig = new MetricSignature(label, detail, value.Text, value.Color.ToArgb(), 0);
		if (cache == sig)
			return;
		cache = sig;

		FillRoundedRect(g, card, 8, CardColor);
		DrawStringCentered(g, label, _labelFont, accent, card, card.Y + 5);
		DrawStringCentered(g, value.Text, _tileValueFont, value.Color, card, card.Y + 20);
		DrawStringCentered(g, detail, _tileDetailFont, TextColor, card, card.Y + 64);
	}

	private void DrawStringCentered(Graphics g, string text, Font font, Color color, Rectangle card, float y)
	{
		float x = card.X + (card.Width - MeasureWidth(g, text, font)) / 2f;
		g.DrawString(text, font, Brush(color), x, y, StringFormat.GenericTypographic);
	}

	private static string BuildValuesKey(IReadOnlyList<(string Text, Color Color)> value)
	{
		return string.Join('|', value.Select(v => v.Text + '#' + v.Color.ToArgb()));
	}

	private string FormatTime(DateTime now)
	{
		return FormatTime(now, TimeFormat, ResolveCulture());
	}

	private string FormatDate(DateTime now)
	{
		return FormatDate(now, DateFormat, ResolveCulture());
	}

	private CultureInfo ResolveCulture()
	{
		return ResolveCulture(Culture);
	}

	public static CultureInfo ResolveCulture(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return CultureInfo.CurrentCulture;
		try
		{
			return CultureInfo.GetCultureInfo(name);
		}
		catch (CultureNotFoundException)
		{
			return CultureInfo.CurrentCulture;
		}
	}

	public static string FormatTime(DateTime now, string? format, CultureInfo culture)
	{
		return SafeFormat(now, format, "HH:mm:ss", culture);
	}

	public static string FormatDate(DateTime now, string? format, CultureInfo culture)
	{
		return SafeFormat(now, format, "ddd, dd MMM", culture);
	}

	private static string SafeFormat(DateTime now, string? format, string fallback, CultureInfo culture)
	{
		if (string.IsNullOrWhiteSpace(format))
			return now.ToString(fallback, culture);
		try
		{
			return now.ToString(format, culture);
		}
		catch (FormatException)
		{
			return now.ToString(fallback, culture);
		}
	}

	private static Color LoadColor(double percent)
	{
		return Gradient(percent / 100.0);
	}

	private static Color TempColor(double celsius)
	{
		return Gradient((celsius - 35.0) / 65.0);
	}

	private static Color RateColor(double kbps, double linkKBps)
	{
		return linkKBps > 0 ? Gradient(kbps / linkKBps) : TextColor;
	}

	private static Color Gradient(double t)
	{
		t = Math.Clamp(t, 0, 1);
		for (int i = 1; i < GradientStops.Length; i++)
		{
			if (t > GradientStops[i].Pos)
				continue;

			(double p0, Color c0) = GradientStops[i - 1];
			(double p1, Color c1) = GradientStops[i];
			return Lerp(c0, c1, (t - p0) / (p1 - p0));
		}

		return GradientStops[^1].Color;
	}

	private static Color Lerp(Color a, Color b, double f)
	{
		return Color.FromArgb(
			(int)(a.R + (b.R - a.R) * f),
			(int)(a.G + (b.G - a.G) * f),
			(int)(a.B + (b.B - a.B) * f));
	}

	private SolidBrush Brush(Color color)
	{
		if (!_brushes.TryGetValue(color, out SolidBrush? brush))
		{
			brush = new SolidBrush(color);
			_brushes[color] = brush;
		}

		return brush;
	}

	private void DrawString(Graphics g, string text, Font font, Color color, float x, float y)
	{
		g.DrawString(text, font, Brush(color), x, y);
	}

	private void DrawStringRight(Graphics g, string text, Font font, Color color, float right, float y)
	{
		SizeF size = g.MeasureString(text, font);
		g.DrawString(text, font, Brush(color), right - size.Width, y);
	}

	private float DrawSegmentsRight(Graphics g, IReadOnlyList<(string Text, Color Color)> segments, Font font, float right, float y)
	{
		const float gap = 12f;
		Span<float> widths = segments.Count <= 8 ? stackalloc float[segments.Count] : new float[segments.Count];
		float total = 0f;
		for (int i = 0; i < segments.Count; i++)
		{
			widths[i] = MeasureWidth(g, segments[i].Text, font);
			total += widths[i];
			if (i > 0)
				total += gap;
		}

		float cx = right - total;
		for (int i = 0; i < segments.Count; i++)
		{
			if (i > 0)
				cx += gap;
			_segmentBrush.Color = segments[i].Color;
			g.DrawString(segments[i].Text, font, _segmentBrush, cx, y, StringFormat.GenericTypographic);
			cx += widths[i];
		}

		return right - total;
	}

	private static float MeasureWidth(Graphics g, string text, Font font)
	{
		return g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
	}

	private void FillRoundedRect(Graphics g, Rectangle rect, int radius, Color color)
	{
		int d = radius * 2;
		_path.Reset();
		_path.AddArc(rect.X, rect.Y, d, d, 180, 90);
		_path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
		_path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
		_path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
		_path.CloseFigure();
		g.FillPath(Brush(color), _path);
	}

	private string CpuLabel(string name)
	{
		if (name != _cpuName)
		{
			_cpuName = name;
			_cpuLabel = CleanCpu(name);
		}

		return _cpuLabel;
	}

	private string GpuLabel(string name)
	{
		if (name != _gpuName)
		{
			_gpuName = name;
			_gpuLabel = CleanGpu(name);
		}

		return _gpuLabel;
	}

	private static string CleanCpu(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "CPU";

		string s = name;
		int at = s.IndexOf('@');
		if (at >= 0)
			s = s[..at];
		int with = s.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
		if (with >= 0)
			s = s[..with];

		s = s.Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
			.Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
			.Replace(" CPU", "", StringComparison.OrdinalIgnoreCase)
			.Replace(" Processor", "", StringComparison.OrdinalIgnoreCase);

		s = CollapseSpaces(s);
		return s.Length == 0 ? "CPU" : s;
	}

	private static string CleanGpu(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "GPU";

		string s = name
			.Replace("NVIDIA ", "", StringComparison.OrdinalIgnoreCase)
			.Replace(" GPU", "", StringComparison.OrdinalIgnoreCase);

		s = CollapseSpaces(s);
		return s.Length == 0 ? "GPU" : s;
	}

	private static string CollapseSpaces(string s)
	{
		return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
	}

	private static string FormatClock(double mhz, CultureInfo culture)
	{
		return mhz <= 0 ? "- GHz" : string.Create(culture, $"{mhz / 1000.0:0.00} GHz");
	}

	private readonly record struct MetricSignature(string Label, string Values, string PercentText, int PercentColorArgb, int FillPx);
}
