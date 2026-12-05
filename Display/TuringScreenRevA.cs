using System.Drawing;
using System.IO.Ports;
using TuringMonitor.Logging;

namespace TuringMonitor.Display;

public sealed class TuringScreenRevA(string comPort = "AUTO", int displayWidth = 320, int displayHeight = 480) : IDisposable
{
	private readonly object _ioLock = new();
	private byte[] _regionBuffer = [];
	private SerialPort? _serial;

	public string ComPort { get; private set; } = comPort;
	public int DisplayWidth { get; private set; } = displayWidth;
	public int DisplayHeight { get; private set; } = displayHeight;
	public string Model { get; private set; } = "unknown";
	public Orientation Orientation { get; private set; } = Orientation.Portrait;

	public int Width => Orientation is Orientation.Portrait or Orientation.ReversePortrait ? DisplayWidth : DisplayHeight;
	public int Height => Orientation is Orientation.Portrait or Orientation.ReversePortrait ? DisplayHeight : DisplayWidth;

	public void Dispose()
	{
		Close();
	}

	public void Open()
	{
		string port = ComPort;
		if (string.Equals(port, "AUTO", StringComparison.OrdinalIgnoreCase))
		{
			port = SerialPortLocator.AutoDetect()
			       ?? throw new InvalidOperationException(
				       "Display not found automatically. Select a COM port manually in the settings.");
		}

		var serial = new SerialPort(port, 115200)
		{
			Handshake = Handshake.RequestToSend,
			ReadTimeout = 1000,
			WriteTimeout = 5000
		};
		serial.Open();

		lock (_ioLock)
		{
			_serial = serial;
			ComPort = port;
		}
	}

	private void Close()
	{
		lock (_ioLock)
		{
			try
			{
				_serial?.Close();
			}
			catch (Exception ex)
			{
				AppLog.Debug("Closing the serial port failed", ex);
			}

			_serial?.Dispose();
			_serial = null;
		}
	}

	private void WriteData(byte[] data)
	{
		lock (_ioLock)
		{
			if (_serial is not { IsOpen: true })
				throw new InvalidOperationException("Serial port is not open.");
			_serial.Write(data, 0, data.Length);
		}
	}

	private static byte[] BuildRectCommand(Command cmd, int x, int y, int ex, int ey)
	{
		byte[] b = new byte[6];
		b[0] = (byte)(x >> 2);
		b[1] = (byte)(((x & 3) << 6) + (y >> 4));
		b[2] = (byte)(((y & 15) << 4) + (ex >> 6));
		b[3] = (byte)(((ex & 63) << 2) + (ey >> 8));
		b[4] = (byte)(ey & 255);
		b[5] = (byte)cmd;
		return b;
	}

	private void SendCommand(Command cmd, int x, int y, int ex, int ey)
	{
		WriteData(BuildRectCommand(cmd, x, y, ex, ey));
	}

	public void InitializeComm()
	{
		byte[] hello = new byte[6];
		for (int i = 0; i < hello.Length; i++) hello[i] = (byte)Command.Hello;

		byte[] response;
		lock (_ioLock)
		{
			if (_serial is not { IsOpen: true })
				throw new InvalidOperationException("Serial port is not open.");
			_serial.Write(hello, 0, hello.Length);
			response = ReadExactly(_serial, 6);
			_serial.DiscardInBuffer();
		}

		if (IsAll(response, 0x01))
		{
			DisplayWidth = 320;
			DisplayHeight = 480;
			Model = "3.5\" (native panel 320x480)";
		}
		else if (IsAll(response, 0x02))
		{
			DisplayWidth = 480;
			DisplayHeight = 800;
			Model = "5\" (native panel 480x800)";
		}
		else if (IsAll(response, 0x03))
		{
			DisplayWidth = 600;
			DisplayHeight = 1024;
			Model = "8.8\" (native panel 600x1024)";
		}
		else if (response.Length == 0)
		{
			Model = $"no reply to identification handshake, using configured native panel {DisplayWidth}x{DisplayHeight}";
		}
		else
		{
			Model = $"unrecognized handshake response 0x{Convert.ToHexString(response)}, using configured native panel {DisplayWidth}x{DisplayHeight}";
		}
	}

	public void Reset()
	{
		SendCommand(Command.Reset, 0, 0, 0, 0);
		Close();
		Thread.Sleep(5000);
		Open();
	}

	public void ScreenOff()
	{
		SendCommand(Command.ScreenOff, 0, 0, 0, 0);
	}

	public void ScreenOn()
	{
		SendCommand(Command.ScreenOn, 0, 0, 0, 0);
	}

	public void SetBrightness(int level)
	{
		level = Math.Clamp(level, 0, 100);
		int absolute = (int)(255 - level / 100.0 * 255);
		SendCommand(Command.SetBrightness, absolute, 0, 0, 0);
	}

	public void SetOrientation(Orientation orientation)
	{
		Orientation = orientation;
		int width = Width;
		int height = Height;

		byte[] b = new byte[16];
		b[5] = (byte)Command.SetOrientation;
		b[6] = (byte)((int)orientation + 100);
		b[7] = (byte)(width >> 8);
		b[8] = (byte)(width & 255);
		b[9] = (byte)(height >> 8);
		b[10] = (byte)(height & 255);
		WriteData(b);
	}

	// Not thread-safe: the conversion buffer is reused, and only the monitor thread draws.
	public void DisplayBitmap(Bitmap image, int x = 0, int y = 0)
	{
		var visible = Rectangle.Intersect(new Rectangle(x, y, image.Width, image.Height), new Rectangle(0, 0, Width, Height));
		if (visible.Width <= 0 || visible.Height <= 0)
			return;

		int length = visible.Width * visible.Height * 2;
		if (_regionBuffer.Length < length)
			_regionBuffer = new byte[length];

		ImageSerializer.WriteRgb565LittleEndian(image, new Rectangle(visible.X - x, visible.Y - y, visible.Width, visible.Height), _regionBuffer);
		DisplayRegionRaw(visible.X, visible.Y, visible.Width, visible.Height, _regionBuffer, 0, length);
	}

	public void DisplayRegionRaw(int x, int y, int w, int h, byte[] data, int offset, int length)
	{
		byte[] command = BuildRectCommand(Command.DisplayBitmap, x, y, x + w - 1, y + h - 1);
		int chunkSize = Width * 8;
		int end = offset + length;

		lock (_ioLock)
		{
			if (_serial is not { IsOpen: true })
				throw new InvalidOperationException("Serial port is not open.");

			_serial.Write(command, 0, command.Length);

			for (int pos = offset; pos < end; pos += chunkSize)
			{
				int len = Math.Min(chunkSize, end - pos);
				_serial.Write(data, pos, len);
			}
		}
	}

	private static bool IsAll(byte[] data, byte value)
	{
		if (data.Length != 6) return false;
		foreach (byte b in data)
		{
			if (b != value)
				return false;
		}

		return true;
	}

	private static byte[] ReadExactly(SerialPort serial, int count)
	{
		byte[] buffer = new byte[count];
		int read = 0;
		try
		{
			while (read < count)
			{
				int n = serial.Read(buffer, read, count - read);
				if (n <= 0) break;
				read += n;
			}
		}
		catch (TimeoutException)
		{
			// Some panels never answer the handshake; the short read is reported by the caller.
		}

		return read == count ? buffer : Array.Empty<byte>();
	}
}
