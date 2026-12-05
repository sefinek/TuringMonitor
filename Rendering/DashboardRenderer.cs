using System.Globalization;
using SkiaSharp;
using TuringMonitor.Sensors;
using TuringMonitor.Theme;

namespace TuringMonitor.Rendering;

public sealed class DashboardRenderer : IDisposable
{
	private const int HeaderHeight = 64;
	private const int HeaderPadding = 21;
	private const int LabelInset = 3;

	private static readonly SKColor Background = new(16, 18, 24);
	private static readonly SKColor CardColor = new(26, 30, 40);
	private static readonly SKColor TrackColor = new(44, 50, 64);
	private static readonly SKColor TextColor = new(235, 238, 245);
	private static readonly SKColor MutedColor = new(150, 158, 175);

	private static readonly SKColor CpuColor = SKColor.Parse(AccentPalette.Cpu);
	private static readonly SKColor RamColor = SKColor.Parse(AccentPalette.Ram);
	private static readonly SKColor GpuColor = SKColor.Parse(AccentPalette.Gpu);
	private static readonly SKColor DiskColor = SKColor.Parse(AccentPalette.Disk);
	private static readonly SKColor NetColor = SKColor.Parse(AccentPalette.Net);

	private static readonly (double Pos, SKColor Color)[] GradientStops =
	{
		(0.0, new SKColor(95, 220, 130)),
		(0.5, new SKColor(235, 215, 90)),
		(0.8, new SKColor(245, 160, 70)),
		(1.0, new SKColor(240, 85, 85))
	};

	private readonly SKFont _dateFont = CreateFont(SKFontStyle.Normal, 30);
	private readonly SKFont _labelFont = CreateFont(SKFontStyle.Bold, 18);
	private readonly SKPaint _paint = new() { IsAntialias = true };
	private readonly SKFont _percentFont = CreateFont(SKFontStyle.Bold, 28);
	private readonly SKFont _titleFont = CreateFont(SKFontStyle.Bold, 30);
	private readonly SKFont _valueFont = CreateFont(SKFontStyle.Normal, 15);

	private SKBitmap? _bitmap;
	private SKCanvas? _canvas;
	private string _cpuLabel = "CPU";

	private string _cpuName = "";
	private MetricSignature? _cpuSig, _ramSig, _gpuSig, _diskSig, _netSig;
	private string _gpuLabel = "GPU";
	private string _gpuName = "";

	private (string Time, string Date)? _headerSig;
	private int _height;
	private int _width;

	public string TimeFormat { get; set; } = "HH:mm:ss";
	public string DateFormat { get; set; } = "ddd, dd MMM";
	public string Culture { get; set; } = "";
	public int NetLinkMbps { get; set; }
	public string NetUnits { get; set; } = "bytes";

	public void Dispose()
	{
		_canvas?.Dispose();
		_bitmap?.Dispose();
		DisposeFont(_percentFont);
		DisposeFont(_titleFont);
		DisposeFont(_dateFont);
		DisposeFont(_labelFont);
		DisposeFont(_valueFont);
		_paint.Dispose();
	}

	private static SKFont CreateFont(SKFontStyle style, float size)
	{
		return new SKFont(SKTypeface.FromFamilyName("Segoe UI", style), size) { Edging = SKFontEdging.Antialias };
	}

	private static void DisposeFont(SKFont font)
	{
		font.Typeface.Dispose();
		font.Dispose();
	}

