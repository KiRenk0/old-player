namespace OldPlayer.Core;

/// <summary>Every text the user sees is written as Tr("中文", "English") at the place where it is used.</summary>
public static class Lang
{
    public static bool English { get; private set; }

    /// <summary>"zh", "en", or empty for the language of Windows. Call before any window or list of texts is made.</summary>
    public static void Choose(string code) =>
        English = code.Length == 0 ? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh" : code == "en";

    public static string Tr(string zh, string en) => English ? en : zh;

    /// <summary>"1 song", "2 songs".</summary>
    public static string Many(long n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";
}
