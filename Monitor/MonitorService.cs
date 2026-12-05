using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.IO;
using TuringMonitor.Configuration;
using TuringMonitor.Display;
using TuringMonitor.Logging;
using TuringMonitor.Rendering;
using TuringMonitor.Sensors;
using TuringMonitor.Theme;

namespace TuringMonitor.Monitor;

public sealed class MonitorService : IDisposable
{
	private const int BandHeight = 16;
	private const int ReconnectDelayMs = 5000;
	private readonly object _gate = new();

	private readonly DashboardRenderer _renderer = new();
	private volatile int _brightness;
	private bool _brightnessPending;
	private int _brightnessSending;
	private CancellationTokenSource? _cts;
	private Task? _loop;

	private TuringScreenRevA? _screen;

	public bool IsRunning { get; private set; }

	public void Dispose()
	{
		Stop();
		_cts?.Dispose();
		_renderer.Dispose();
	}

	public event Action<bool>? RunningChanged;
	public event Action<Bitmap>? FrameRendered;
	public event Action<SystemStats>? StatsUpdated;

	public void Start(MonitorSettings settings)
	{
		lock (_gate)
		{
			if (IsRunning)
				return;

			_cts?.Dispose();
			_cts = new CancellationTokenSource();
			CancellationToken token = _cts.Token;
			IsRunning = true;
			_brightness = settings.Brightness;
			_loop = Task.Run(() => RunLoop(settings, token), CancellationToken.None);
		}

		AppLog.Info($"Starting monitor (port={settings.ComPort}, orientation={settings.Orientation}, brightness={settings.Brightness}%)");
	}

	public void Stop()
	{
		CancellationTokenSource? cts;
		Task? loop;
		lock (_gate)
		{
			if (!IsRunning)
				return;
			cts = _cts;
			loop = _loop;
		}

		cts?.Cancel();
		try
		{
			if (loop?.Wait(6000) == false)
				AppLog.Warn("The monitor did not stop within 6 seconds");
		}
		catch (AggregateException ex)
		{
			AppLog.Error(ex, "The monitor stopped with an error");
		}
	}

	// Returns immediately: the serial port can be busy with a frame. Only the latest requested level is sent.
	public void SetBrightness(int level)
	{
		_brightness = level;
		Volatile.Write(ref _brightnessPending, true);
		if (Interlocked.Exchange(ref _brightnessSending, 1) == 0)
			Task.Run(SendBrightness);
	}

	private void SendBrightness()
	{
		do
		{
			while (Interlocked.Exchange(ref _brightnessPending, false))
			{
				TuringScreenRevA? screen;
				lock (_gate)
				{
					screen = _screen;
				}

				try
				{
					screen?.SetBrightness(_brightness);
				}
				catch (Exception ex) when (IsConnectionError(ex))
				{
					AppLog.Warn($"Failed to set brightness: {ex.Message}");
				}
			}

			Volatile.Write(ref _brightnessSending, 0);
			// A request may have arrived between the last check and releasing the sender.
		} while (Volatile.Read(ref _brightnessPending) && Interlocked.Exchange(ref _brightnessSending, 1) == 0);
	}

	private void RunLoop(MonitorSettings settings, CancellationToken token)
	{
		try
		{
			while (true)
			{
				RunSession(settings, token);

				if (token.IsCancellationRequested || !settings.AutoReconnect)
					break;

				RunningChanged?.Invoke(false);
				AppLog.Info($"Reconnecting in {ReconnectDelayMs / 1000} seconds...");
				if (token.WaitHandle.WaitOne(ReconnectDelayMs))
					break;
			}
		}
		finally
		{
			lock (_gate)
			{
				IsRunning = false;
			}

			AppLog.Info("Monitor stopped");
			RunningChanged?.Invoke(false);
		}
	}

	private void RunSession(MonitorSettings settings, CancellationToken token)
	{
		TuringScreenRevA? screen = null;
		SensorHub? sensors = null;
		try
		{
			sensors = new SensorHub
			{
				NetInterfaceId = settings.NetInterface,
				DiskRoot = settings.DiskDrive
			};

			screen = new TuringScreenRevA(settings.ComPort);
			screen.Open();
			AppLog.Info($"Connected to display on {screen.ComPort}");

			if (settings.ResetOnStartup)
			{
				AppLog.Info("Resetting display...");
				screen.Reset();
			}

			AppLog.Info("Initializing communication...");
			screen.InitializeComm();
			AppLog.Info($"Display: {screen.Model}");
			AppLog.Info($"Setting brightness to {_brightness}%");
			screen.SetBrightness(_brightness);
			screen.ScreenOn();

			lock (_gate)
			{
				_screen = screen;
			}

			RunningChanged?.Invoke(true);

			if (string.IsNullOrEmpty(settings.ThemeName))
				RunDashboardMode(screen, sensors, settings, token);
			else
				RunThemeMode(screen, sensors, settings, token);
		}
		catch (OperationCanceledException)
		{
			// Stop was requested.
		}
		catch (Exception ex) when (IsConnectionError(ex))
		{
			AppLog.Warn(ex.Message);
		}
		catch (Exception ex)
		{
			AppLog.Error(ex, "Monitor session failed");
		}
		finally
		{
			lock (_gate)
			{
				_screen = null;
			}

			try
			{
				screen?.ScreenOff();
			}
			catch (Exception ex)
			{
				// Expected when the display has been unplugged.
				AppLog.Debug("Could not turn the screen off", ex);
			}

			screen?.Dispose();
			sensors?.Dispose();
		}
	}

	private static bool IsConnectionError(Exception ex)
	{
		return ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException;
	}

