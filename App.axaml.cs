using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TuringMonitor.Configuration;
using TuringMonitor.Logging;
using TuringMonitor.Platform;

namespace TuringMonitor;

[SuppressMessage("Reliability", "CA1001",
	Justification = "Owned objects are disposed in OnExit, per the Avalonia desktop lifetime.")]
public class App : Application
{
	private IClassicDesktopStyleApplicationLifetime? _desktop;
	private MainWindow? _mainWindow;
	private SingleInstance? _singleInstance;

	public override void Initialize()
	{
		AvaloniaXamlLoader.Load(this);
	}

	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			_desktop = desktop;
			Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
			desktop.Exit += OnExit;

			_singleInstance = new SingleInstance();
			_singleInstance.Superseded += OnSuperseded;

			MonitorSettings settings = SettingsStore.Load();
			_mainWindow = new MainWindow(settings);

			// The lifetime shows whatever is assigned to MainWindow, so a minimized start leaves it unassigned.
			if (!settings.StartMinimized)
				desktop.MainWindow = _mainWindow;
		}

		base.OnFrameworkInitializationCompleted();
	}

	private void TrayOpen_Click(object? sender, EventArgs e)
	{
		_mainWindow?.RestoreFromTray();
	}

	private void TrayExit_Click(object? sender, EventArgs e)
	{
		_desktop?.Shutdown();
	}

	private void OnSuperseded()
	{
		Dispatcher.UIThread.Post(() =>
		{
			AppLog.Info("Another instance was launched. Closing this instance.");
			_desktop?.Shutdown();
		});
	}

	private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		AppLog.Error(e.Exception, "Unhandled exception on UI thread");
		e.Handled = true;
	}

	private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
	{
		_mainWindow?.Dispose();
		_singleInstance?.Dispose();
	}
}
