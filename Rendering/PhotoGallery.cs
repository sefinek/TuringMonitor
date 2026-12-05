using System.IO;
using TuringMonitor.Logging;

namespace TuringMonitor.Rendering;

// Photos from a user folder, served in random order without repeats until all have been shown.
public sealed class PhotoGallery
{
	private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp" };

	private readonly string _folder;
	private readonly List<string> _files = new();
	private readonly Queue<string> _bag = new();

	public PhotoGallery(string folder)
	{
		_folder = folder;
		if (string.IsNullOrWhiteSpace(folder))
			return;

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

	// Optional speech bubble texts kept next to the photos, one per line.
	public string[] ReadCaptions(string fileName)
	{
		if (string.IsNullOrWhiteSpace(_folder))
			return [];

		string path = Path.Combine(_folder, fileName);
		try
		{
			return File.Exists(path)
				? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray()
				: [];
		}
		catch (Exception ex)
		{
			AppLog.Warn($"Failed to read '{path}': {ex.Message}");
			return [];
		}
	}

	public void Remove(string file)
	{
		_files.Remove(file);
	}
}
