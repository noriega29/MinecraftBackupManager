using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Logging;
using MinecraftBackupManager.Logging.Models;
using MinecraftBackupManager.Restic;
using MinecraftBackupManager.Restic.Models;

namespace MinecraftBackupManager.UI;

// NewPassword es null si la contraseña guardada no cambia.
public sealed record RepositoryChange(ApplicationConfig Config, string? NewPassword);

/// <summary>
/// Pantallas para cambiar la carpeta de las copias, su contraseña y comprobar el repositorio.
/// </summary>
public sealed class RepositoryEditor
{
    private readonly ConsoleUI _console;
    private readonly ConfigurationChangeChecker _changeChecker;
    private readonly Func<ResticConfig, ResticClient> _createClient;
    private readonly LogManager _logManager;

    public RepositoryEditor(
        ConsoleUI console,
        ConfigurationChangeChecker changeChecker,
        Func<ResticConfig, ResticClient> createClient,
        LogManager logManager)
    {
        _console = console;
        _changeChecker = changeChecker;
        _createClient = createClient;
        _logManager = logManager;
    }

    // Comprueba la carpeta nueva antes de guardar. Devuelve null si no hay que cambiar nada.
    public async Task<RepositoryChange?> ChangeFolderAsync(ApplicationConfig config)
    {
        _console.WriteLine("Las copias anteriores se quedan en la carpeta antigua.");
        _console.WriteLine("Deja la respuesta vacía para no cambiar nada.");

        ApplicationConfig? changed = AskFolder(config);

        if (changed is null)
        {
            return null;
        }

        string path = changed.Restic.RepositoryPath;
        var change = new RepositoryChange(changed, null);

        try
        {
            ResticClient client = _createClient(changed.Restic);
            ResticRepositoryState state = await client.GetRepositoryStateAsync();

            switch (state)
            {
                case ResticRepositoryState.Ready:
                    _console.WriteLine("Hay un repositorio y se abre con tu contraseña.");
                    return change;

                case ResticRepositoryState.WrongPassword:
                    string? password = await AskPasswordThatOpensAsync(client);
                    return password is null ? null : change with { NewPassword = password };

                case ResticRepositoryState.NotInitialized when IsDriveAvailable(path):
                    if (!_console.Confirm("No hay un repositorio en esa carpeta. ¿Crearlo?"))
                    {
                        return null;
                    }

                    await client.InitializeRepositoryAsync();
                    _console.WriteLine("Repositorio creado.");
                    return change;

                default:
                    ShowUncheckedFolder("El disco no está disponible.");
                    return change;
            }
        }
        catch (Exception exception)
        {
            LogError($"No se pudo comprobar la carpeta del repositorio: {exception}");
            ShowUncheckedFolder(exception.Message);

            return change;
        }
    }

    // Devuelve la contraseña solo si se puede guardar.
    public async Task<string?> AskNewPasswordAsync(ApplicationConfig config)
    {
        string password = _console.ReadPassword("Contraseña del repositorio (vacía para cancelar): ");

        if (password.Length == 0)
        {
            return null;
        }

        try
        {
            ResticClient client = _createClient(config.Restic);
            ResticRepositoryState state = await client.GetRepositoryStateWithPasswordAsync(password);

            if (state == ResticRepositoryState.Ready)
            {
                return password;
            }

            if (state == ResticRepositoryState.WrongPassword)
            {
                return Reject("La contraseña no abre el repositorio.");
            }

            if (!IsDriveAvailable(config.Restic.RepositoryPath))
            {
                return Reject("El disco del repositorio no está disponible.");
            }

            _console.WriteLine("Todavía no hay un repositorio: repite la contraseña para confirmarla.");

            return _console.ReadPassword("Repite la contraseña: ") == password
                ? password
                : Reject("Las contraseñas no coinciden.");
        }
        catch (Exception exception)
        {
            LogError($"No se pudo comprobar la contraseña del repositorio: {exception}");

            return Reject($"No se pudo comprobar la contraseña: {exception.Message}");
        }
    }

    // Comprueba el repositorio configurado y ofrece crearlo si no existe.
    public async Task CheckAsync(ApplicationConfig config)
    {
        _console.WriteLine();
        _console.WriteLine("Comprobando el repositorio...");

        try
        {
            ResticClient client = _createClient(config.Restic);
            ResticRepositoryState state = await client.GetRepositoryStateAsync();

            switch (state)
            {
                case ResticRepositoryState.Ready:
                    _console.WriteLine("El repositorio está listo.");
                    break;

                case ResticRepositoryState.WrongPassword:
                    _console.WriteLine("La contraseña guardada no abre el repositorio. Cámbiala en Contraseñas.");
                    break;

                case ResticRepositoryState.NotInitialized when IsDriveAvailable(config.Restic.RepositoryPath):
                    if (_console.Confirm("No hay un repositorio. ¿Crearlo?"))
                    {
                        await client.InitializeRepositoryAsync();
                        _console.WriteLine("Repositorio creado.");
                    }

                    break;

                default:
                    _console.WriteLine("El disco del repositorio no está disponible.");
                    break;
            }
        }
        catch (Exception exception)
        {
            LogError($"No se pudo comprobar el repositorio: {exception}");
            _console.WriteLine($"No se pudo comprobar el repositorio: {exception.Message}");
        }

        _console.Pause();
    }

    // Devuelve null si la respuesta está vacía o la carpeta es la misma.
    private ApplicationConfig? AskFolder(ApplicationConfig config)
    {
        while (true)
        {
            string input = _console.ReadPath("Nueva carpeta del repositorio: ");

            if (input.Length == 0
                || string.Equals(input, config.Restic.RepositoryPath, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            ConfigurationChangeResult result = _changeChecker.Check(
                config, ConfigurationField.RepositoryPath, candidate => candidate.Restic.RepositoryPath = input);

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

    private async Task<string?> AskPasswordThatOpensAsync(ResticClient client)
    {
        _console.WriteLine("La contraseña guardada no abre ese repositorio.");

        while (true)
        {
            string password = _console.ReadPassword("Contraseña de ese repositorio (vacía para cancelar): ");

            if (password.Length == 0)
            {
                return null;
            }

            if (await client.GetRepositoryStateWithPasswordAsync(password) == ResticRepositoryState.Ready)
            {
                return password;
            }

            _console.WriteLine("La contraseña no abre el repositorio.");
        }
    }

    // Distingue "no hay repositorio" de "el disco no está conectado".
    private static bool IsDriveAvailable(string path)
    {
        return Directory.Exists(Path.GetPathRoot(path));
    }

    private void ShowUncheckedFolder(string reason)
    {
        _console.WriteLine($"No se pudo comprobar la carpeta: {reason}");
        _console.WriteLine("Se guardará igualmente. Usa la opción 7 para reintentarlo.");
    }

    private string? Reject(string reason)
    {
        _console.WriteLine(reason);
        _console.WriteLine("No se ha cambiado nada.");
        _console.Pause();

        return null;
    }

    // Un fallo del registro nunca debe interrumpir la configuración.
    private void LogError(string message)
    {
        try
        {
            _logManager.Error(LogCategory.Application, message);
        }
        catch
        {
            // Se ignora deliberadamente.
        }
    }
}