	public SKBitmap Render(SystemStats s, int width, int height)
	{
		SKCanvas g = EnsureCanvas(width, height);

		DrawHeader(g, width, s.Timestamp);

		const int gap = 8;
		const int netCardH = 34;
		int cardW = width - 32;

		int barCardH = Math.Max(34, (height - HeaderHeight - gap - netCardH - 4 * gap) / 4);

		int y = HeaderHeight;
		var cpu = new List<(string, SKColor)> { ($"{FormatClock(s.CpuClockMhz)}", TextColor) };
		if (s.CpuTempAvailable)
			cpu.Add(($"{s.CpuTempC:0}°C", TempColor(s.CpuTempC)));
		DrawMetric(ref _cpuSig, g, 16, y, cardW, barCardH, CpuLabel(s.CpuName), cpu, s.CpuLoadPercent, CpuColor);
		y += barCardH + gap;

		DrawMetric(ref _ramSig, g, 16, y, cardW, barCardH, "RAM",
			new[] { ($"{s.RamUsedGb:0.0}/{s.RamTotalGb:0.0} GB", TextColor) }, s.RamUsedPercent, RamColor);
		y += barCardH + gap;

		if (s.GpuAvailable)
		{
			DrawMetric(ref _gpuSig, g, 16, y, cardW, barCardH, GpuLabel(s.GpuName),
				new[] { ($"{s.GpuTempC:0}°C", TempColor(s.GpuTempC)) }, s.GpuLoadPercent, GpuColor);
		}
		else
			DrawMetric(ref _gpuSig, g, 16, y, cardW, barCardH, "GPU", new[] { ("no NVIDIA", TextColor) }, 0, GpuColor, false);

		y += barCardH + gap;

		string diskLabel = string.IsNullOrEmpty(s.DiskName) ? "DISK" : $"DISK {s.DiskName}";
		DrawMetric(ref _diskSig, g, 16, y, cardW, barCardH, diskLabel,
			new[] { ($"{s.DiskUsedGb:0}/{s.DiskTotalGb:0} GB", TextColor) }, s.DiskUsedPercent, DiskColor);
		y += barCardH + gap;

		double linkKBps = (NetLinkMbps > 0 ? NetLinkMbps : s.NetLinkMbps) * 125.0;
		DrawMetric(ref _netSig, g, 16, y, cardW, netCardH, "NETWORK", new[]
		{
			($"↓ {NetRateFormatter.Format(s.NetDownKbps, NetUnits)}", RateColor(s.NetDownKbps, linkKBps)),
			($"↑ {NetRateFormatter.Format(s.NetUpKbps, NetUnits)}", RateColor(s.NetUpKbps, linkKBps))
		}, 0, NetColor, false);

		g.Flush();
		return _bitmap!;
	}

	private SKCanvas EnsureCanvas(int width, int height)
	{
		if (_bitmap is not null && _width == width && _height == height)
			return _canvas!;

		_canvas?.Dispose();
		_bitmap?.Dispose();

		_bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		_canvas = new SKCanvas(_bitmap);
		_canvas.Clear(Background);
		_width = width;
		_height = height;

		_headerSig = null;
		_cpuSig = _ramSig = _gpuSig = _diskSig = _netSig = null;

		return _canvas;
	}

	private void DrawHeader(SKCanvas g, int width, DateTime now)
	{
		(string, string) sig = (FormatTime(now), FormatDate(now));
		if (_headerSig is { } prev && prev == sig)
			return;
		_headerSig = sig;

		g.DrawRect(SKRect.Create(0, 0, width, HeaderHeight), Paint(Background));
		DrawString(g, sig.Item1, _titleFont, TextColor, HeaderPadding, 8);
		DrawString(g, sig.Item2, _dateFont, MutedColor, width - HeaderPadding, 8, SKTextAlign.Right);
	}

	private void DrawMetric(ref MetricSignature? cache, SKCanvas g, int x, int y, int w, int h,
		string label, IReadOnlyList<(string Text, SKColor Color)> value, double percent, SKColor accent, bool drawBar = true)
	{
		const int pad = 14;
		const int percentZone = 78;
		const int barH = 10;

		int infoRight = x + w - pad - percentZone;
		int barX = x + pad;
		int barW = infoRight - barX;

		string percentText = drawBar ? $"{percent:0}%" : string.Empty;
		SKColor percentColor = drawBar ? LoadColor(percent) : SKColors.Empty;
		int fillPx = drawBar && barW >= barH ? (int)Math.Round(barW * Math.Clamp(percent, 0, 100) / 100.0) : 0;

		var sig = new MetricSignature(label, BuildValuesKey(value), percentText, percentColor, fillPx);
		if (cache is { } prevSig && prevSig == sig)
			return;
		cache = sig;

		FillRoundedRect(g, SKRect.Create(x, y, w, h), 8, CardColor);

		if (!drawBar)
		{
			DrawString(g, label, _labelFont, accent, x + pad + LabelInset, y + (h - _labelFont.Spacing) / 2f);
			DrawSegmentsRight(g, value, _valueFont, x + w - pad, y + (h - _valueFont.Spacing) / 2f);
			return;
		}

		DrawString(g, percentText, _percentFont, percentColor, x + w - pad, y + (h - _percentFont.Spacing) / 2f - 2, SKTextAlign.Right);
		DrawString(g, label, _labelFont, accent, x + pad + LabelInset, y + 2);
		DrawSegmentsRight(g, value, _valueFont, infoRight, y + 4);

		int barY = y + h - 15;
		if (barW < barH)
			return;

		FillRoundedRect(g, SKRect.Create(barX, barY, barW, barH), 5, TrackColor);

		if (fillPx > 0)
			FillRoundedRect(g, SKRect.Create(barX, barY, Math.Max(fillPx, barH), barH), 5, accent);
	}

