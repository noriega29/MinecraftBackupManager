namespace MinecraftBackupManager.UI;

public sealed class ConsoleUI
{
    private const string Separator = "========================================";

    public void Clear()
    {
        Console.Clear();
    }

    public void ShowHeader(string title)
    {
        Console.WriteLine(Separator);
        Console.WriteLine($"       {title} ");
        Console.WriteLine(Separator);
        Console.WriteLine();
    }

    public void WriteLine(string message = "")
    {
        Console.WriteLine(message);
    }

    public string ReadInput(string prompt)
    {
        Console.Write(prompt);
        return ReadLine().Trim();
    }

    // El texto de "label" va sin dos puntos: se añaden después del valor por defecto.
    public string ReadWithDefault(string label, string defaultValue)
    {
        string input = ReadInput($"{label} [{defaultValue}]: ");

        return input.Length == 0 ? defaultValue : input;
    }

    public string ReadPath(string prompt)
    {
        return ConsoleInput.CleanPath(ReadInput(prompt));
    }

    // No recorta espacios: pueden formar parte de la contraseña.
    public string ReadPassword(string prompt)
    {
        Console.Write(prompt);

        // Con la entrada redirigida no se puede leer tecla a tecla.
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        string password = ConsoleInput.ReadMasked(() => Console.ReadKey(intercept: true), Console.Write);

        Console.WriteLine();

        return password;
    }

    // Cualquier respuesta distinta de "s" cuenta como "no".
    public bool Confirm(string question)
    {
        return ReadInput($"{question} (s/n): ").Equals("s", StringComparison.OrdinalIgnoreCase);
    }

    public void Pause()
    {
        Console.WriteLine();
        Console.WriteLine("Presiona ENTER para continuar...");
        ReadLine();
    }

    // Descarta las teclas pulsadas mientras la aplicación estaba ocupada.
    public void DiscardPendingInput()
    {
        if (Console.IsInputRedirected)
        {
            return;
        }

        while (Console.KeyAvailable)
        {
            Console.ReadKey(intercept: true);
        }
    }

    private static string ReadLine()
    {
        return ConsoleInput.ReadLine(Console.ReadLine, Console.IsInputRedirected);
    }
}
