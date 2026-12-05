using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TuringMonitor.Configuration;
using TuringMonitor.Logging;
using TuringMonitor.Monitor;

namespace TuringMonitor;

public partial class MainWindow : Window, IDisposable
{
	private const int MaxLogLines = 300;

	private const int DwmwaWindowCornerPreference = 33;
	private const int DwmwaBorderColor = 34;
	private const int DwmwcpRound = 2;
	private const int WindowBorderColor = 0x004E4947;

	private readonly Queue<string> _logLines = new();
	private readonly ConcurrentQueue<string> _pendingLog = new();
	private readonly MonitorService _service = new();
	private readonly MonitorSettings _settings;
	private int _logFlushQueued;

	// Used by the XAML previewer only.
	public MainWindow() : this(new MonitorSettings())
	{
	}

	public MainWindow(MonitorSettings settings)
	{
		_settings = settings;
		InitializeComponent();

		if (Design.IsDesignMode)
			return;

		UiLogTarget.Logged += OnLog;
		_service.RunningChanged += OnRunningChanged;
		_service.FrameRendered += OnFrameRendered;
		_service.StatsUpdated += OnStatsUpdated;

		InitializeOptionLists();
		InitializeVersion();
		CheckForUpdatesIfEnabled();

		RefreshPorts();
		ApplySettingsToUi();
		SubscribeToInputChanges();
		ShowThemePreview();
		UpdateControlState();

		if (_settings.StartMonitoringOnLaunch)
			StartOrUpdateMonitor();
	}

	public void Dispose()
	{
		UiLogTarget.Logged -= OnLog;
		_service.StatsUpdated -= OnStatsUpdated;
		_service.RunningChanged -= OnRunningChanged;
		_service.FrameRendered -= OnFrameRendered;
		StopReadingsLoop();
		_service.Dispose();
		DisposePreview();
		GC.SuppressFinalize(this);
	}

	public void RestoreFromTray()
	{
		Show();
		WindowState = WindowState.Normal;
		Activate();
	}

	protected override void OnOpened(EventArgs e)
	{
		base.OnOpened(e);
		ApplyWindowFrame();
	}

	protected override void OnClosing(WindowClosingEventArgs e)
	{
		// Closing the window only hides it in the tray; application and OS shutdown go through.
		if (e.CloseReason == WindowCloseReason.WindowClosing)
		{
			e.Cancel = true;
			Hide();
		}

		base.OnClosing(e);
	}

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);

		if (change.Property != WindowStateProperty && change.Property != IsVisibleProperty)
			return;

		_previewActive = IsVisible && WindowState != WindowState.Minimized;

		if (change.Property == WindowStateProperty && WindowState == WindowState.Minimized)
			Dispatcher.UIThread.Post(Hide);
	}

	private void btnMin_Click(object? sender, RoutedEventArgs e)
	{
		WindowState = WindowState.Minimized;
	}

	private void btnClose_Click(object? sender, RoutedEventArgs e)
	{
		Close();
	}

	// Called from any thread. Lines are batched so a burst of messages rebuilds the text only once.
	private void OnLog(string line)
	{
		_pendingLog.Enqueue(line);
		if (Interlocked.Exchange(ref _logFlushQueued, 1) == 0)
			Dispatcher.UIThread.Post(FlushLog, DispatcherPriority.Background);
	}

	private void FlushLog()
	{
		Interlocked.Exchange(ref _logFlushQueued, 0);

		while (_pendingLog.TryDequeue(out string? line))
			_logLines.Enqueue(line);
		while (_logLines.Count > MaxLogLines)
			_logLines.Dequeue();

		txtLog.Text = string.Join(Environment.NewLine, _logLines);
		logScroll.ScrollToEnd();
	}

	private void ClearLog()
	{
		_pendingLog.Clear();
		_logLines.Clear();
		txtLog.Text = string.Empty;
	}

	private void ApplyWindowFrame()
	{
		if (TryGetPlatformHandle()?.Handle is not { } handle)
			return;

		// Both attributes exist only on Windows 11; older systems return an error HRESULT, which is ignored.
		int preference = DwmwcpRound;
		_ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
		int borderColor = WindowBorderColor;
		_ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref borderColor, sizeof(int));
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
