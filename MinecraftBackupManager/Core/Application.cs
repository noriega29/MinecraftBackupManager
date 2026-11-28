using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Infrastructure;
using MinecraftBackupManager.Logging;
using MinecraftBackupManager.Logging.Models;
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

    // Es null mientras la configuración esté incompleta.
    private BackupServices? _services;

    public Application()
    {
        _paths = new ApplicationPaths();
        _logManager = new LogManager(_paths);
        _credentialManager = new CredentialManager(_paths);
        _configurationManager = new ConfigurationManager(_paths);
        _console = new ConsoleUI();

        var validator = new ConfigurationValidator();

        _statusChecker = new SetupStatusChecker(_configurationManager, validator, _credentialManager);

        _setupWizard = new SetupWizard(
            _console,
            _configurationManager,
            _credentialManager,
            new ConfigurationChangeChecker(validator),
            _logManager);

        _mainMenu = new MainMenu(_console);
        _configurationMenu = new ConfigurationMenu(_console);
        _backupMenu = new BackupMenu(_console);
        _restorationMenu = new RestorationMenu(_console);
        _informationMenu = new InformationMenu(_console);
    }

    public async Task RunAsync()
    {
        try
        {
            await RunSafelyAsync("el arranque", LoadSetupAsync);
            await RunMainMenuAsync();
        }
        finally
        {
            if (_services is not null)
            {
                await _services.DisposeAsync();
            }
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

            MainMenuOption option = _mainMenu.Show(notice);

            switch (option)
            {
                case MainMenuOption.Exit:
                    isRunning = false;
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
        // Si faltaba algo, se revisa de nuevo al entrar en las secciones que lo necesitan.
        if (_services is null && option is MainMenuOption.Configuration or MainMenuOption.Backups)
        {
            await LoadSetupAsync();
        }

        switch (option)
        {
            case MainMenuOption.Configuration:
                _configurationMenu.Run();
                break;

            case MainMenuOption.Backups:
                _backupMenu.Run();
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
                _console.WriteLine("Corrígelos para poder hacer respaldos.");
                _console.Pause();
                break;

            case SetupState.CredentialsMissing:
            case SetupState.CredentialsUnreadable:
                _setupWizard.AskPasswords();
                await CreateServicesAndPrepareRepositoryAsync(status.Config!);
                break;

            case SetupState.Ready:
                CreateServices(status.Config!);
                break;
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
        BackupServices services = CreateServices(config);

        await _setupWizard.PrepareRepositoryAsync(services.Repository);
    }

    private BackupServices CreateServices(ApplicationConfig config)
    {
        _services = new BackupServices(config, _paths, _logManager, _credentialManager);

        return _services;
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
}
