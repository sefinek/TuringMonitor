using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TuringMonitor.Logging;
using TuringMonitor.Platform;

namespace TuringMonitor;

public partial class MainWindow
{
	private const string RepoUrl = "https://github.com/sefinek/turing-monitor";

	private UpdateInfo? _updateInfo;
	private static string AppVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0";

	private void InitializeVersion()
	{
		btnVersion.Content = $"v{AppVersion}";
		lblAboutVersion.Text = $"Version {AppVersion}";
	}

	private async void CheckForUpdatesIfEnabled()
	{
		if (!_settings.CheckForUpdates)
			return;

		AppLog.Info("Checking for updates...");
		UpdateInfo? update = await UpdateChecker.CheckAsync(AppVersion);
		if (update is null)
			return;

		_updateInfo = update;
		btnVersion.Content = $"Nowa wersja jest dostępna! {update.CurrentVersion} → {update.LatestVersion}";
		btnVersion.Classes.Add("update");
		ToolTip.SetTip(btnVersion, "Open release page");
	}

	private void btnVersion_Click(object? sender, RoutedEventArgs e)
	{
		if (_updateInfo is { ReleaseUrl: var url })
			OpenWithShell(url, "Failed to open release page");
		else
			aboutOverlay.IsVisible = true;
	}

	private void btnAboutClose_Click(object? sender, RoutedEventArgs e)
	{
		aboutOverlay.IsVisible = false;
	}

	private void btnGitHub_Click(object? sender, RoutedEventArgs e)
	{
		OpenWithShell(RepoUrl, "Failed to open the GitHub repository");
	}

	private static void OpenWithShell(string target, string errorMessage)
	{
		try
		{
			Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
		}
		catch (Exception ex)
		{
			AppLog.Error(ex, errorMessage);
		}
	}
}
