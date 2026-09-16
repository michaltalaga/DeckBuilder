namespace DeckBuilder.ArenaRecorder;

/// <summary>Where MTG Arena writes its log.</summary>
public static class ArenaPaths
{
    public static string DefaultPlayerLog()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Logs", "Wizards Of The Coast", "MTGA", "Player.log")
            : Path.Combine(home, "AppData", "LocalLow", "Wizards Of The Coast", "MTGA", "Player.log");
    }
}
