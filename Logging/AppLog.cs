using NLog;

namespace TuringMonitor.Logging;

public static class AppLog
{
	private static readonly Logger Logger = LogManager.GetLogger("App");

	// Written to the log file only; for expected or recoverable failures that would clutter the UI log.
	public static void Debug(string message, Exception? exception = null)
	{
		Write(LogLevel.Debug, message, false, exception);
	}

	public static void Info(string message, bool toUi = true)
	{
		Write(LogLevel.Info, message, toUi, null);
	}

	public static void Warn(string message, bool toUi = true)
	{
		Write(LogLevel.Warn, message, toUi, null);
	}

	public static void Error(Exception exception, string message, bool toUi = true)
	{
		Write(LogLevel.Error, message, toUi, exception);
	}

	private static void Write(LogLevel level, string message, bool toUi, Exception? exception)
	{
		if (!Logger.IsEnabled(level))
			return;

		var logEvent = new LogEventInfo(level, Logger.Name, message)
		{
			Exception = exception,
			Properties =
			{
				["ui"] = toUi
			}
		};
		Logger.Log(logEvent);
	}
}
