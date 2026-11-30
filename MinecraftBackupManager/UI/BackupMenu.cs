using MinecraftBackupManager.Backup;
using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Restic.Models;

namespace MinecraftBackupManager.UI;

public sealed class BackupMenu
{
    private readonly ConsoleUI _console;

    public BackupMenu(ConsoleUI console)
    {
        _console = console;
    }

    public async Task RunAsync(BackupManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);

        while (true)
        {
            _console.Clear();
            _console.ShowHeader("COPIAS DE SEGURIDAD");

            _console.WriteLine("2. Crear respaldo manual");
            _console.WriteLine("0. Volver");
            _console.WriteLine();

            switch (_console.ReadInput("Seleccione una opción: "))
            {
                case "0":
                    return;

                case "2":
                    await RunBackupAsync(manager, ResticBackupKind.Manual);
                    break;

                default:
                    _console.WriteLine();
                    _console.WriteLine("Opción inválida.");
                    _console.Pause();
                    break;
            }
        }
    }

    private async Task RunBackupAsync(BackupManager manager, ResticBackupKind kind)
    {
        _console.WriteLine();
        _console.WriteLine("Respaldando, no cierres la ventana...");

        BackupReport report;

        try
        {
            report = await manager.RunBackupAsync(kind);
        }
        finally
        {
            // Así un ENTER pulsado durante la espera no se salta el resultado.
            _console.DiscardPendingInput();
        }

        _console.WriteLine();

        foreach (string line in BackupReportFormatter.Format(report))
        {
            _console.WriteLine(line);
        }

        _console.Pause();
    }
}
