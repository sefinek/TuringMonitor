using Avalonia;
using Avalonia.Controls;
using NLog;
using TuringMonitor.Configuration;
using TuringMonitor.Logging;
using TuringMonitor.Platform;

namespace TuringMonitor;

internal static class Program
{
	private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

	[STAThread]
	public static int Main(string[] args)
	{
		AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
		TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

		try
		{
			Logger.Info("Application started");

			if (OutOfHomeGuard.ShouldExit(SettingsStore.Load()))
			{
				Logger.Info("Out-of-home conditions met - shutting down without showing the window");
				return 0;
			}

			return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
		}
		finally
		{
			Logger.Info("Application exiting");
			LogManager.Shutdown();
		}
	}

	// Also used by the Avalonia previewer, which looks this method up by name.
	public static AppBuilder BuildAvaloniaApp()
	{
		return AppBuilder.Configure<App>()
			.UseWin32()
			.UseSkia()
			.UseHarfBuzz()
			.LogToTrace();
	}

	private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
	{
		if (e.ExceptionObject is Exception ex)
			AppLog.Error(ex, $"Unhandled exception on a background thread (terminating: {e.IsTerminating})");
		else
			AppLog.Warn($"Unhandled non-CLS exception on a background thread: {e.ExceptionObject} (terminating: {e.IsTerminating})");
	}

	private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
	{
		AppLog.Error(e.Exception, "Unobserved task exception");
		e.SetObserved();
	}
}
