using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using TuringMonitor.Configuration;
using TuringMonitor.Logging;

namespace TuringMonitor;

public partial class MainWindow
{
	private void btnStart_Click(object? sender, RoutedEventArgs e)
	{
		StartOrUpdateMonitor();
	}

	private void StartOrUpdateMonitor()
	{
		MonitorSettings settings = BuildSettings();
		_previewFrozen = false;
		_pendingUpdate = false;

		if (_service.IsRunning)
		{
			AppLog.Info("Applying changes...");
			Task.Run(() =>
			{
				_service.Stop();
				_service.Start(settings);
			});
		}
		else
		{
			ClearLog();
			_service.Start(settings);
		}

		UpdateControlState();
	}

	private void btnStop_Click(object? sender, RoutedEventArgs e)
	{
		AppLog.Info("Disconnecting...");
		Task.Run(() => _service.Stop());
	}

	private void OnRunningChanged(bool running)
	{
		Dispatcher.UIThread.Post(() =>
		{
			statusDot.Fill = running ? Brushes.LimeGreen : this.FindResource("MutedBrush") as IBrush;
			lblConn.Text = running ? "Connected" : "Disconnected";

			if (!running)
			{
				_pendingUpdate = false;
				_previewFrozen = false;
				ShowThemePreview();
			}

			UpdateControlState();
		});
	}
}
