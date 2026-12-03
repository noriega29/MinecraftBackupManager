namespace MinecraftBackupManager.UI;

public enum MainMenuOption
{
    Invalid,
    Refresh,
    Configuration,
    Backups,
    Restorations,
    Information,
    Exit
}

public sealed class MainMenu
{
    private readonly ConsoleUI _console;

    public MainMenu(ConsoleUI console)
    {
        _console = console;
    }

    public MainMenuOption Show(
        string? notice = null,
        bool isPaused = false,
        IReadOnlyList<string>? backupNotices = null)
    {
        _console.ShowHeader("MINECRAFT BACKUP MANAGER");

        if (notice is not null)
        {
            _console.WriteLine(notice);
            _console.WriteLine();
        }

        if (isPaused)
        {
            _console.WriteLine("Respaldos automáticos: EN PAUSA");
            _console.WriteLine();
        }

        if (backupNotices is { Count: > 0 })
        {
            _console.WriteLine("Avisos:");

            foreach (string backupNotice in backupNotices)
            {
                _console.WriteLine($"  {backupNotice}");
            }

            _console.WriteLine();
        }

        _console.WriteLine("1. Configuración");
        _console.WriteLine("2. Copias de seguridad");
        _console.WriteLine("3. Restauraciones");
        _console.WriteLine("4. Informacion de la aplicacion");
        _console.WriteLine("0. Salir");

        _console.WriteLine();

        string input = _console.ReadInput("Seleccione una opción: ");

        return input switch
        {
            "" => MainMenuOption.Refresh,
            "1" => MainMenuOption.Configuration,
            "2" => MainMenuOption.Backups,
            "3" => MainMenuOption.Restorations,
            "4" => MainMenuOption.Information,
            "0" => MainMenuOption.Exit,
            _ => MainMenuOption.Invalid
        };
    }
}