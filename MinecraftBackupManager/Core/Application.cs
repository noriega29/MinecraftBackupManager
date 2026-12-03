using System.Runtime.InteropServices;
using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Infrastructure;
using MinecraftBackupManager.Logging;
using MinecraftBackupManager.Logging.Models;
using MinecraftBackupManager.Restic;
using MinecraftBackupManager.Security;
using MinecraftBackupManager.UI;

namespace MinecraftBackupManager.Core;

public sealed class Application
{
    private readonly ApplicationPaths _paths;
    private readonly LogManager _logManager;
    private readonly CredentialManager _credentialManager;
    private readonly ConfigurationManager _configurationManager;
    private readonly SetupStatusChecker _statusChecker;
    private readonly SetupWizard _setupWizard;
    private readonly ConsoleUI _console;
    private readonly MainMenu _mainMenu;
    private readonly ConfigurationMenu _configurationMenu;
    private readonly BackupMenu _backupMenu;
    private readonly RestorationMenu _restorationMenu;
    private readonly InformationMenu _informationMenu;
    private readonly BackupNotices _notices = new();

    // Es null mientras la configuración esté incompleta.
    private BackupServices? _services;

    // La pausa se conserva al reconstruir las piezas.
    private bool _schedulerPaused;
    // Queda en true si al liberar las piezas el guardado seguía desactivado.
    private bool _autosaveLeftDisabled;

    public Application()
    {
        _paths = new ApplicationPaths();
        _logManager = new LogManager(_paths);
        _credentialManager = new CredentialManager(_paths);
        _configurationManager = new ConfigurationManager(_paths);
        _console = new ConsoleUI();

        var validator = new ConfigurationValidator();
        var changeChecker = new ConfigurationChangeChecker(validator);

        _statusChecker = new SetupStatusChecker(_configurationManager, validator, _credentialManager);
        _setupWizard = new SetupWizard(_console, _configurationManager, _credentialManager, changeChecker, _logManager);

        _mainMenu = new MainMenu(_console);

        var repositoryEditor = new RepositoryEditor(
            _console,
            changeChecker,
            restic => new ResticClient(
                restic,
                _credentialManager,
                new ResticExecutableLocator(),
                new ResticProcessRunner(),
                _logManager),
            _logManager);

        _configurationMenu = new ConfigurationMenu(
            _console,
            _configurationManager,
            validator,
            changeChecker,
            () => _services?.Manager.IsRunning ?? false,
            TryHoldBackups,
            ReleaseBackups,
            ApplyConfigurationAsync,
            _credentialManager,
            repositoryEditor);

        _backupMenu = new BackupMenu(_console);
        _restorationMenu = new RestorationMenu(_console);
        _informationMenu = new InformationMenu(_console);
    }

    public async Task RunAsync()
    {
        // Mientras exista este registro, al cerrar la ventana se detiene todo en orden.
        using PosixSignalRegistration closeRegistration =
            PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnWindowClosing);

        try
        {
            await RunSafelyAsync("el arranque", LoadSetupAsync);
            await RunMainMenuAsync();
        }
        finally
        {
            _console.WriteLine();
            _console.WriteLine("Cerrando, espera...");

            await DisposeServicesAsync();

            WarnIfAutosaveDisabled();
        }

