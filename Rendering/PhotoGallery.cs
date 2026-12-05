using System.IO;
using TuringMonitor.Logging;
using TuringMonitor.Theme;

namespace TuringMonitor.Rendering;

// Photos from a user folder, served in random order without repeats until all have been shown.
// Without a chosen folder the bundled photo is used.
public sealed class PhotoGallery
{
	private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp" };

	private readonly List<string> _files = new();
	private readonly Queue<string> _bag = new();

	public PhotoGallery(string folder)
	{
		if (string.IsNullOrWhiteSpace(folder))
		{
			if (File.Exists(ResourceLocator.DefaultPhoto))
				_files.Add(ResourceLocator.DefaultPhoto);
			else
				AppLog.Warn($"The built-in photo is missing: '{ResourceLocator.DefaultPhoto}'");
			return;
		}

		try
		{
			_files.AddRange(Directory.EnumerateFiles(folder)
				.Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)));
		}
		catch (Exception ex)
		{
			AppLog.Warn($"Failed to read the photo folder '{folder}': {ex.Message}");
			return;
		}

		if (_files.Count == 0)
			AppLog.Warn($"No photos found in '{folder}'");
	}

	public bool HasPhotos => _files.Count > 0;

	public string? Next()
	{
		if (_bag.Count == 0)
		{
			string[] shuffled = _files.ToArray();
			Random.Shared.Shuffle(shuffled);
			foreach (string file in shuffled)
				_bag.Enqueue(file);
		}

		return _bag.TryDequeue(out string? next) ? next : null;
	}

	public void Remove(string file)
	{
		_files.Remove(file);
	}
}
