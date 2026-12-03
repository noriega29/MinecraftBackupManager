using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Security;
using MinecraftBackupManager.Security.Models;

namespace MinecraftBackupManager.UI;

public sealed class ConfigurationMenu
{
    // Columna donde empiezan los valores del menú.
    private const int ValueColumn = 52;
    private const string BackupRunningMessage = "Hay un respaldo en curso. Espera a que termine para cambiar la configuración.";

    private readonly ConsoleUI _console;
    private readonly ConfigurationManager _configurationManager;
    private readonly ConfigurationValidator _validator;
    private readonly ConfigurationChangeChecker _changeChecker;
    private readonly Func<bool> _isBackupRunning;
    private readonly Func<bool> _holdBackups;
    private readonly Action _releaseBackups;
    private readonly Func<Task> _applyChanges;
    private readonly CredentialManager _credentialManager;
    private readonly RepositoryEditor _repositoryEditor;

    public ConfigurationMenu(
        ConsoleUI console,
        ConfigurationManager configurationManager,
        ConfigurationValidator validator,
        ConfigurationChangeChecker changeChecker,
        Func<bool> isBackupRunning,
        Func<bool> holdBackups,
        Action releaseBackups,
        Func<Task> applyChanges,
        CredentialManager credentialManager,
        RepositoryEditor repositoryEditor)
    {
        _console = console;
        _configurationManager = configurationManager;
        _validator = validator;
        _changeChecker = changeChecker;
        _isBackupRunning = isBackupRunning;
        _holdBackups = holdBackups;
        _releaseBackups = releaseBackups;
        _applyChanges = applyChanges;
        _credentialManager = credentialManager;
        _repositoryEditor = repositoryEditor;
    }

    public async Task RunAsync()
    {
        while (true)
        {
            // Se carga en cada vuelta para mostrar siempre lo que está guardado.
            ApplicationConfig? config = _configurationManager.Load();

            if (config is null)
            {
                return;
            }

            // Un config.json editado a mano puede traer una sección como null.
            config.MinecraftServer ??= new MinecraftServerConfig();
            config.Restic ??= new ResticConfig();
            config.Retention ??= new RetentionConfig();

            Show(config);

            string option = _console.ReadInput("Seleccione una opción: ");

            if (option == "0")
            {
                return;
            }

            await EditAsync(config, option);
        }
    }

    private void Show(ApplicationConfig config)
    {
        _console.Clear();
        _console.ShowHeader("CONFIGURACIÓN");

        ConfigurationValidationResult validation = _validator.Validate(config);

        if (!validation.IsValid)
        {
            _console.WriteLine("Hay errores:");

            foreach (string error in validation.Errors)
            {
                _console.WriteLine($"- {error}");
            }

            _console.WriteLine();
        }

        MinecraftServerConfig server = config.MinecraftServer;
        string offline = server.AllowBackupWhenServerIsOff ? "Sí" : "No";

        ShowOption("1. Carpeta del servidor", server.ServerDirectory);
        ShowOption("2. Carpeta del repositorio", config.Restic.RepositoryPath);
        ShowOption("3. Conexión RCON", $"{server.RconHost}:{server.RconPort}");
        ShowOption("4. Contraseñas", "**********");
        ShowOption("5. Respaldos automáticos con el servidor apagado", offline);
        ShowOption("6. Copias por hora que se conservan", config.Retention.HourlyCount.ToString());
        _console.WriteLine("7. Comprobar o crear el repositorio");
        _console.WriteLine("0. Volver");
        _console.WriteLine();
    }

    // PadRight añade espacios hasta que el texto ocupa el ancho indicado.
    private void ShowOption(string label, string value)
    {
        _console.WriteLine($"{label.PadRight(ValueColumn)}{value}");
    }

    private async Task EditAsync(ApplicationConfig config, string option)
    {
        if (option is "1" or "2" or "3" or "4" or "5" or "6" or "7" && BlockedByBackup())
        {
            return;
        }

        ApplicationConfig? changed = null;

        switch (option)
        {
            case "1":
                changed = EditServerDirectory(config);
                break;

            case "2":
                RepositoryChange? repository = await _repositoryEditor.ChangeFolderAsync(config);

                if (repository is not null)
                {
                    await SaveAsync(repository.Config, repository.NewPassword);
                }

                break;

            case "3":
                changed = EditRcon(config);
                break;

            case "4":
                await EditPasswordsAsync(config);
                break;

            case "5":
                config.MinecraftServer.AllowBackupWhenServerIsOff = !config.MinecraftServer.AllowBackupWhenServerIsOff;
                changed = config;
                break;

            case "6":
                changed = EditHourlyCount(config);
                break;

            case "7":
                await _repositoryEditor.CheckAsync(config);
                break;

            default:
                ShowMessage("Opción inválida.");
                break;
        }

        if (changed is not null)
        {
            await SaveAsync(changed);
        }
    }

