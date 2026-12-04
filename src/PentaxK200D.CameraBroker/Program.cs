using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using PentaxK200D.Camera.Broker;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;

namespace PentaxK200D.CameraBroker;

/// <summary>
/// Audit F-07 / roadmap C2: the elevated camera helper. Started by the (non-elevated) app as
/// <c>PentaxK200D.CameraBroker.exe --pipe &lt;name&gt; --parent &lt;pid&gt; --user &lt;SID&gt;</c>
/// (<see cref="BrokerLaunchArguments"/>); serves exactly one connection from that parent process over a named pipe and
/// forwards each call to <see cref="PentaxPslrCameraService"/>, which owns the SCSI pass-through. It exits when the app
/// closes the pipe or the parent process ends - and always disposes the camera service first, which closes the camera
/// connection (audit P0-1).
/// <para>
/// Who may talk to it: the pipe's ACL grants only the APP's user named by <c>--user</c> (and SYSTEM) and denies network
/// logons. That is not necessarily the user this helper runs as: on a standard account UAC asks for an administrator's
/// credentials and the helper runs as that administrator, whose SID is deliberately not on the pipe (release audit
/// 27.11.2026 B1). When the parent's token can be read (TOKEN_QUERY only), its user must equal <c>--user</c>, else the
/// helper does not start; an unreadable token is logged and leaves the next check. That parent-token check is not yet
/// tried on a real standard account. The first connection must come from the parent process id given on the command
/// line, anything else is dropped and the helper exits.
/// </para>
/// <para>
/// The helper's crash log stays in its OWN %AppData% (the elevating account's): writing as administrator into a folder the
/// app's standard user controls would let a junction turn that write into an arbitrary file write (B1 review).
/// </para>
/// </summary>
internal static class Program
{
    private static readonly TimeSpan ConnectWindow = TimeSpan.FromSeconds(60);

    private static async Task<int> Main(string[] args)
    {
        if (BrokerLaunchArguments.Parse(args, out var argumentError) is not { } launch)
        {
            WriteCrashLog(argumentError ?? "the camera helper's arguments are not usable.");
            return 2;
        }

        var pipeName = launch.PipeName;
        var parentId = launch.ParentId;
        Process parent;
        try
        {
            parent = Process.GetProcessById(parentId);
        }
        catch (ArgumentException)
        {
            return 3;
        }

        var parentUserSid = ReadParentUserSid(parentId);
        if (parentUserSid is null)
        {
            WriteCrashLog("could not read the parent process's token user; only the parent-pid check of the client applies.");
        }

        if (BrokerLaunchArguments.CheckParentUser(launch.UserSid, parentUserSid) is { } parentRefusal)
        {
            WriteCrashLog(parentRefusal);
            return 5;
        }

        using var stop = new CancellationTokenSource();
        _ = parent.WaitForExitAsync(stop.Token).ContinueWith(
            _ =>
            {
                // Review 20 Nov 2026: Main may already have returned and disposed `stop` when the parent exits.
                try
                {
                    stop.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            },
            TaskScheduler.Default);

        try
        {
            await using var pipe = CreatePipe(pipeName, launch.UserSid);
            using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                connectTimeout.CancelAfter(ConnectWindow);
                await pipe.WaitForConnectionAsync(connectTimeout.Token).ConfigureAwait(false);
            }

            if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientId) || clientId != (uint)parentId)
            {
                return 4;
            }

