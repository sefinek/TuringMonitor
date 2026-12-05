using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace TuringMonitor.Rendering;

public sealed class PhotoSceneRenderer : IDisposable
{
	private const int ExifOrientationId = 0x0112;
	private const int AnimationSlots = 5;

	private readonly Bitmap _background;
	private readonly Bitmap _frame;
	private readonly Graphics _graphics;
	private readonly int _height;
	private readonly int _width;

	// The part of the screen reserved for text: a side panel next to upright photos, otherwise the bottom.
	private Rectangle _panel;
	private bool _split;
	private int _captionIndex;

	public PhotoSceneRenderer(int width, int height)
	{
		_width = width;
		_height = height;
		_background = new Bitmap(width, height, PixelFormat.Format32bppArgb);
		_frame = new Bitmap(width, height, PixelFormat.Format32bppArgb);
		_graphics = Graphics.FromImage(_frame);
		_graphics.SmoothingMode = SmoothingMode.AntiAlias;
		_graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
	}

	public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;

	public string Animation { get; init; } = "dots";
	public IReadOnlyList<string> AwayCaptions { get; init; } = [];
	public IReadOnlyList<string> OfflineCaptions { get; init; } = [];

	public void Dispose()
	{
		_graphics.Dispose();
		_frame.Dispose();
		_background.Dispose();
	}

	public void LoadPhoto(string path)
	{
		using var photo = new Bitmap(path);
		ApplyExifRotation(photo);

		using Graphics g = Graphics.FromImage(_background);
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		g.PixelOffsetMode = PixelOffsetMode.HighQuality;

		double aspect = (double)photo.Width / photo.Height;
		_split = _width > _height && aspect < 1.1;
		_captionIndex = Random.Shared.Next(1000);

		if (_split)
		{
			// A blurred copy fills the background, so an upright photo does not have to be cropped to a strip.
			using var tiny = new Bitmap(24, 16);
			using (Graphics small = Graphics.FromImage(tiny))
				DrawCover(small, photo, new Rectangle(0, 0, tiny.Width, tiny.Height));
			DrawCover(g, tiny, new Rectangle(0, 0, _width, _height));
			using (var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
				g.FillRectangle(shade, 0, 0, _width, _height);

			int photoW = Math.Min((int)Math.Round(_height * aspect), _width * 3 / 5);
			DrawCover(g, photo, new Rectangle(0, 0, photoW, _height));
			_panel = new Rectangle(photoW, 0, _width - photoW, _height);
		}
		else
		{
			DrawCover(g, photo, new Rectangle(0, 0, _width, _height));
			_panel = new Rectangle(0, _height - 150, _width, 150);
			var fade = new Rectangle(0, _panel.Y - 1, _width, _panel.Height + 1);
			using var gradient = new LinearGradientBrush(fade, Color.Transparent, Color.FromArgb(225, 0, 0, 0), LinearGradientMode.Vertical);
			g.FillRectangle(gradient, _panel);
		}
	}

	public Bitmap RenderAway(DateTime now, int step)
	{
		_graphics.DrawImageUnscaled(_background, 0, 0);
		DrawCaption(AwayCaptions);

		string time = now.ToString("t", Culture);
		string date = now.ToString("ddd, dd MMM", Culture);
		int left = _panel.X + 14;

		if (_split)
		{
			DrawFitted(time, 64, left, _panel.Y + 116, _panel.Width - 28);
			DrawFitted(date, 22, left, _panel.Y + 200, _panel.Width - 28);
			DrawAnimation(new Rectangle(left, _height - 66, _panel.Width - 28, 56), step);
		}
		else
		{
			int timeW = _width >= 400 ? 230 : _width - 28;
			DrawFitted(time, 64, left, _height - 112, timeW);
			DrawFitted(date, 22, left, _height - 36, timeW);
			if (_width >= 400)
				DrawAnimation(new Rectangle(250, _height - 76, _width - 262, 64), step);
		}

		return _frame;
	}

	public Bitmap RenderOffline(DateTime now)
	{
		_graphics.DrawImageUnscaled(_background, 0, 0);
		DrawCaption(OfflineCaptions);

		string since = (Culture.TwoLetterISOLanguageName == "pl" ? "od " : "since ") + now.ToString("ddd, dd MMM, ", Culture) + now.ToString("t", Culture);
		int left = _panel.X + 14;
		int top = _split ? 116 : _height - 100;
		int textW = _panel.Width - 28;
		DrawFitted("OFFLINE", 50, left, top, textW);
		DrawFitted(since, 20, left, top + 64, textW);

		DrawText("z", 22, _width - 78, _split ? 268 : 100);
		DrawText("z", 30, _width - 58, _split ? 242 : 72);
		DrawText("Z", 42, _width - 38, _split ? 206 : 34);

		return _frame;
	}

	private void DrawCaption(IReadOnlyList<string> captions)
	{
		if (captions.Count > 0)
			DrawBubble(captions[_captionIndex % captions.Count]);
	}

	private void DrawBubble(string text)
	{
		int x = _split ? _panel.X + 10 : 10;
		int maxW = (_split ? _panel.Width - 20 : _width - 110) - 20;
		// In the side panel the clock starts right below the bubble.
		int maxH = _split ? 80 : 96;

		// A long text gets a smaller font first, and is cut off only when even the smallest one does not fit.
		using var format = new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit };
		float fontSize = 17f;
		while (fontSize > 13f)
		{
			using var probe = BubbleFont(fontSize);
			if (_graphics.MeasureString(text, probe, maxW).Height <= maxH)
				break;
			fontSize -= 2f;
		}

		using Font font = BubbleFont(fontSize);
		SizeF size = _graphics.MeasureString(text, font, new SizeF(maxW, maxH), format);
		var box = new Rectangle(x, 10, (int)Math.Ceiling(size.Width) + 20, (int)Math.Ceiling(size.Height) + 12);

		using var fill = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
		using GraphicsPath path = RoundedRect(box, 12);
		_graphics.FillPath(fill, path);
		// The tail points at the photo: left of the side panel, otherwise towards the middle of the screen.
		int tailX = _split ? box.X + 22 : box.X + box.Width * 3 / 5;
		int tipX = _split ? tailX - 4 : tailX + 28;
		_graphics.FillPolygon(fill, new[] { new Point(tailX, box.Bottom), new Point(tailX + 20, box.Bottom), new Point(tipX, box.Bottom + 12) });

		using var ink = new SolidBrush(Color.FromArgb(30, 30, 40));
		_graphics.DrawString(text, font, ink, new RectangleF(box.X + 10, box.Y + 6, size.Width + 1, size.Height + 1), format);
	}

