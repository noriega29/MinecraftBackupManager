using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Restic.Models;
using MinecraftBackupManager.Tests.Backup;
using MinecraftBackupManager.UI;

namespace MinecraftBackupManager.Tests.UI
{
    [TestClass]
    public sealed class BackupNoticesTests
    {
        // El reloj falso marca las 10:00 y usa UTC como zona local.
        private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

        // ============================================================
        // TEXTO DE LOS AVISOS
        // ============================================================

        [TestMethod]
        [DataRow(BackupStatus.Completed, "completado.")]
        [DataRow(BackupStatus.CompletedWithWarnings, "completado con advertencias. Revisa backup.log.")]
        [DataRow(BackupStatus.Failed, "falló. Revisa backup.log.")]
        [DataRow(BackupStatus.Skipped, "omitido: el servidor está apagado.")]
        [DataRow(BackupStatus.AlreadyRunning, "omitido: ya había otro respaldo en curso.")]
        public void AddReport_ShouldDescribeEachStatus(BackupStatus status, string expected)
        {
            var notices = new BackupNotices(_clock);

            notices.AddReport(CreateReport(status));

            CollectionAssert.AreEqual(
                new[] { $"[10:00] Respaldo automático (hourly): {expected}" },
                notices.GetAll().ToArray());
        }

        [TestMethod]
        public void AddReport_WhenAutosaveWasNotRestored_ShouldAskForSaveOn()
        {
            var notices = new BackupNotices(_clock);

            notices.AddReport(CreateReport(BackupStatus.Failed, autosaveRestored: false));

            StringAssert.Contains(notices.GetAll()[0], "Ejecuta 'save-on'");
        }

        [TestMethod]
        public void AddProblem_ShouldAddTheTimeToTheMessage()
        {
            var notices = new BackupNotices(_clock);

            notices.AddProblem("Respaldo automático omitido.");

            CollectionAssert.AreEqual(
                new[] { "[10:00] Respaldo automático omitido." },
                notices.GetAll().ToArray());
        }

        [TestMethod]
        public void AddProblem_ShouldUseTheLocalTime()
        {
            _clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test UTC-5", TimeSpan.FromHours(-5), "Test", "Test"));

            var notices = new BackupNotices(_clock);

            notices.AddProblem("Aviso");

            // Las 10:00 UTC son las 05:00 en esa zona.
            Assert.AreEqual("[05:00] Aviso", notices.GetAll()[0]);
        }

        // ============================================================
        // LISTA DE AVISOS
        // ============================================================

        [TestMethod]
        public void GetAll_WithoutNotices_ShouldBeEmpty()
        {
            var notices = new BackupNotices(_clock);

            Assert.IsEmpty(notices.GetAll());
        }

        [TestMethod]
        public void Add_MoreThanTheMaximum_ShouldKeepTheMostRecent()
        {
            var notices = new BackupNotices(_clock);

            for (int number = 1; number <= 7; number++)
            {
                notices.AddProblem($"Aviso {number}");
            }

            IReadOnlyList<string> result = notices.GetAll();

            Assert.HasCount(BackupNotices.MaximumNotices, result);
            Assert.AreEqual("[10:00] Aviso 3", result[0]);
            Assert.AreEqual("[10:00] Aviso 7", result[^1]);
        }

        [TestMethod]
        public void GetAll_ShouldReturnACopy()
        {
            var notices = new BackupNotices(_clock);

            notices.AddProblem("Primero");

            IReadOnlyList<string> before = notices.GetAll();

            notices.AddProblem("Segundo");

            Assert.HasCount(1, before);
            Assert.HasCount(2, notices.GetAll());
        }

        // ============================================================
        // VALIDACIÓN
        // ============================================================

        [TestMethod]
        public void Add_WithInvalidValues_ShouldThrow()
        {
            var notices = new BackupNotices(_clock);

            TestAssert.Throws<ArgumentNullException>(() => notices.AddReport(null!));
            TestAssert.Throws<ArgumentException>(() => notices.AddProblem("   "));
        }

        // ============================================================
        // AYUDANTES
        // ============================================================

        private static BackupReport CreateReport(BackupStatus status, bool autosaveRestored = true)
        {
            return new BackupReport(status, "Mensaje", null, ResticBackupKind.Hourly, autosaveRestored);
        }
    }
}