            var options = new BrokerOptions();
            using var service = new PentaxPslrCameraService(options) { RefuseLinksInOutputPath = true };
            await CameraBrokerServer.RunAsync(pipe, service, options.Apply, stop.Token, folder => ValidateOutputDirectory(pipe, folder))
                .ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex.ToString());
            return 1;
        }
    }

    /// <summary>Release audit 27.11.2026 B1: the parent process's token user, read with TOKEN_QUERY only (no other token
    /// right, no SeDebugPrivilege); null when Windows does not give it (the parent-pid check of the client still applies).
    /// Not yet tried on a real standard account.</summary>
    private static string? ReadParentUserSid(int parentId)
    {
        using var process = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, (uint)parentId);
        if (process.IsInvalid || !NativeMethods.OpenProcessToken(process, NativeMethods.TokenQuery, out var token))
        {
            return null;
        }

        var buffer = IntPtr.Zero;
        try
        {
            NativeMethods.GetTokenInformation(token, NativeMethods.TokenUserClass, IntPtr.Zero, 0, out var length);
            if (length <= 0)
            {
                return null;
            }

            buffer = Marshal.AllocHGlobal(length);
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenUserClass, buffer, length, out _))
            {
                return null;
            }

            // TOKEN_USER starts with SID_AND_ATTRIBUTES, whose first field is the SID pointer.
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
        }
        catch (ArgumentException)
        {
            return null;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            NativeMethods.CloseHandle(token);
        }
    }

    /// <summary>The pipe: one instance, the app's user (<c>--user</c>) and SYSTEM only, network logons denied
    /// (<see cref="BrokerLaunchArguments.PipeSddl"/>). No explicit integrity label: a pipe without one counts as medium
    /// integrity, so the non-elevated app may open it as the DACL allows (setting a label needs a privilege the helper
    /// does not hold - checked 18.11.2026).</summary>
    private static NamedPipeServerStream CreatePipe(string pipeName, string appUserSid)
    {
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm(BrokerLaunchArguments.PipeSddl(appUserSid));
        return NamedPipeServerStreamAcl.Create(
            pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, security);
    }

    /// <summary>18 Nov 2026 audit, section 7: the elevated helper writes only where the connected user could write. The
    /// static rules (no system folders, no links) come first; then the folder is created and a probe file written and
    /// deleted <em>as the user</em> (the pipe client's token), so a folder the user may not write to is refused.</summary>
    private static string? ValidateOutputDirectory(NamedPipeServerStream pipe, string folder)
    {
        if (BrokerOutputPolicy.Check(folder) is { } refusal)
        {
            return refusal;
        }

        string? probeError = null;
        try
        {
            pipe.RunAsClient(() =>
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var probe = Path.Combine(folder, $".k200d-write-probe-{Guid.NewGuid():N}");
                    File.WriteAllBytes(probe, []);
                    File.Delete(probe);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    probeError = $"you cannot write to '{folder}' ({ex.Message})";
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            probeError = $"the write check as the current user failed ({ex.Message})";
        }

        // The probe may have created the folder; re-check that no link appeared on the way meanwhile, and that the helper
        // itself sees it (a mapped drive exists only for the user's token - review 20 Nov 2026).
        return probeError ?? BrokerOutputPolicy.Check(folder) ?? BrokerOutputPolicy.CheckVisibleToHelper(folder);
    }

    private static void WriteCrashLog(string text)
    {
        try
        {
            // The helper's own (elevating account's) %AppData% only - never a folder the app's standard user controls.
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PentaxK200D", "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "camera-helper-crash.log"), $"{DateTimeOffset.Now:O} {text}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Nothing else to report to.
        }
    }

    /// <summary>The app's connection options (timeout), as last sent with a request.</summary>
    private sealed class BrokerOptions : ICameraConnectionOptionsProvider
    {
        private volatile CameraConnectionOptions _current = new();

        public CameraConnectionOptions GetCurrent() => _current;

        public void Apply(CameraConnectionOptions options) => _current = options;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);

        public const uint ProcessQueryLimitedInformation = 0x1000;
        public const uint TokenQuery = 0x0008;

        /// <summary>TOKEN_INFORMATION_CLASS.TokenUser.</summary>
        public const int TokenUserClass = 1;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint desiredAccess, out IntPtr token);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(IntPtr token, int informationClass, IntPtr information, int length, out int returnLength);
    }
}