	private static string BuildValuesKey(IReadOnlyList<(string Text, SKColor Color)> value)
	{
		return string.Join('|', value.Select(v => v.Text + '#' + (uint)v.Color));
	}

	private string FormatTime(DateTime now)
	{
		return SafeFormat(now, TimeFormat, "HH:mm:ss", ResolveCulture());
	}

	private string FormatDate(DateTime now)
	{
		return SafeFormat(now, DateFormat, "ddd, dd MMM", ResolveCulture());
	}

	private CultureInfo ResolveCulture()
	{
		if (string.IsNullOrWhiteSpace(Culture))
			return CultureInfo.CurrentCulture;
		try
		{
			return CultureInfo.GetCultureInfo(Culture);
		}
		catch (CultureNotFoundException)
		{
			return CultureInfo.CurrentCulture;
		}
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

	private static SKColor LoadColor(double percent)
	{
		return Gradient(percent / 100.0);
	}

	private static SKColor TempColor(double celsius)
	{
		return Gradient((celsius - 35.0) / 65.0);
	}

	private static SKColor RateColor(double kbps, double linkKBps)
	{
		return linkKBps > 0 ? Gradient(kbps / linkKBps) : TextColor;
	}

	private static SKColor Gradient(double t)
	{
		t = Math.Clamp(t, 0, 1);
		for (int i = 1; i < GradientStops.Length; i++)
		{
			if (t > GradientStops[i].Pos)
				continue;

			(double p0, SKColor c0) = GradientStops[i - 1];
			(double p1, SKColor c1) = GradientStops[i];
			return Lerp(c0, c1, (t - p0) / (p1 - p0));
		}

		return GradientStops[^1].Color;
	}

	private static SKColor Lerp(SKColor a, SKColor b, double f)
	{
		return new SKColor(
			(byte)(a.Red + (b.Red - a.Red) * f),
			(byte)(a.Green + (b.Green - a.Green) * f),
			(byte)(a.Blue + (b.Blue - a.Blue) * f));
	}

	private SKPaint Paint(SKColor color)
	{
		_paint.Color = color;
		return _paint;
	}

	// y is the top of the text line, not the baseline.
	private void DrawString(SKCanvas g, string text, SKFont font, SKColor color, float x, float y, SKTextAlign align = SKTextAlign.Left)
	{
		g.DrawText(text, x, y - font.Metrics.Ascent, align, font, Paint(color));
	}

	private void DrawSegmentsRight(SKCanvas g, IReadOnlyList<(string Text, SKColor Color)> segments, SKFont font, float right, float y)
	{
		const float gap = 12f;
		float x = right;
		for (int i = segments.Count - 1; i >= 0; i--)
		{
			DrawString(g, segments[i].Text, font, segments[i].Color, x, y, SKTextAlign.Right);
			x -= font.MeasureText(segments[i].Text) + gap;
		}
	}

	private void FillRoundedRect(SKCanvas g, SKRect rect, float radius, SKColor color)
	{
		g.DrawRoundRect(rect, radius, radius, Paint(color));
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

	private static string FormatClock(double mhz)
	{
		return mhz <= 0 ? "- GHz" : $"{mhz / 1000.0:0.00} GHz";
	}

	private readonly record struct MetricSignature(string Label, string Values, string PercentText, SKColor PercentColor, int FillPx);
}
