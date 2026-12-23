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

    /// <summary>For an account whose SID no longer maps (after a reboot): the folder is found by the account's name.</summary>
    ProfileRemoval DeleteProfileFolder(string accountName);
}
