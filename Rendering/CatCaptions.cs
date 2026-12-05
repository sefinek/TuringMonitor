using System.Globalization;

namespace TuringMonitor.Rendering;

// Opt-in speech bubbles for photo screens; captions files in the photo folder take precedence.
public static class CatCaptions
{
	private static readonly string[] AwayEn =
		{ "Human is away. I'm in charge now.", "Did you bring snacks?", "Your chair is mine now.", "I'm guarding the PC. Sort of.", "Meow. Come back soon." };

	private static readonly string[] AwayPl =
		{ "Człowieka nie ma. Teraz ja tu rządzę.", "Masz jakieś smakołyki?", "Twój fotel jest teraz mój.", "Pilnuję komputera. Tak jakby.", "Miau. Wracaj szybko." };

	private static readonly string[] OfflineEn =
		{ "The PC is asleep. So am I.", "Shift's over. Wake me for food.", "No signal, only naps." };

	private static readonly string[] OfflinePl =
		{ "Komputer śpi. Ja też.", "Koniec zmiany. Obudź mnie na jedzenie.", "Brak sygnału, tylko drzemki." };

	public static string[] Away(CultureInfo culture)
	{
		return IsPolish(culture) ? AwayPl : AwayEn;
	}

	public static string[] Offline(CultureInfo culture)
	{
		return IsPolish(culture) ? OfflinePl : OfflineEn;
	}

	private static bool IsPolish(CultureInfo culture)
	{
		return culture.TwoLetterISOLanguageName == "pl";
	}
}
