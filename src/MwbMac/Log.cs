namespace MwbMac;

internal static class Log
{
    private static readonly object Gate = new();

    public static bool Verbose { get; set; }

    public static void Debug(string message)
    {
        if (Verbose)
        {
            Write("DBG", message);
        }
    }

    public static void Info(string message) => Write("INF", message);

    public static void Warn(string message) => Write("WRN", message);

    public static void Error(string message) => Write("ERR", message);

    public static void Error(string message, Exception e) =>
        Write("ERR", Verbose ? $"{message}: {e}" : $"{message}: {e.GetType().Name}: {e.Message}");

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {level} {message}");
        }
    }
}
