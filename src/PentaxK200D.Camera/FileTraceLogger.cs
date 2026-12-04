using System.IO;
using System.Threading.Channels;
using Pentax.Pslr.Diagnostics;

namespace PentaxK200D.Camera.Services;

/// <summary>
/// File sink for <see cref="IPslrTracer"/> (audit P1-11): every CDB sent, SCSI status/sense word, and
/// high-level protocol step gets appended here, one file per app run under
/// <c>%AppData%\PentaxK200D\logs\</c>. For a reverse-engineered protocol this is the main diagnostic tool -
/// a bug report that says "it failed" is far less useful than one with the actual wire trace attached.
///
/// Writes happen on a background pump, not on the caller's thread (audit 15 Nov 2026 P-01): this used to be a
/// synchronous, AutoFlush'd write under a lock for every line - straight inside the 50ms status-poll loop,
/// which <see cref="IPslrTracer.Trace"/>'s own contract asks implementations not to do. <see cref="Trace"/>
/// now only stamps the time and enqueues; the pump writes whatever has queued up and flushes it to disk every
/// <see cref="FlushInterval"/>, and once more on <see cref="Dispose"/>. The tail still survives a crash, minus
/// at most the last flush interval's worth of lines.
/// </summary>
public sealed class FileTraceLogger : IPslrTracer, IDisposable
{
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DisposeDrainTimeout = TimeSpan.FromSeconds(2);

    private readonly Lock _io = new();
    private bool _closed;
    private readonly TimeSpan _disposeDrainTimeout;
    private readonly Task _pumpStartGate;
    private readonly StreamWriter? _writer;
    private readonly Channel<string>? _lines;
    private readonly Task? _pump;
    private int _disposed;

    public string? LogFilePath { get; }

    public FileTraceLogger()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PentaxK200D", "logs"))
    {
    }

    /// <param name="disposeDrainTimeout">How long <see cref="Dispose"/> waits for the pump (tests shorten it).</param>
    /// <param name="pumpStartGate">Test hook: the pump starts once this completes (a thread pool too busy to run it).</param>
    internal FileTraceLogger(string directory, TimeSpan? disposeDrainTimeout = null, Task? pumpStartGate = null)
    {
        _disposeDrainTimeout = disposeDrainTimeout ?? DisposeDrainTimeout;
        _pumpStartGate = pumpStartGate ?? Task.CompletedTask;
        try
        {
            Directory.CreateDirectory(directory);
            LogFilePath = Path.Combine(directory, $"pslr_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            _writer = new StreamWriter(LogFilePath, append: false);
        }
        catch (IOException)
        {
            // No writable log directory (e.g. a locked-down profile) - tracing becomes a no-op rather than
            // taking the app down over a diagnostics feature.
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = false });
        _pump = Task.Run(PumpAsync);
    }

    /// <summary>False when no log file could be opened - the protocol layer then skips building trace lines
    /// at all (P-01).</summary>
    public bool IsEnabled => _lines is not null && Volatile.Read(ref _disposed) == 0;

    public void Trace(string message)
    {
        // Timestamped here, on the caller's thread, so the file shows when the step happened - not when the
        // pump got round to writing it.
        _lines?.Writer.TryWrite($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
    }

    private async Task PumpAsync()
    {
        await _pumpStartGate.ConfigureAwait(false);
        var reader = _lines!.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            if (!DrainAndFlush())
            {
                return;
            }

            // Batch whatever arrives in the next interval into one write + flush.
            await Task.Delay(FlushInterval).ConfigureAwait(false);
        }

        DrainAndFlush();
    }

    /// <summary>Writes every queued line and flushes, under the I/O gate it shares with <see cref="Dispose"/>; false once
    /// Dispose has closed the file.</summary>
    private bool DrainAndFlush()
    {
        lock (_io)
        {
            if (_closed)
            {
                return false;
            }

            while (_lines!.Reader.TryRead(out var line))
            {
                Write(line);
            }

            Flush();
            return true;
        }
    }

    private void Write(string line)
    {
        try
        {
            _writer!.WriteLine(line);
        }
        catch (IOException)
        {
            // Disk full / file handle gone mid-run - diagnostics logging must never be the reason a camera
            // operation fails.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Flush()
    {
        try
        {
            _writer!.Flush();
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _lines?.Writer.TryComplete();
        try
        {
            _pump?.Wait(_disposeDrainTimeout);
        }
        catch (AggregateException)
        {
            // The pump swallows I/O errors itself; anything else here is not worth failing shutdown over.
        }

        // 22 Nov 2026: a pump that has not finished in time (a busy thread pool may not have run it at all) used to
        // lose every queued line. Whatever is still queued is written here, under the gate the pump uses, and the
        // pump stops once it sees the file closed.
        lock (_io)
        {
            if (_lines is not null)
            {
                DrainAndFlush();
            }

            _closed = true;
            _writer?.Dispose();
        }
    }
}
