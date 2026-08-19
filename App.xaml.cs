using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Threading;
using NLog;
using TuringMonitor.Configuration;
using TuringMonitor.Logging;
using TuringMonitor.Platform;

namespace TuringMonitor;

[SuppressMessage("Reliability", "CA1001",
	Justification = "_singleInstance is disposed in OnExit, per the WPF application lifecycle.")]
public partial class App : Application
{
	private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

	private MainWindow? _mainWindow;
	private SingleInstance? _singleInstance;

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		Logger.Info("Application started");

		DispatcherUnhandledException += OnDispatcherUnhandledException;
		AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
		TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

		MonitorSettings settings = SettingsStore.Load();
		if (OutOfHomeGuard.ShouldExit(settings))
		{
			Logger.Info("Out-of-home conditions met - shutting down without showing the window");
			Shutdown();
			return;
		}

		_singleInstance = new SingleInstance();
		_singleInstance.Superseded += OnSuperseded;

		_mainWindow = new MainWindow();
		_mainWindow.Show();
	}

	private void OnSuperseded()
	{
		Dispatcher.BeginInvoke(() =>
		{
			AppLog.Info("Another instance was launched. Closing this instance.");
			if (_mainWindow is not null)
				_mainWindow.ExitApp();
			else
				Shutdown();
		});
	}

	private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		AppLog.Error(e.Exception, "Unhandled exception on UI thread");
		e.Handled = true;
	}

	private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
	{
		if (e.ExceptionObject is Exception ex)
			AppLog.Error(ex, $"Unhandled exception on a background thread (terminating: {e.IsTerminating})");
		else
			AppLog.Warn($"Unhandled non-CLS exception on a background thread: {e.ExceptionObject} (terminating: {e.IsTerminating})");
	}

	private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
	{
		AppLog.Error(e.Exception, "Unobserved task exception");
		e.SetObserved();
	}

	protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
	{
		_mainWindow?.ExitApp();
		base.OnSessionEnding(e);
	}

	protected override void OnExit(ExitEventArgs e)
	{
		_singleInstance?.Dispose();
		Logger.Info("Application exiting");
		LogManager.Shutdown();
		base.OnExit(e);
	}
}
