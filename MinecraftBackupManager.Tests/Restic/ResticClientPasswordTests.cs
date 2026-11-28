using MinecraftBackupManager.Configuration.Models;
using MinecraftBackupManager.Infrastructure;
using MinecraftBackupManager.Logging;
using MinecraftBackupManager.Restic;
using MinecraftBackupManager.Restic.Models;
using MinecraftBackupManager.Security;
using MinecraftBackupManager.Security.Models;

namespace MinecraftBackupManager.Tests.Restic
{
    [TestClass]
    public sealed class ResticClientPasswordTests
    {
        private const string CorrectPassword = "correct-password";

        private string _root = string.Empty;
        private ApplicationPaths _paths = null!;
        private CredentialManager _credentials = null!;

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "MinecraftBackupManagerTests",
                Guid.NewGuid().ToString("N"));

            _paths = new ApplicationPaths(Path.Combine(_root, "Data"));
            _credentials = new CredentialManager(_paths);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        [TestMethod]
        public async Task GetRepositoryStateWithPasswordAsync_WithoutRepositoryOrCredentials_ShouldReturnNotInitialized()
        {
            ResticRepositoryState state = await CreateClient().GetRepositoryStateWithPasswordAsync(CorrectPassword);

            Assert.AreEqual(ResticRepositoryState.NotInitialized, state);
            Assert.IsFalse(_credentials.Exists());
        }

        [TestMethod]
        public async Task GetRepositoryStateWithPasswordAsync_ShouldUseTheGivenPasswordAndNotSaveIt()
        {
            ResticClient client = CreateClient();

            SaveRepositoryPassword(CorrectPassword);
            await client.InitializeRepositoryAsync();

            // La contraseña guardada pasa a ser incorrecta.
            SaveRepositoryPassword("old-password");

            Assert.AreEqual(
                ResticRepositoryState.Ready,
                await client.GetRepositoryStateWithPasswordAsync(CorrectPassword));

            Assert.AreEqual(ResticRepositoryState.WrongPassword, await client.GetRepositoryStateAsync());
            Assert.AreEqual("old-password", _credentials.Load()!.ResticRepositoryPassword);
        }

        [TestMethod]
        public async Task GetRepositoryStateWithPasswordAsync_WithWrongPassword_ShouldReturnWrongPassword()
        {
            ResticClient client = CreateClient();

            SaveRepositoryPassword(CorrectPassword);
            await client.InitializeRepositoryAsync();

            Assert.AreEqual(
                ResticRepositoryState.WrongPassword,
                await client.GetRepositoryStateWithPasswordAsync("other-password"));

            Assert.AreEqual(ResticRepositoryState.Ready, await client.GetRepositoryStateAsync());
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        public async Task GetRepositoryStateWithPasswordAsync_WithEmptyPassword_ShouldThrowArgumentException(string? password)
        {
            await TestAssert.ThrowsAsync<ArgumentException>(
                () => CreateClient().GetRepositoryStateWithPasswordAsync(password!));
        }

        private ResticClient CreateClient()
        {
            var config = new ResticConfig { RepositoryPath = Path.Combine(_root, "Repository") };

            return new ResticClient(
                config,
                _credentials,
                new ResticExecutableLocator(),
                new ResticProcessRunner(),
                new LogManager(_paths));
        }

        private void SaveRepositoryPassword(string password)
        {
            _credentials.Save(new CredentialsData
            {
                RconPassword = "rcon",
                ResticRepositoryPassword = password
            });
        }
    }
}
