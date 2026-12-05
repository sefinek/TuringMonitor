namespace TuringMonitor.Sensors;

public static class NetRateFormatter
{
	public static string Format(double kbps, string units, IFormatProvider? provider = null)
	{
		if (units == "bits")
		{
			double kbit = kbps * 8.0;
			return kbit >= 1000 ? string.Create(provider, $"{kbit / 1000.0:0.0} Mbit/s") : string.Create(provider, $"{kbit:0} Kbit/s");
		}

		return kbps >= 1024 ? string.Create(provider, $"{kbps / 1024.0:0.0} MB/s") : string.Create(provider, $"{kbps:0} KB/s");
	}
}
