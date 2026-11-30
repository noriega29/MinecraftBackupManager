using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Restic.Models;
using MinecraftBackupManager.UI;

namespace MinecraftBackupManager.Tests.UI
{
    [TestClass]
    public sealed class BackupReportFormatterTests
    {
        // ============================================================
        // LÍNEAS SEGÚN EL RESULTADO
        // ============================================================

        [TestMethod]
        public void Format_WhenCompleted_ShouldShowMessageAndDetails()
        {
            var result = CreateResult(dataAdded: 1536, seconds: 8);
            BackupReport report = CreateReport(BackupStatus.Completed, result);

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.AreEqual(
                new[]
                {
                    "Mensaje",
                    "",
                    "Archivos: 12 nuevos, 3 modificados, 1480 sin cambios",
                    "Datos añadidos: 1,5 KB",
                    "Duración: 8 s"
                },
                lines.ToArray());
        }

        [TestMethod]
        public void Format_WhenCompletedWithWarnings_ShouldShowDetailsAndPointToTheLog()
        {
            BackupReport report = CreateReport(BackupStatus.CompletedWithWarnings, CreateResult());

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.Contains(lines.ToArray(), "Duración: 1 s");
            Assert.AreEqual("Revisa backup.log.", lines[^1]);
        }

        [TestMethod]
        public void Format_WhenFailed_ShouldShowMessageAndPointToTheLog()
        {
            BackupReport report = CreateReport(BackupStatus.Failed);

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.AreEqual(
                new[] { "Mensaje", "", "Revisa backup.log." },
                lines.ToArray());
        }

        [TestMethod]
        [DataRow(BackupStatus.AlreadyRunning)]
        [DataRow(BackupStatus.Skipped)]
        public void Format_WhenNothingWasDone_ShouldShowOnlyTheMessage(BackupStatus status)
        {
            BackupReport report = CreateReport(status);

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.AreEqual(new[] { "Mensaje" }, lines.ToArray());
        }

        // ============================================================
        // TAMAÑO Y DURACIÓN
        // ============================================================

        [TestMethod]
        [DataRow(0L, "0 B")]
        [DataRow(512L, "512 B")]
        [DataRow(1024L, "1 KB")]
        [DataRow(1536L, "1,5 KB")]
        [DataRow(25794970L, "24,6 MB")]
        [DataRow(1073741824L, "1 GB")]
        public void Format_ShouldShowTheSizeInAReadableUnit(long bytes, string expected)
        {
            BackupReport report = CreateReport(BackupStatus.Completed, CreateResult(dataAdded: bytes));

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.Contains(lines.ToArray(), $"Datos añadidos: {expected}");
        }

        [TestMethod]
        [DataRow(0.4, "menos de 1 s")]
        [DataRow(8.7, "8 s")]
        [DataRow(60.0, "1 min 0 s")]
        [DataRow(65.0, "1 min 5 s")]
        [DataRow(3725.0, "1 h 2 min 5 s")]
        public void Format_ShouldShowAReadableDuration(double seconds, string expected)
        {
            BackupReport report = CreateReport(BackupStatus.Completed, CreateResult(seconds: seconds));

            IReadOnlyList<string> lines = BackupReportFormatter.Format(report);

            CollectionAssert.Contains(lines.ToArray(), $"Duración: {expected}");
        }

        // ============================================================
        // VALIDACIÓN
        // ============================================================

        [TestMethod]
        public void Format_WithNullReport_ShouldThrowArgumentNullException()
        {
            TestAssert.Throws<ArgumentNullException>(() => BackupReportFormatter.Format(null!));
        }

        // ============================================================
        // AYUDANTES
        // ============================================================

        private static BackupReport CreateReport(BackupStatus status, ResticBackupResult? result = null)
        {
            return new BackupReport(status, "Mensaje", result, ResticBackupKind.Manual, AutosaveRestored: true);
        }

        private static ResticBackupResult CreateResult(long dataAdded = 100, double seconds = 1)
        {
            return new ResticBackupResult(
                SnapshotId: new string('a', 64),
                IsIncomplete: false,
                FilesNew: 12,
                FilesChanged: 3,
                FilesUnmodified: 1480,
                DataAdded: dataAdded,
                Duration: TimeSpan.FromSeconds(seconds),
                Warnings: Array.Empty<ResticBackupWarning>());
        }
    }
}
