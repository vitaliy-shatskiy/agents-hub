using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using AgentsHub.Atlas.Probe;
using AgentsHub.Contracts.Windows;

namespace AgentsHub.Cli.Machine;

/// <summary>
///     The deployment probe on this PC: read-only queries only, nothing written, no service started or stopped; a read
///     that fails answers null ("not observed"). It lives in the CLI because a hub module starts no process and reads no
///     machine (<c>SourceScanTests</c>).
/// </summary>
/// <param name="translate">Test seam: names a SID instead of this PC's account lookup.</param>
/// <param name="startSc">Test seam: starts the process of an <c>sc.exe</c> query instead of <see cref="Process.Start(ProcessStartInfo)" />.</param>
/// <param name="scLimit">Test seam: how long an <c>sc.exe</c> query may take instead of 3 s.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsDeployMachine(
    Func<SecurityIdentifier, string>? translate = null,
    Func<ProcessStartInfo, Process?>? startSc = null,
    TimeSpan? scLimit = null) : IDeployMachine
{
    private static readonly TimeSpan ScLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     This PC's own account domain (<see cref="LocalUsers.MachineDomain" />); null when it cannot be read - then no SID
    ///     of an account domain is named.
    /// </summary>
    public static SecurityIdentifier? MachineDomain => LocalUsers.MachineDomain;

    public string Name => Environment.MachineName;

    public string Expand(string path)
    {
        return Environment.ExpandEnvironmentVariables(path);
    }

    public async Task<ProbedService?> ServiceAsync(string name, CancellationToken ct)
    {
        try
        {
            var key = ServiceKey.Read(name);
            if (key is null)
                return null;
            var start = key.Start is { } s
                ? s switch
                {
                    2 => "auto",
                    3 => "demand",
                    4 => "disabled",
                    _ => s.ToString(CultureInfo.InvariantCulture)
                }
                : null;
            var state = await ScAsync("query", name, ct).ConfigureAwait(false) is { } q && Regex.Match(q, @"STATE\s*:\s*\d+\s+(?<state>\w+)", RegexOptions.None,
                Regex.InfiniteMatchTimeout) is { Success: true } m
                ? m.Groups["state"].Value
                : null;
            return new ProbedService(key.DisplayName, start, key.DelayedAutostart, key.ObjectName, key.ImagePath, state,
                [.. key.Environment]);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Trace.TraceWarning($"deploy probe: the registry key of service {name} could not be read: {ex.Message}");
            return null;
        }
    }

    public Task<string?> FailureAsync(string name, CancellationToken ct)
    {
        return ScAsync("qfailure", name, ct);
    }

    public ProbedPath? Path(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists)
                return File.Exists(path) ? new ProbedPath(true) : new ProbedPath(false);
            var acl = info.GetAccessControl();
            // SIDs are named only when this PC names them by itself: no domain controller is asked
            var domain = MachineDomain;
            var ownerSid = acl.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .ToList();
            var owner = ownerSid is null ? null : IdentityName(ownerSid, domain, translate);
            var access = rules.Select(r =>
                    $"{IdentityName((SecurityIdentifier)r.IdentityReference, domain, translate)}|{r.FileSystemRights}|{r.AccessControlType}")
                .ToList();
            return new ProbedPath(true, owner, acl.AreAccessRulesProtected, access, UnnamedOf(rules, ownerSid, domain));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or IdentityNotMappedException
                                       or PrivilegeNotHeldException)
        {
            Trace.TraceWarning($"deploy probe: {path} could not be read: {ex.Message}");
            return new ProbedPath(null); // could not be read: never "missing"
        }
    }

    public bool? Pipe(string name)
    {
        try
        {
            return PipeNamespace.Exists(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"deploy probe: the pipe namespace could not be read: {ex.Message}");
            return null;
        }
    }

    public ProbedAccount? Account(string name)
    {
        try
        {
            _ = new NTAccount(name); // refuses an empty name before anything is looked up
            // the scope before any lookup: a name of another domain would be asked of a domain controller, so nothing is said of it
            var names = LocalNames(name);
            if (names.Count == 0)
                return new ProbedAccount(name, null, null, false);
            if (!names.Any(Known))
                return null;
            var (enabled, description) = LocalUser(name);
            return new ProbedAccount(name, enabled, description);
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException)
        {
            // the lookup itself failed (no domain controller, a Win32 error): nothing is said of the account
            Trace.TraceWarning($"deploy probe: account {name} could not be looked up: {ex.Message}");
            return new ProbedAccount(name, null, null, false);
        }
    }

    public IReadOnlyList<string>? Versions(string directory)
    {
        try
        {
            return Directory.Exists(directory)
                ?
                [
                    .. Directory.GetDirectories(directory).Select(d => System.IO.Path.GetFileName(d))
                        .Order(StringComparer.Ordinal)
                ]
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"deploy probe: {directory} could not be listed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Which ACL entries stay SIDs: with the machine's own domain unknown, any account SID may be a local account's;
    ///     otherwise an entry this PC does not name is another domain's.
    /// </summary>
    private static UnnamedEntries UnnamedOf(List<FileSystemAccessRule> rules, SecurityIdentifier? ownerSid,
        SecurityIdentifier? domain)
    {
        var sids = rules.Select(r => (SecurityIdentifier)r.IdentityReference).ToList();
        if (domain is null && sids.Append(ownerSid).Any(s => s?.AccountDomainSid is not null))
            return UnnamedEntries.AnyAccount;
        return sids.Any(s => !IsLocalSid(s, domain)) ? UnnamedEntries.OtherDomain : UnnamedEntries.None;
    }

    /// <summary>
    ///     Whether this PC names <paramref name="sid" /> without asking a directory: a SID of no account domain, or one of
    ///     <paramref name="machineDomain" />.
    /// </summary>
    public static bool IsLocalSid(SecurityIdentifier sid, SecurityIdentifier? machineDomain)
    {
        ArgumentNullException.ThrowIfNull(sid);
        if (sid.AccountDomainSid is { } domain)
            return machineDomain is not null && domain == machineDomain;
        return sid.Value.StartsWith("S-1-5-", StringComparison.Ordinal) || sid.Value.StartsWith("S-1-1-",
                                                                            StringComparison.Ordinal)
                                                                        || sid.Value.StartsWith("S-1-2-",
                                                                            StringComparison.Ordinal) ||
                                                                        sid.Value.StartsWith("S-1-3-",
                                                                            StringComparison.Ordinal)
                                                                        || sid.Value.StartsWith("S-1-15-",
                                                                            StringComparison.Ordinal);
    }

    /// <summary>
    ///     The name of a local SID (<see cref="IsLocalSid" />); any other SID, or one that does not map, as the SID itself.
    ///     <paramref name="translate" /> replaces the system lookup in tests.
    /// </summary>
    public static string IdentityName(SecurityIdentifier sid, SecurityIdentifier? machineDomain,
        Func<SecurityIdentifier, string>? translate = null)
    {
        ArgumentNullException.ThrowIfNull(sid);
        if (!IsLocalSid(sid, machineDomain))
            return sid.Value;
        try
        {
            return (translate ?? Translated)(sid);
        }
        catch (IdentityNotMappedException)
        {
            return sid.Value; // a deleted account, or a capability SID with no name
        }
    }

    /// <summary>
    ///     The one lookup of a SID's name; reached only through <see cref="IdentityName" />'s local check (
    ///     <c>SourceScanTests</c>).
    /// </summary>
    private static string Translated(SecurityIdentifier sid)
    {
        return sid.Translate(typeof(NTAccount)).Value;
    }

    /// <summary>
    ///     The qualified names an account is looked up by, each resolved by this PC with no domain controller asked. Empty:
    ///     the name is another domain's (a foreign scope or <c>user@domain</c>) and is not looked up.
    /// </summary>
    public static IReadOnlyList<string> LocalNames(string name)
    {
        if (AccountScope.IsForeign(name, Environment.MachineName))
            return [];
        var slash = name.LastIndexOf('\\', StringComparison.Ordinal);
        var (scope, rest) = slash < 0 ? (".", name) : (name[..slash], name[(slash + 1)..]);
        if (!string.Equals(scope, ".", StringComparison.Ordinal)
            && !string.Equals(scope, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return [name]; // a local authority's
        return
        [
            $@"{Environment.MachineName}\{rest}",
            .. slash < 0 ? AccountScope.LocalAuthorities.Select(a => $@"{a}\{rest}") : []
        ];
    }

    private static bool Known(string qualified)
    {
        try
        {
            _ = new NTAccount(qualified).Translate(typeof(SecurityIdentifier));
            return true;
        }
        catch (IdentityNotMappedException)
        {
            return false;
        }
    }

    /// <summary>
    ///     A local user's enabled flag and description (<c>NetUserGetInfo</c>); both null when the name is no local user or
    ///     the read is refused.
    /// </summary>
    private static (bool? Enabled, string? Description) LocalUser(string name)
    {
        var slash = name.LastIndexOf('\\', StringComparison.Ordinal);
        var scope = slash < 0 ? "." : name[..slash];
        if (!string.Equals(scope, ".", StringComparison.Ordinal)
            && !string.Equals(scope, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return (null, null);
        return LocalUsers.Info(name[(slash + 1)..]) is { } info ? (info.Enabled, info.Description) : (null, null);
    }

    /// <summary>A read-only <c>sc.exe</c> query (<c>query</c>, <c>qfailure</c>), windowless, at most 3 s; null when it fails.</summary>
    private async Task<string?> ScAsync(string verb, string name, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "sc.exe"))
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(verb);
        psi.ArgumentList.Add(name);
        try
        {
            using var p = startSc is null ? Process.Start(psi) : startSc(psi);
            if (p is null)
                return null;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(scLimit ?? ScLimit);
            try
            {
                var read = p.StandardOutput.ReadToEndAsync(limit.Token);
                await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                var text = await read.ConfigureAwait(false);
                return p.ExitCode == 0 ? text : null;
            }
            catch (OperationCanceledException)
            {
                // no sc.exe is left hanging, whether the caller cancelled or ScLimit passed
                p.Kill();
                if (ct.IsCancellationRequested)
                    throw;
                return null; // no answer within ScLimit: not observed
            }
        }
        catch (Win32Exception ex)
        {
            Trace.TraceWarning($"deploy probe: sc.exe {verb} could not be started: {ex.Message}");
            return null;
        }
    }
}