	private static bool TryReadStats(SensorHub sensors, [NotNullWhen(true)] out SystemStats? stats)
	{
		try
		{
			stats = sensors.Read();
			return true;
		}
		catch (Exception ex)
		{
			AppLog.Warn($"Sensor read failed, skipping frame: {ex.Message}");
			stats = null;
			return false;
		}
	}

	private void RunDashboardMode(TuringScreenRevA screen, SensorHub sensors, MonitorSettings settings, CancellationToken token)
	{
		_renderer.TimeFormat = settings.TimeFormat;
		_renderer.DateFormat = settings.DateFormat;
		_renderer.Culture = settings.DateCulture;
		_renderer.NetLinkMbps = settings.NetLinkMbps;
		_renderer.NetUnits = settings.NetUnits;

		screen.SetOrientation(settings.Orientation);

		int w = screen.Width;
		int h = screen.Height;
		AppLog.Info($"Working resolution: {w}x{h} ({settings.Orientation}, native panel is {screen.DisplayWidth}x{screen.DisplayHeight})");
		string linkLabel = settings.NetLinkMbps > 0 ? $"{settings.NetLinkMbps} Mb/s (manual)" : "auto-detect";
		AppLog.Info($"Dashboard mode | orientation={settings.Orientation} | interval={settings.IntervalMs} ms | net units={settings.NetUnits} | link={linkLabel}");

		int frameBytes = w * h * 2;
		byte[] bufferA = new byte[frameBytes];
		byte[] bufferB = new byte[frameBytes];
		byte[]? prev = null;
		bool useA = true;
		long frameNo = 0;

		while (!token.IsCancellationRequested)
		{
			frameNo++;
			if (!TryReadStats(sensors, out SystemStats? stats))
			{
				if (token.WaitHandle.WaitOne(settings.IntervalMs))
					break;
				continue;
			}

			StatsUpdated?.Invoke(stats);
			Bitmap frame = _renderer.Render(stats, w, h);

			byte[] current = useA ? bufferA : bufferB;
			ImageSerializer.WriteRgb565LittleEndian(frame, new Rectangle(0, 0, w, h), current);

			FrameRendered?.Invoke(frame);
			PushDirtyBands(screen, w, h, current, prev, token);

#if DEBUG
			if (frameNo == 1 || frameNo % 5 == 0)
				AppLog.Info(StatsSummary(stats));
#endif

			prev = current;
			useA = !useA;

			if (token.WaitHandle.WaitOne(settings.IntervalMs))
				break;
		}
	}

#if DEBUG
	private static string StatsSummary(SystemStats s)
	{
		string gpu = s.GpuAvailable ? $" | GPU {s.GpuLoadPercent:0}% {s.GpuTempC:0}°C" : "";
		string cpuTemp = s.CpuTempAvailable ? $" {s.CpuTempC:0}°C" : "";
		string link = s.NetLinkMbps > 0 ? $" @ {s.NetLinkMbps:0} Mb/s" : "";
		return $"CPU {s.CpuLoadPercent:0}%{cpuTemp} {s.CpuClockMhz / 1000.0:0.00} GHz | RAM {s.RamUsedPercent:0}%"
		       + $" | DISK {s.DiskUsedPercent:0}% | NET ↓{s.NetDownKbps:0} ↑{s.NetUpKbps:0} KB/s{link}{gpu}";
	}
#endif

	private void RunThemeMode(TuringScreenRevA screen, SensorHub sensors, MonitorSettings settings, CancellationToken token)
	{
		AppLog.Info($"Loading theme '{settings.ThemeName}'...");

		ThemeConfig config;
		try
		{
			config = ThemeConfig.Load(settings.ThemeName);
		}
		catch (Exception ex)
		{
			AppLog.Error(ex, $"Failed to load theme '{settings.ThemeName}', falling back to dashboard");
			RunDashboardMode(screen, sensors, settings, token);
			return;
		}

		screen.SetOrientation(ThemeEngine.GetOrientation(config));

		(int w, int h) = ThemeEngine.GetCanvasSize(config);

		if (w != screen.Width || h != screen.Height)
			AppLog.Warn($"Theme size {w}x{h} differs from screen {screen.Width}x{screen.Height} - it may be clipped, pick a theme that matches your display");

		using var painter = new ThemePainter(screen, w, h);
		var engine = new ThemeEngine(config, painter) { NetUnits = settings.NetUnits };
		engine.RenderStatic();
		AppLog.Info($"Theme '{settings.ThemeName}' loaded successfully");

		long frameNo = 0;
		while (!token.IsCancellationRequested)
		{
			frameNo++;
			if (!TryReadStats(sensors, out SystemStats? stats))
			{
				if (token.WaitHandle.WaitOne(settings.IntervalMs))
					break;
				continue;
			}

			StatsUpdated?.Invoke(stats);
			engine.Update(stats);
			FrameRendered?.Invoke(painter.Canvas);

#if DEBUG
			if (frameNo == 1 || frameNo % 5 == 0)
				AppLog.Info(StatsSummary(stats));
#endif

			if (token.WaitHandle.WaitOne(settings.IntervalMs))
				break;
		}
	}

	private static void PushDirtyBands(TuringScreenRevA screen, int w, int h, byte[] frame, byte[]? prev, CancellationToken token)
	{
		int rowBytes = w * 2;
		bool full = prev is null;

		for (int y = 0; y < h; y += BandHeight)
		{
			if (token.IsCancellationRequested) return;

			int bandH = Math.Min(BandHeight, h - y);
			int start = y * rowBytes;
			int len = bandH * rowBytes;

			if (!full && frame.AsSpan(start, len).SequenceEqual(prev.AsSpan(start, len)))
				continue;

			screen.DisplayRegionRaw(0, y, w, bandH, frame, start, len);
		}
	}
}
