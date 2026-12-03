using System.Globalization;
using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Restic;

namespace MinecraftBackupManager.UI
{
    /// <summary>
    /// Guarda los avisos más recientes de los respaldos automáticos.
    /// Los avisos llegan desde el hilo del planificador y se leen desde el menú.
    /// </summary>
    internal sealed class BackupNotices
    {
        public const int MaximumNotices = 5;

        private readonly TimeProvider _timeProvider;
        private readonly Queue<string> _notices = new();
        private readonly object _lock = new();

        public BackupNotices(TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public void AddReport(BackupReport report)
        {
            ArgumentNullException.ThrowIfNull(report);

            Add(Describe(report));
        }

        public void AddProblem(string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);

            Add(message);
        }

        /// <summary>Devuelve una copia de los avisos, del más antiguo al más reciente.</summary>
        public IReadOnlyList<string> GetAll()
        {
            lock (_lock)
            {
                return _notices.ToArray();
            }
        }

        private void Add(string message)
        {
            string time = _timeProvider.GetLocalNow().ToString("HH:mm", CultureInfo.InvariantCulture);

            lock (_lock)
            {
                _notices.Enqueue($"[{time}] {message}");

                // Al pasar del máximo se descarta el más antiguo.
                if (_notices.Count > MaximumNotices)
                {
                    _notices.Dequeue();
                }
            }
        }

        private static string Describe(BackupReport report)
        {
            string result = report.Status switch
            {
                BackupStatus.Completed => "completado.",
                BackupStatus.CompletedWithWarnings => "completado con advertencias. Revisa backup.log.",
                BackupStatus.Failed => "falló. Revisa backup.log.",
                BackupStatus.Skipped => "omitido: el servidor está apagado.",
                BackupStatus.AlreadyRunning => "omitido: ya había otro respaldo en curso.",
                _ => "terminó con un estado desconocido."
            };

            string message = $"Respaldo automático ({report.Kind.ToTag()}): {result}";

            if (!report.AutosaveRestored)
            {
                message += " Ejecuta 'save-on' en el servidor.";
            }

            return message;
        }
    }
}
