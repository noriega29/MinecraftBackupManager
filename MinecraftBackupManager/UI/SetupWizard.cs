using System.Globalization;
using MinecraftBackupManager.Configuration;
using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Logging;
using MinecraftBackupManager.Logging.Models;
using MinecraftBackupManager.Restic;
using MinecraftBackupManager.Restic.Models;
using MinecraftBackupManager.Security;
using MinecraftBackupManager.Security.Models;

namespace MinecraftBackupManager.UI
{
    /// <summary>
    /// Asistente por consola para la configuración inicial, las contraseñas y el repositorio.
    /// </summary>
    public sealed class SetupWizard
    {
        private readonly ConsoleUI _console;
        private readonly ConfigurationManager _configurationManager;
        private readonly CredentialManager _credentialManager;
        private readonly ConfigurationChangeChecker _changeChecker;
        private readonly LogManager _logManager;

        public SetupWizard(
            ConsoleUI console,
            ConfigurationManager configurationManager,
            CredentialManager credentialManager,
            ConfigurationChangeChecker changeChecker,
            LogManager logManager)
        {
            _console = console ?? throw new ArgumentNullException(nameof(console));
            _configurationManager = configurationManager ?? throw new ArgumentNullException(nameof(configurationManager));
            _credentialManager = credentialManager ?? throw new ArgumentNullException(nameof(credentialManager));
            _changeChecker = changeChecker ?? throw new ArgumentNullException(nameof(changeChecker));
            _logManager = logManager ?? throw new ArgumentNullException(nameof(logManager));
        }

        // Pide todos los datos. No se guarda nada hasta tenerlos completos.
        public ApplicationConfig RunFirstSetup()
        {
            _console.Clear();
            _console.ShowHeader("CONFIGURACIÓN INICIAL");
            _console.WriteLine("Vamos a crear la configuración.");
            _console.WriteLine();

            var config = new ApplicationConfig();

            config = AskField(
                config,
                ConfigurationField.ServerDirectory,
                () => _console.ReadPath("Carpeta del servidor: "),
                (candidate, input) => candidate.MinecraftServer.ServerDirectory = input);

            config = AskField(
                config,
                ConfigurationField.RepositoryPath,
                () => _console.ReadPath("Carpeta del repositorio (mejor en otro disco): "),
                (candidate, input) => candidate.Restic.RepositoryPath = input);

            config = AskField(
                config,
                ConfigurationField.RconHost,
                () => _console.ReadWithDefault("Host RCON", config.MinecraftServer.RconHost),
                (candidate, input) => candidate.MinecraftServer.RconHost = input);

            config = AskField(
                config,
                ConfigurationField.RconPort,
                () => _console.ReadWithDefault("Puerto RCON", config.MinecraftServer.RconPort.ToString(CultureInfo.InvariantCulture)),
                (candidate, input) =>
                {
                    // Si no es un número queda en 0, que la validación rechaza.
                    int.TryParse(input, out int port);
                    candidate.MinecraftServer.RconPort = port;
                });

            CredentialsData credentials = AskCredentials();

            // Primero las credenciales: si algo falla entre ambos, se repetirá el asistente.
            _credentialManager.Save(credentials);
            _configurationManager.Save(config);

            TryLog(log => log.Information(LogCategory.Application, "Configuración inicial guardada."));

            _console.WriteLine();
            _console.WriteLine("Configuración guardada.");

            return config;
        }

        // Se usa cuando faltan las credenciales o no se pueden leer.
        public void AskPasswords()
        {
            _console.Clear();
            _console.ShowHeader("CONTRASEÑAS");
            _console.WriteLine("No hay contraseñas guardadas o no se pueden leer.");
            _console.WriteLine("Escríbelas de nuevo.");
            _console.WriteLine();

            _credentialManager.Save(AskCredentials());

            TryLog(log => log.Information(LogCategory.Application, "Credenciales guardadas de nuevo."));
        }

        // Comprueba el repositorio y lo inicializa si todavía no existe.
        public async Task PrepareRepositoryAsync(ResticClient repository)
        {
            ArgumentNullException.ThrowIfNull(repository);

            _console.WriteLine();
            _console.WriteLine("Comprobando el repositorio de copias...");

            try
            {
                ResticRepositoryState state = await repository.GetRepositoryStateAsync();

                while (state == ResticRepositoryState.WrongPassword)
                {
                    _console.WriteLine("La contraseña no abre el repositorio que ya existe en esa carpeta.");

                    string password = AskPassword("Contraseña de las copias: ");

                    state = await repository.GetRepositoryStateWithPasswordAsync(password);

                    // Solo se guarda si abre el repositorio.
                    if (state == ResticRepositoryState.Ready)
                    {
                        SaveRepositoryPassword(password);
                    }
                }

                if (state == ResticRepositoryState.NotInitialized)
                {
                    await repository.InitializeRepositoryAsync();

                    _console.WriteLine("Repositorio de copias inicializado.");
                }
                else
                {
                    _console.WriteLine("Repositorio de copias listo.");
                }
            }
            catch (Exception exception)
            {
                TryLog(log => log.Error(LogCategory.Application, $"No se pudo preparar el repositorio: {exception}"));

                _console.WriteLine("No se pudo preparar el repositorio:");
                _console.WriteLine(exception.Message);
                _console.WriteLine("La configuración se conserva. Podrás reintentarlo desde Configuración.");
            }

            _console.Pause();
        }

        // Repite la pregunta hasta que el dato sea válido.
        private ApplicationConfig AskField(
            ApplicationConfig config,
            ConfigurationField field,
            Func<string> read,
            Action<ApplicationConfig, string> apply)
        {
            while (true)
            {
                string input = read();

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

        private CredentialsData AskCredentials()
        {
            var credentials = new CredentialsData
            {
                RconPassword = AskPassword("Contraseña RCON: "),
                ResticRepositoryPassword = AskNewRepositoryPassword()
            };

            _console.WriteLine();
            _console.WriteLine("IMPORTANTE: guarda la contraseña de las copias en otro lugar.");
            _console.WriteLine("Sin ella no se pueden recuperar.");

            return credentials;
        }

        // Se pide dos veces porque con ella puede crearse el repositorio.
        private string AskNewRepositoryPassword()
        {
            while (true)
            {
                string password = AskPassword("Contraseña de las copias: ");

                if (password == _console.ReadPassword("Repite la contraseña: "))
                {
                    return password;
                }

                _console.WriteLine("Las contraseñas no coinciden.");
            }
        }

        private string AskPassword(string prompt)
        {
            while (true)
            {
                string password = _console.ReadPassword(prompt);

                if (password.Length > 0)
                {
                    return password;
                }

                _console.WriteLine("La contraseña no puede estar vacía.");
            }
        }

        private void SaveRepositoryPassword(string password)
        {
            CredentialsData credentials = _credentialManager.Load() ?? new CredentialsData();

            credentials.ResticRepositoryPassword = password;

            _credentialManager.Save(credentials);
        }

        // Un fallo del registro nunca debe interrumpir la configuración.
        private void TryLog(Action<LogManager> write)
        {
            try
            {
                write(_logManager);
            }
            catch
            {
                // Se ignora deliberadamente.
            }
        }
    }
}
