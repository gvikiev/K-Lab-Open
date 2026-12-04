using System.Security.Principal;

namespace PentaxK200D.Camera.Broker;

/// <summary>
/// Audit F-07 / roadmap C2: the command line between the app and the elevated camera helper
/// (<c>--pipe &lt;name&gt; --parent &lt;pid&gt; --user &lt;SID&gt;</c>) and the pipe's security descriptor.
/// <para>
/// Release audit 27.11.2026 B1: the helper must admit the APP's user, not its own. On a standard Windows account UAC asks
/// for an administrator's credentials ("over the shoulder") and the helper then runs as THAT administrator; a pipe built
/// from the helper's own SID refused the app on every camera call. The app therefore passes its user's SID, the helper
/// checks it is a real account and builds the DACL from it. The parent-process check of the connecting client stays - it
/// is what keeps out another process of the same user.
/// </para>
/// </summary>
public static class BrokerLaunchArguments
{
    /// <summary>Every helper pipe name starts with this.</summary>
    public const string PipePrefix = "PentaxK200D.CameraBroker.";

    /// <summary>Entra ID (Azure AD) user SIDs: S-1-12-1-..., not in the S-1-5-21 account domain but real users.</summary>
    private const string EntraUserPrefix = "S-1-12-1-";

    /// <summary>The helper's command line.</summary>
    public static string Build(string pipeName, int parentId, string userSid) =>
        $"--pipe {pipeName} --parent {parentId} --user {userSid}";

    /// <summary>The helper's command line for a helper serving this process and its Windows user.</summary>
    public static string ForThisProcess(string pipeName)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User?.Value ?? throw new InvalidOperationException("The current Windows user has no SID.");
        return Build(pipeName, Environment.ProcessId, user);
    }

    /// <summary>Reads the helper's command line; null with <paramref name="error"/> set when it is not usable (the app and
    /// the helper ship together, so a missing <c>--user</c> is a broken installation, refused rather than guessed).</summary>
    public static BrokerLaunch? Parse(IReadOnlyList<string> args, out string? error)
    {
        string? pipeName = null;
        string? parent = null;
        string? user = null;
        for (var i = 0; i + 1 < args.Count; i += 2)
        {
            switch (args[i])
            {
                case "--pipe":
                    pipeName = args[i + 1];
                    break;
                case "--parent":
                    parent = args[i + 1];
                    break;
                case "--user":
                    user = args[i + 1];
                    break;
            }
        }

        if (pipeName is null || !pipeName.StartsWith(PipePrefix, StringComparison.Ordinal))
        {
            error = "the camera helper was started without a valid --pipe name.";
            return null;
        }

        if (!int.TryParse(parent, out var parentId) || parentId <= 0)
        {
            error = "the camera helper was started without a valid --parent process id.";
            return null;
        }

        if (user is null)
        {
            error = "the camera helper was started without --user <SID> (the app's Windows user); the app and the helper "
                    + "must come from the same installation.";
            return null;
        }

        if (!IsUserAccount(user))
        {
            error = $"the camera helper's --user '{ForLog(user)}' is not a Windows user account.";
            return null;
        }

        error = null;
        return new BrokerLaunch(pipeName, parentId, new SecurityIdentifier(user).Value);
    }

    /// <summary>The pipe's DACL: network logons denied first (ACEs are evaluated in order), then the app's user and SYSTEM.
    /// The helper's own (administrator) SID is deliberately not added.</summary>
    public static string PipeSddl(string userSid) => $"D:P(D;;GA;;;NU)(A;;GA;;;{userSid})(A;;GA;;;SY)";

    /// <summary>When the helper could read the parent process's token user, it must be the <c>--user</c> it was given;
    /// null means "start". An unreadable token (<paramref name="parentUserSid"/> null) leaves the parent-pid check.</summary>
    public static string? CheckParentUser(string expectedUserSid, string? parentUserSid) =>
        parentUserSid is null || string.Equals(parentUserSid, expectedUserSid, StringComparison.OrdinalIgnoreCase)
            ? null
            : "the process that started the camera helper runs as another Windows user than --user.";

    /// <summary>B1 review: a raw command-line value as it may appear in log text - control characters (CR/LF included)
    /// removed, so a forged argument cannot add or rewrite log lines.</summary>
    public static string ForLog(string raw) => string.Concat(raw.Where(c => !char.IsControl(c)));

    /// <summary>A SID in the account domain (S-1-5-21-...: local and domain accounts, Microsoft accounts) or Entra ID
    /// (S-1-12-1-...). This refuses well-known groups and principals such as BUILTIN\Administrators, Everyone, SYSTEM or
    /// INTERACTIVE, but NOT a domain or Entra group (e.g. Domain Users, ...-513): telling those apart needs an account
    /// lookup this check does not do. The parent-token check (<see cref="CheckParentUser"/>) and the parent-pid check of
    /// the client are what bind the pipe to the real app user.</summary>
    private static bool IsUserAccount(string value)
    {
        SecurityIdentifier sid;
        try
        {
            sid = new SecurityIdentifier(value);
        }
        catch (ArgumentException)
        {
            return false;
        }

        return sid.IsAccountSid() || sid.Value.StartsWith(EntraUserPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What the helper was started with.</summary>
public sealed record BrokerLaunch(string PipeName, int ParentId, string UserSid);
