namespace AgentsHub.Install.Machine;

/// <summary>Local accounts, their LSA rights and profiles. SIDs travel as strings.</summary>
public interface IAccounts
{
    /// <summary>Null when there is no local account of that name.</summary>
    LocalAccount? Find(string name);

    /// <summary><paramref name="password" /> lives outside managed memory and is zeroed by the caller.</summary>
    void Create(string name, string description, ReadOnlySpan<char> password);

    void ResetPassword(string name, ReadOnlySpan<char> password);

    void Delete(string name);

    /// <summary>LSA rights (<c>SeServiceLogonRight</c>, the deny-logon rights); empty when the SID holds none.</summary>
    IReadOnlyList<string> Rights(string sid);

    void AddRight(string sid, string right);

    /// <summary>Holding none is no failure.</summary>
    void RemoveAllRights(string sid);

    ProfileRemoval DeleteProfile(string sid);

    /// <summary>
    ///     The SIDs of the profiles that removed accounts of this name left: the SID maps to no account any more, the folder
    ///     is named <c>&lt;name&gt;</c>, or <c>&lt;name&gt;.&lt;PC&gt;</c> when the first one was still there.
    /// </summary>
    IReadOnlyList<string> OrphanProfiles(string accountName);
}
