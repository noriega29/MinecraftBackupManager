using System.Globalization;
using MinecraftBackupManager.Backup.Models;
using MinecraftBackupManager.Restic.Models;

namespace MinecraftBackupManager.UI
{
    /// <summary>
    /// Convierte el informe de un respaldo en las líneas que se muestran en la consola.
    /// </summary>
    internal static class BackupReportFormatter
    {
        // Coma decimal, sin depender del idioma de Windows.
        private static readonly NumberFormatInfo SizeFormat = new() { NumberDecimalSeparator = "," };

        public static IReadOnlyList<string> Format(BackupReport report)
        {
            ArgumentNullException.ThrowIfNull(report);

            var lines = new List<string> { report.Message };

            ResticBackupResult? result = report.ResticResult;

            // Solo hay datos si se llegó a crear la copia.
            if (result is not null)
            {
                lines.Add(string.Empty);
                lines.Add($"Archivos: {result.FilesNew} nuevos, {result.FilesChanged} modificados, {result.FilesUnmodified} sin cambios");
                lines.Add($"Datos añadidos: {FormatSize(result.DataAdded)}");
                lines.Add($"Duración: {FormatDuration(result.Duration)}");
            }

            if (report.Status is BackupStatus.Failed or BackupStatus.CompletedWithWarnings)
            {
                lines.Add(string.Empty);
                lines.Add("Revisa backup.log.");
            }

            return lines;
        }

        // Pasa los bytes a la unidad más cómoda de leer: 1536 se muestra como "1,5 KB".
        private static string FormatSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };

            double size = bytes;
            int unit = 0;

            while (size >= 1024 && unit < units.Length - 1)
            {
                size /= 1024;
                unit++;
            }

            // "0.#" muestra un decimal solo cuando hace falta.
            return $"{size.ToString("0.#", SizeFormat)} {units[unit]}";
        }

        private static string FormatDuration(TimeSpan duration)
        {
            if (duration < TimeSpan.FromSeconds(1))
            {
                return "menos de 1 s";
            }

            int hours = (int)duration.TotalHours;

            if (hours > 0)
            {
                return $"{hours} h {duration.Minutes} min {duration.Seconds} s";
            }

            if (duration.Minutes > 0)
            {
                return $"{duration.Minutes} min {duration.Seconds} s";
            }

            return $"{duration.Seconds} s";
        }
    }
}