        _console.Clear();
        _console.WriteLine("Gracias por usar Minecraft Backup Manager.");
        _console.WriteLine("Minecraft Backup Manager se ha cerrado.");
    }

    private async Task RunMainMenuAsync()
    {
        bool isRunning = true;

        while (isRunning)
        {
            _console.Clear();

            string? notice = _services is null
                ? "La configuración está incompleta. Entra en Configuración."
                : null;

            MainMenuOption option = _mainMenu.Show(
                notice,
                _services?.Scheduler.IsPaused ?? false,
                _notices.GetAll());

            switch (option)
            {
                case MainMenuOption.Refresh:
                    // No se hace nada: la siguiente vuelta redibuja el menú.
                    break;

                case MainMenuOption.Exit:
                    isRunning = !ConfirmExit();
                    break;

                case MainMenuOption.Invalid:
                    _console.WriteLine();
                    _console.WriteLine("Opción inválida.");
                    _console.Pause();
                    break;

                default:
                    await RunSafelyAsync($"la opción {option}", () => RunOptionAsync(option));
                    break;
            }
        }
    }

    // Cualquier respuesta distinta de "s" vuelve al menú.
    private bool ConfirmExit()
    {
        _console.WriteLine();

        if (_services?.Manager.IsRunning ?? false)
        {
            _console.WriteLine("Hay un respaldo en curso. Si sales, se cancelará.");

            return _console.Confirm("¿Salir de todos modos?");
        }

        _console.WriteLine("Si sales, no se harán respaldos automáticos.");

        return _console.Confirm("¿Salir?");
    }

    private void WarnIfAutosaveDisabled()
    {
        if (!_autosaveLeftDisabled)
        {
            return;
        }

        _console.WriteLine();
        _console.WriteLine("AVISO: no se pudo reactivar el guardado automático.");
        _console.WriteLine("Ejecuta 'save-on' en el servidor.");
        _console.Pause();
    }

    // Un error no cierra la aplicación: se muestra y se continúa.
    private async Task RunSafelyAsync(string context, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            _console.WriteLine();
            _console.WriteLine("Operación cancelada.");
            _console.Pause();
        }
        catch (Exception exception)
        {
            ShowError(context, exception);
        }
    }

    private async Task RunOptionAsync(MainMenuOption option)
    {
        switch (option)
        {
            case MainMenuOption.Configuration:
                await OpenConfigurationAsync();
                break;

            case MainMenuOption.Backups:
                await OpenBackupMenuAsync();
                break;

            case MainMenuOption.Restorations:
                _restorationMenu.Run();
                break;

            case MainMenuOption.Information:
                _informationMenu.Run();
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(option), option, "La opción del menú no es válida.");
        }
    }

    private async Task OpenBackupMenuAsync()
    {
        // Si faltaba algo, se revisa de nuevo.
        if (_services is null)
        {
            await LoadSetupAsync();
        }

        if (_services is null)
        {
            _console.WriteLine();
            _console.WriteLine("Completa la configuración antes de hacer respaldos.");
            _console.Pause();

            return;
        }

        await _backupMenu.RunAsync(_services);
    }

    private async Task OpenConfigurationAsync()
    {
        SetupStatus status = _statusChecker.Check();

        // Sin configuración que mostrar: se resuelve o se avisa, y se vuelve al menú.
        if (status.Config is null)
        {
            await LoadSetupAsync();
            return;
        }

        // Los errores de validación ya los muestra el propio menú.
        if (_services is null && status.State != SetupState.ConfigurationInvalid)
        {
            await LoadSetupAsync();
        }

        await _configurationMenu.RunAsync();
    }

    // Revisa la configuración guardada, completa lo que falte y crea las piezas.
    private async Task LoadSetupAsync()
    {
        SetupStatus status = _statusChecker.Check();

        switch (status.State)
        {
            case SetupState.NotConfigured:
                await CreateServicesAndPrepareRepositoryAsync(_setupWizard.RunFirstSetup());
                break;

            case SetupState.ConfigurationDamaged:
                await RecreateDamagedConfigurationAsync(status);
                break;

            case SetupState.ConfigurationUnsupported:
                ShowSetupProblem("No se puede usar el archivo de configuración. No se ha modificado:", status.Errors);
                _console.Pause();
                break;

            case SetupState.ConfigurationInvalid:
                ShowSetupProblem("La configuración tiene errores:", status.Errors);
                _console.WriteLine("Corrígelos en Configuración para poder hacer respaldos.");
                _console.Pause();
                break;

            case SetupState.CredentialsMissing:

            case SetupState.CredentialsUnreadable:
                _setupWizard.AskPasswords();
                await CreateServicesAndPrepareRepositoryAsync(status.Config!);
                break;

            case SetupState.Ready:
                await ReplaceAndStartServicesAsync(status.Config!);
                break;
        }
    }

    // Frena los respaldos automáticos mientras se guarda la configuración.
    // Devuelve false si ya hay un respaldo en curso (y deja todo como estaba).
    private bool TryHoldBackups()
    {
        BackupServices? services = _services;

        // Sin piezas no hay planificador que frenar.
        if (services is null)
        {
            return true;
        }

        // Primero el freno y después la revisión: así no puede empezar uno entre ambas.
        services.Scheduler.Hold();

        if (services.Manager.IsRunning)
        {
            services.Scheduler.Release();

            return false;
        }

        return true;
    }

    // Si se reconstruyeron las piezas, el planificador nuevo nunca estuvo frenado y no pasa nada.
    private void ReleaseBackups()
    {
        _services?.Scheduler.Release();
    }

    // Se llama después de guardar un cambio en el menú de configuración.
    private async Task ApplyConfigurationAsync()
    {
        SetupStatus status = _statusChecker.Check();

        if (status.State == SetupState.Ready)
        {
            await ReplaceAndStartServicesAsync(status.Config!);
        }
        else
        {
            await DisposeServicesAsync();
        }
    }

    private async Task RecreateDamagedConfigurationAsync(SetupStatus status)
    {
        ShowSetupProblem("El archivo de configuración está dañado:", status.Errors);

        if (!_console.Confirm("¿Crear la configuración de nuevo? Se guardará una copia del archivo actual"))
        {
            return;
        }

        string copy = _configurationManager.CopyDamagedFile(DateTimeOffset.Now);

        _console.WriteLine($"Copia guardada en: {copy}");
        _console.Pause();

        await CreateServicesAndPrepareRepositoryAsync(_setupWizard.RunFirstSetup());
    }

    private async Task CreateServicesAndPrepareRepositoryAsync(ApplicationConfig config)
    {
        BackupServices services = await ReplaceServicesAsync(config);

        await _setupWizard.PrepareRepositoryAsync(services.Repository);

        // Se arranca después de preparar el repositorio, aunque la preparación falle.
        services.Scheduler.Start();
    }

    private async Task ReplaceAndStartServicesAsync(ApplicationConfig config)
    {
        BackupServices services = await ReplaceServicesAsync(config);

        services.Scheduler.Start();
    }

    private async Task<BackupServices> ReplaceServicesAsync(ApplicationConfig config)
    {
        await DisposeServicesAsync();

        var services = new BackupServices(config, _paths, _logManager, _credentialManager);

        services.Scheduler.BackupCompleted += _notices.AddReport;
        services.Scheduler.ProblemDetected += _notices.AddProblem;

        if (_schedulerPaused)
        {
            services.Scheduler.Pause();
        }

        _services = services;

        return services;
    }

    private async Task DisposeServicesAsync()
    {
        // Copia local: el cierre de ventana puede llamar a este método desde otro hilo.
        BackupServices? services = _services;

        if (services is null)
        {
            return;
        }

        _schedulerPaused = services.Scheduler.IsPaused;

        await services.DisposeAsync();

        // Se consulta después de cerrar, porque el cierre intenta reactivar el guardado.
        _autosaveLeftDisabled |= services.IsAutosaveDisabled;

        _services = null;
    }

    // Se ejecuta en otro hilo. Windows termina el proceso cuando este método
    // acaba, por eso espera a que el cierre se complete.
    private void OnWindowClosing(PosixSignalContext context)
    {
        TryLogInformation("Cierre de ventana: deteniendo la aplicación.");

        try
        {
            DisposeServicesAsync().GetAwaiter().GetResult();

            TryLogInformation("Cierre de ventana completado.");
        }
        catch (Exception exception)
        {
            TryLogError($"Error al cerrar la ventana: {exception}");
        }
    }

    private void ShowSetupProblem(string message, IReadOnlyList<string> errors)
    {
        _console.Clear();
        _console.ShowHeader("CONFIGURACIÓN");
        _console.WriteLine(message);

        foreach (string error in errors)
        {
            _console.WriteLine($"- {error}");
        }

        _console.WriteLine();
    }

    private void ShowError(string context, Exception exception)
    {
        // exception.ToString() incluye el tipo de error y dónde ocurrió.
        bool logged = TryLogError($"Error en {context}: {exception}");

        _console.WriteLine();
        _console.WriteLine("No se pudo completar la operación:");
        _console.WriteLine(exception.Message);
        _console.WriteLine();
        _console.WriteLine(logged
            ? "Los detalles están en application.log."
            : "Además, no se pudo escribir en application.log.");

        _console.Pause();
    }

    private bool TryLogError(string message)
    {
        try
        {
            _logManager.Error(LogCategory.Application, message);

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void TryLogInformation(string message)
    {
        try
        {
            _logManager.Information(LogCategory.Application, message);
        }
        catch
        {
            // Un fallo del registro no debe interrumpir el cierre.
        }
    }
}
