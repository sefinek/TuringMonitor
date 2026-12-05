using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using TuringMonitor.Theme;

namespace TuringMonitor;

public partial class MainWindow
{
	private readonly object _previewLock = new();
	private volatile bool _previewActive;
	private WriteableBitmap? _previewBitmap;
	private bool _previewDrawQueued;
	private volatile bool _previewFrozen;
	private byte[] _previewPixels = [];
	private PixelSize _previewSize;
	private Bitmap? _themePreview;

	private void ShowThemePreview()
	{
		string theme = SelectedThemeName();
		string? path = string.IsNullOrEmpty(theme) ? null : ResourceLocator.ThemePreview(theme);

		if (path is not null)
		{
			var image = new Bitmap(path);
			imgPreview.Source = image;
			_themePreview?.Dispose();
			_themePreview = image;
			previewHint.IsVisible = false;
			_previewFrozen = _service.IsRunning;
		}
		else
		{
			if (!_service.IsRunning)
			{
				imgPreview.Source = null;
				previewHint.IsVisible = true;
			}

			_previewFrozen = false;
		}
	}

	// Runs on the monitor thread, which reuses the frame afterwards, so the pixels are copied out before returning.
	private void OnFrameRendered(SKBitmap frame)
	{
		if (!_previewActive || _previewFrozen)
			return;

		lock (_previewLock)
		{
			ReadOnlySpan<byte> pixels = frame.GetPixelSpan();
			if (_previewPixels.Length != pixels.Length)
				_previewPixels = new byte[pixels.Length];
			pixels.CopyTo(_previewPixels);
			_previewSize = new PixelSize(frame.Width, frame.Height);

			if (_previewDrawQueued)
				return;
			_previewDrawQueued = true;
		}

		Dispatcher.UIThread.Post(DrawPreview);
	}

	private void DrawPreview()
	{
		lock (_previewLock)
		{
			_previewDrawQueued = false;
			if (_previewFrozen)
				return;

			if (_previewBitmap?.PixelSize != _previewSize)
			{
				imgPreview.Source = null;
				_previewBitmap?.Dispose();
				_previewBitmap = new WriteableBitmap(_previewSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
			}

			using ILockedFramebuffer target = _previewBitmap.Lock();
			int rowBytes = _previewSize.Width * 4;
			for (int y = 0; y < _previewSize.Height; y++)
				Marshal.Copy(_previewPixels, y * rowBytes, target.Address + y * target.RowBytes, rowBytes);
		}

		imgPreview.Source = _previewBitmap;
		imgPreview.InvalidateVisual();
		previewHint.IsVisible = false;
	}

	private void DisposePreview()
	{
		imgPreview.Source = null;
		_previewBitmap?.Dispose();
		_themePreview?.Dispose();
	}
}
