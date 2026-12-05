using System.IO;
using System.Text;
using TuringMonitor.Logging;

namespace TuringMonitor.Rendering;

// Speech bubble texts, one per line. Empty lines and lines starting with # are skipped.
public static class CaptionFiles
{
	public const string Away = "captions.txt";
	public const string Offline = "captions-offline.txt";

	public static string[] Read(string folder, string fileName)
	{
		if (string.IsNullOrWhiteSpace(folder))
			return [];

		string path = Path.Combine(folder, fileName);
		try
		{
			return File.Exists(path)
				? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToArray()
				: [];
		}
		catch (Exception ex)
		{
			AppLog.Warn($"Failed to read '{path}': {ex.Message}");
			return [];
		}
	}

	// Creates a file with instructions on first use, so there is something to open in an editor.
	public static string EnsureExists(string folder, string fileName)
	{
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, fileName);
		if (!File.Exists(path))
		{
			string when = fileName == Offline ? "on the Offline photo" : "on photos while Windows is locked";
			File.WriteAllLines(path, new[]
			{
				$"# Your own speech bubbles shown {when}.",
				"# One text per line. Lines starting with # are ignored.",
				"# Keep them short, long texts get cut off.",
				""
			}, Encoding.UTF8);
		}

		return path;
	}
}
