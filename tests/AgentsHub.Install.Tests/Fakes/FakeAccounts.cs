using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>Accounts, rights and profiles in memory; a password is never stored or recorded.</summary>
internal sealed class FakeAccounts(CallLog log) : IAccounts
{
    public const string MachineDomain = "S-1-5-21-1000-2000-3000";

    private readonly Dictionary<string, LocalAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profiles by SID.</summary>
    private readonly Dictionary<string, (string Folder, bool HiveLoaded)> _profiles = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<string>> _rights = new(StringComparer.OrdinalIgnoreCase);
    private int _nextRid = 1100;

    public LocalAccount? Find(string name)
    {
        log.Read($"account find {name}");
        return _accounts.GetValueOrDefault(name);
    }

    public void Create(string name, string description, ReadOnlySpan<char> password)
    {
        log.Write($"account create {name}");
        if (_accounts.ContainsKey(name))
            throw new InvalidOperationException($"the account {name} already exists (2224)");
        var sid = string.Create(CultureInfo.InvariantCulture, $"{MachineDomain}-{_nextRid++}");
        _accounts[name] = new LocalAccount(name, sid, description, true, false);
    }

    public void ResetPassword(string name, ReadOnlySpan<char> password)
    {
        log.Write($"account reset-password {name}");
        Require(name);
    }

    public void Delete(string name)
    {
        log.Write($"account delete {name}");
        Require(name);
        _accounts.Remove(name);
    }

    public IReadOnlyList<string> Rights(string sid)
    {
        log.Read($"account rights {sid}");
        return _rights.TryGetValue(sid, out var rights) ? [.. rights] : [];
    }

    public void AddRight(string sid, string right)
    {
        log.Write($"account add-right {sid} {right}");
        if (!_rights.TryGetValue(sid, out var rights))
            _rights[sid] = rights = [];
        if (!rights.Contains(right, StringComparer.Ordinal))
            rights.Add(right);
    }

    public void RemoveAllRights(string sid)
    {
        log.Write($"account remove-rights {sid}");
        _rights.Remove(sid);
    }

    public ProfileRemoval DeleteProfile(string sid)
    {
        log.Write($"account delete-profile {sid}");
        if (!_profiles.TryGetValue(sid, out var profile))
            return ProfileRemoval.NotFound;
        if (profile.HiveLoaded)
            return ProfileRemoval.HiveLoaded;
        _profiles.Remove(sid);
        return ProfileRemoval.Removed;
    }

    public IReadOnlyList<string> OrphanProfiles(string accountName)
    {
        log.Read($"account orphan-profiles {accountName}");
        return
        [
            .. _profiles.Where(p => string.Equals(p.Value.Folder, accountName, StringComparison.OrdinalIgnoreCase) &&
                                    !_accounts.Values.Any(a => string.Equals(a.Sid, p.Key, StringComparison.OrdinalIgnoreCase)))
                .Select(p => p.Key),
        ];
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void Add(LocalAccount account)
    {
        _accounts[account.Name] = account;
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void AddProfile(string sid, bool hiveLoaded, string folder = "aghub")
    {
        _profiles[sid] = (folder, hiveLoaded);
    }

    public bool HasProfile(string sid)
    {
        return _profiles.ContainsKey(sid);
    }

    private void Require(string name)
    {
        if (!_accounts.ContainsKey(name))
            throw new InvalidOperationException($"the account {name} does not exist (2221)");
    }
}