	private static Font BubbleFont(float size)
	{
		return new Font("Segoe UI Semibold", size, FontStyle.Bold, GraphicsUnit.Pixel);
	}

	// The marks appear one after another, rest for two steps and start over.
	private void DrawAnimation(Rectangle area, int step)
	{
		if (Animation == "none")
			return;

		int visible = Math.Min(step % (AnimationSlots + 3), AnimationSlots);
		float spacing = (area.Width - 24f) / (AnimationSlots - 1);
		for (int i = 0; i < visible; i++)
		{
			float x = area.X + 12 + i * spacing;
			int alpha = i == visible - 1 ? 245 : 150;
			if (Animation == "paws")
			{
				DrawPaw(x, area.Y + (i % 2 == 0 ? area.Height - 16 : 16), i % 2 == 0 ? 78 : 102, Color.FromArgb(alpha, 255, 180, 200));
				continue;
			}

			using var dot = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
			_graphics.FillEllipse(dot, x - 5, area.Y + area.Height / 2f - 5, 10, 10);
		}
	}

	private void DrawPaw(float x, float y, float angle, Color color)
	{
		GraphicsState state = _graphics.Save();
		_graphics.TranslateTransform(x, y);
		_graphics.RotateTransform(angle);
		using var brush = new SolidBrush(color);
		_graphics.FillEllipse(brush, -8, -2, 16, 13);
		_graphics.FillEllipse(brush, -13, -9, 6, 8);
		_graphics.FillEllipse(brush, -6, -14, 6, 8);
		_graphics.FillEllipse(brush, 1, -14, 6, 8);
		_graphics.FillEllipse(brush, 8, -9, 6, 8);
		_graphics.Restore(state);
	}

	private void DrawFitted(string text, float size, float x, float y, float maxWidth)
	{
		using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
		float width = _graphics.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
		DrawText(text, width > maxWidth ? size * maxWidth / width : size, x, y);
	}

	private void DrawText(string text, float size, float x, float y)
	{
		using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
		using var shadow = new SolidBrush(Color.FromArgb(180, 0, 0, 0));
		_graphics.DrawString(text, font, shadow, x + 2, y + 2, StringFormat.GenericTypographic);
		_graphics.DrawString(text, font, Brushes.White, x, y, StringFormat.GenericTypographic);
	}

	private static GraphicsPath RoundedRect(Rectangle rect, int radius)
	{
		int d = radius * 2;
		var path = new GraphicsPath();
		path.AddArc(rect.X, rect.Y, d, d, 180, 90);
		path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
		path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
		path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
		path.CloseFigure();
		return path;
	}

	// Fills the target completely and crops the overflow, keeping a bit more of the top, where faces usually are.
	private static void DrawCover(Graphics g, Bitmap source, Rectangle target)
	{
		double scale = Math.Max((double)target.Width / source.Width, (double)target.Height / source.Height);
		float w = (float)(target.Width / scale);
		float h = (float)(target.Height / scale);
		var crop = new RectangleF((source.Width - w) / 2f, (source.Height - h) * 0.35f, w, h);

		using var attributes = new ImageAttributes();
		attributes.SetWrapMode(WrapMode.TileFlipXY);
		PointF[] corners = { new(target.X, target.Y), new(target.Right, target.Y), new(target.X, target.Bottom) };
		g.DrawImage(source, corners, crop, GraphicsUnit.Pixel, attributes);
	}

	// Phones store photos sideways and describe the rotation in EXIF, which GDI+ ignores.
	private static void ApplyExifRotation(Bitmap photo)
	{
		if (!photo.PropertyIdList.Contains(ExifOrientationId))
			return;

		RotateFlipType rotation = photo.GetPropertyItem(ExifOrientationId)?.Value?[0] switch
		{
			2 => RotateFlipType.RotateNoneFlipX,
			3 => RotateFlipType.Rotate180FlipNone,
			4 => RotateFlipType.Rotate180FlipX,
			5 => RotateFlipType.Rotate90FlipX,
			6 => RotateFlipType.Rotate90FlipNone,
			7 => RotateFlipType.Rotate270FlipX,
			8 => RotateFlipType.Rotate270FlipNone,
			_ => RotateFlipType.RotateNoneFlipNone
		};

		if (rotation != RotateFlipType.RotateNoneFlipNone)
			photo.RotateFlip(rotation);
	}
}
