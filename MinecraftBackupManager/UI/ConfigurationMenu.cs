using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;

namespace MinecraftBackupManager.UI;

public sealed class ConfigurationMenu
{
    // Columna donde empiezan los valores del menú.
    private const int ValueColumn = 52;

    private readonly ConsoleUI _console;
    private readonly ConfigurationManager _configurationManager;
    private readonly ConfigurationValidator _validator;
    private readonly ConfigurationChangeChecker _changeChecker;
    private readonly Func<bool> _isBackupRunning;
    private readonly Func<Task> _applyChanges;

    public ConfigurationMenu(
        ConsoleUI console,
        ConfigurationManager configurationManager,
        ConfigurationValidator validator,
        ConfigurationChangeChecker changeChecker,
        Func<bool> isBackupRunning,
        Func<Task> applyChanges)
    {
        _console = console;
        _configurationManager = configurationManager;
        _validator = validator;
        _changeChecker = changeChecker;
        _isBackupRunning = isBackupRunning;
        _applyChanges = applyChanges;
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
        ShowOption("2. Carpeta de las copias", config.Restic.RepositoryPath);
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
        if (option is "1" or "3" or "5" or "6" && BlockedByBackup())
        {
            return;
        }

        ApplicationConfig? changed = null;

        switch (option)
        {
            case "1":
                changed = EditServerDirectory(config);
                break;

            case "3":
                changed = EditRcon(config);
                break;

            case "5":
                config.MinecraftServer.AllowBackupWhenServerIsOff = !config.MinecraftServer.AllowBackupWhenServerIsOff;
                changed = config;
                break;

            case "6":
                changed = EditHourlyCount(config);
                break;

            case "2" or "4" or "7":
                ShowMessage("Esta opción se encuentra en desarrollo.");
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

    private async Task SaveAsync(ApplicationConfig config)
    {
        // Un respaldo pudo empezar mientras se escribía la respuesta.
        if (BlockedByBackup())
        {
            return;
        }

        _configurationManager.Save(config);

        await _applyChanges();

        ShowMessage("Cambio guardado.");
    }

    private bool BlockedByBackup()
    {
        if (!_isBackupRunning())
        {
            return false;
        }

        ShowMessage("Hay un respaldo en curso. Espera a que termine para cambiar la configuración.");

        return true;
    }

    private void ShowMessage(string message)
    {
        _console.WriteLine();
        _console.WriteLine(message);
        _console.Pause();
    }
}
