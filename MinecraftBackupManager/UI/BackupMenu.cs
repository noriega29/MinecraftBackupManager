using System.Globalization;
using MinecraftBackupManager.Backup;
using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Core;
using MinecraftBackupManager.Restic.Models;

namespace MinecraftBackupManager.UI;

public sealed class BackupMenu
{
    private readonly ConsoleUI _console;

    public BackupMenu(ConsoleUI console)
    {
        _console = console;
    }

    public async Task RunAsync(BackupServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        BackupManager manager = services.Manager;
        BackupScheduler scheduler = services.Scheduler;

        while (true)
        {
            _console.Clear();
            _console.ShowHeader("COPIAS DE SEGURIDAD");

            ShowStatus(manager, scheduler);

            _console.WriteLine("1. Crear respaldo inicial");
            _console.WriteLine("2. Crear respaldo manual");
            _console.WriteLine(scheduler.IsPaused
                ? "3. Reanudar respaldos automáticos"
                : "3. Pausar respaldos automáticos");
            _console.WriteLine("0. Volver");
            _console.WriteLine();

            switch (_console.ReadInput("Seleccione una opción: "))
            {
                case "0":
                    return;

                case "1":
                    if (await ConfirmInitialBackupAsync(services.Repository))
                    {
                        await RunBackupAsync(manager, ResticBackupKind.Initial);
                    }

                    break;

                case "2":
                    await RunBackupAsync(manager, ResticBackupKind.Manual);
                    break;

                case "3":
                    TogglePause(scheduler);
                    break;

                case "":
                    // ENTER vacío: la siguiente vuelta redibuja el estado.
                    break;

                default:
                    _console.WriteLine();
                    _console.WriteLine("Opción inválida.");
                    _console.Pause();
                    break;
            }
        }
    }

    private void ShowStatus(BackupManager manager, BackupScheduler scheduler)
    {
        _console.WriteLine(scheduler.IsPaused
            ? "Respaldos automáticos: EN PAUSA"
            : "Respaldos automáticos: ACTIVOS");

        if (manager.IsRunning)
        {
            _console.WriteLine("Hay un respaldo en curso.");
        }

        _console.WriteLine();
    }

    private static void TogglePause(BackupScheduler scheduler)
    {
        if (scheduler.IsPaused)
        {
                        scheduler.Resume();
        }
        else
        {
            scheduler.Pause();
        }
    }

    // Devuelve true si se debe crear el respaldo inicial.
    private async Task<bool> ConfirmInitialBackupAsync(IBackupRepository repository)
    {
        _console.WriteLine();
        _console.WriteLine("Consultando las copias...");

        IReadOnlyList<ResticSnapshot> snapshots;

        try
        {
            // Si falla, Application muestra el motivo y no se respalda.
            snapshots = await repository.ListSnapshotsAsync(ResticBackupKind.Initial);
        }
        finally
        {
            _console.DiscardPendingInput();
        }

        if (snapshots.Count == 0)
        {
            return true;
        }

        // La lista llega ordenada por fecha: la última es la más reciente.
        ResticSnapshot latest = snapshots[^1];

        string date = latest.Time.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        _console.WriteLine();
        _console.WriteLine($"Ya existe un respaldo inicial ({date}).");
        _console.WriteLine($"Carpeta: {string.Join(", ", latest.Paths)}");

        return _console.Confirm("¿Crear otro?");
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