    // Devuelve null si no hay que guardar nada.
    private ApplicationConfig? EditServerDirectory(ApplicationConfig config)
    {
        _console.WriteLine("Deja la respuesta vacía para no cambiar nada.");

        ApplicationConfig? changed = AskChange(
            config,
            ConfigurationField.ServerDirectory,
            () => _console.ReadPath("Nueva carpeta del servidor: "),
            (candidate, input) => candidate.MinecraftServer.ServerDirectory = input);

        string previous = config.MinecraftServer.ServerDirectory;

        if (changed is null
            || string.Equals(changed.MinecraftServer.ServerDirectory, previous, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (previous.Length > 0)
        {
            _console.WriteLine();
            _console.WriteLine("La retención no borrará las copias hechas desde la carpeta anterior.");

            if (!_console.Confirm("¿Cambiar la carpeta del servidor?"))
            {
                return null;
            }
        }

        return changed;
    }

    private ApplicationConfig? EditRcon(ApplicationConfig config)
    {
        _console.WriteLine("Deja la respuesta vacía para conservar el valor actual.");

        ApplicationConfig? withHost = AskChange(
            config,
            ConfigurationField.RconHost,
            () => _console.ReadInput($"Host RCON [{config.MinecraftServer.RconHost}]: "),
            (candidate, input) => candidate.MinecraftServer.RconHost = input);

        ApplicationConfig current = withHost ?? config;

        ApplicationConfig? withPort = AskChange(
            current,
            ConfigurationField.RconPort,
            () => _console.ReadInput($"Puerto RCON [{current.MinecraftServer.RconPort}]: "),
            (candidate, input) =>
            {
                // Si no es un número queda en 0, que la validación rechaza.
                int.TryParse(input, out int port);
                candidate.MinecraftServer.RconPort = port;
            });

        return withPort ?? withHost;
    }

    private ApplicationConfig? EditHourlyCount(ApplicationConfig config)
    {
        _console.WriteLine("Deja la respuesta vacía para conservar el valor actual.");

        string range = $"{RetentionConfig.MinimumCount}-{RetentionConfig.MaximumHourlyCount}";

        return AskChange(
            config,
            ConfigurationField.HourlyCount,
            () => _console.ReadInput($"Copias por hora ({range}) [{config.Retention.HourlyCount}]: "),
            (candidate, input) =>
            {
                int.TryParse(input, out int count);
                candidate.Retention.HourlyCount = count;
            });
    }

    // Pide un dato hasta que sea válido. Una respuesta vacía devuelve null.
    private ApplicationConfig? AskChange(
        ApplicationConfig config,
        ConfigurationField field,
        Func<string> read,
        Action<ApplicationConfig, string> apply)
    {
        while (true)
        {
            string input = read();

            if (input.Length == 0)
            {
                return null;
            }

            ConfigurationChangeResult result = _changeChecker.Check(config, field, candidate => apply(candidate, input));

            if (result.IsAccepted)
            {
                return result.Config;
            }

            foreach (string error in result.Errors)
            {
                _console.WriteLine(error);
            }
        }
    }

    private async Task SaveAsync(ApplicationConfig config, string? newRepositoryPassword = null)
    {
        // Los respaldos automáticos se frenan mientras se guarda.
        if (!TryHoldBackups())
        {
            return;
        }

        try
        {
            if (newRepositoryPassword is not null)
            {
                UpdateCredentials(credentials => credentials.ResticRepositoryPassword = newRepositoryPassword);
            }

            _configurationManager.Save(config);

            await _applyChanges();
        }
        finally
        {
            // Pase lo que pase, el freno se quita.
            _releaseBackups();
        }

        ShowMessage("Cambio guardado.");
    }

    private async Task EditPasswordsAsync(ApplicationConfig config)
    {
        _console.Clear();
        _console.ShowHeader("CONTRASEÑAS");
        _console.WriteLine("Aquí cambias las contraseñas que usa la aplicación,");
        _console.WriteLine("no las del servidor ni la del repositorio.");
        _console.WriteLine();
        _console.WriteLine("1. Contraseña RCON");
        _console.WriteLine("2. Contraseña de las copias");
        _console.WriteLine("0. Volver");
        _console.WriteLine();

        switch (_console.ReadInput("Seleccione una opción: "))
        {
            case "1":
                string rcon = _console.ReadPassword("Nueva contraseña RCON (vacía para cancelar): ");

                if (rcon.Length > 0)
                {
                    await SaveCredentialsAsync(credentials => credentials.RconPassword = rcon);
                }

                break;

            case "2":
                string? password = await _repositoryEditor.AskNewPasswordAsync(config);

                if (password is not null)
                {
                    await SaveCredentialsAsync(credentials => credentials.ResticRepositoryPassword = password);
                }

                break;

            case "0":
                break;

            default:
                ShowMessage("Opción inválida.");
                break;
        }
    }

    private async Task SaveCredentialsAsync(Action<CredentialsData> change)
    {
        if (!TryHoldBackups())
        {
            return;
        }

        try
        {
            UpdateCredentials(change);
            
            await _applyChanges();
        }
        finally
        {
            _releaseBackups();
        }

        ShowMessage("Contraseña guardada.");
    }

    private void UpdateCredentials(Action<CredentialsData> change)
    {
        CredentialsData credentials = _credentialManager.Load() ?? new CredentialsData();

        change(credentials);

        _credentialManager.Save(credentials);
    }

    private bool BlockedByBackup()
    {
        if (!_isBackupRunning())
        {
            return false;
        }

        ShowMessage(BackupRunningMessage);

        return true;
    }

    // Frena los respaldos automáticos antes de guardar. Devuelve false si ya hay un respaldo en curso.
    private bool TryHoldBackups()
    {
        if (_holdBackups())
        {
            return true;
        }

        ShowMessage(BackupRunningMessage);
        
        return false;
    }

    private void ShowMessage(string message)
    {
        _console.WriteLine();
        _console.WriteLine(message);
        _console.Pause();
    }
}
