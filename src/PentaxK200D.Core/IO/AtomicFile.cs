namespace PentaxK200D.Core.IO;

/// <summary>The last step of an atomic save (write <c>.part</c>, move it over the file).</summary>
public static class AtomicFile
{
    private const int Attempts = 10;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(25);

    /// <summary>
    /// Moves <paramref name="source"/> over <paramref name="target"/>. Windows refuses that while anything has the target
    /// open - another reader of the same cache (the MCP server, an antivirus) for a few milliseconds - so it is tried again for
    /// about a quarter of a second before the failure is thrown, as <see cref="File.Move(string, string, bool)"/> would.
    /// </summary>
    public static void MoveOver(string source, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts && File.Exists(source))
            {
                Thread.Sleep(Pause);
            }
        }
    }
}
