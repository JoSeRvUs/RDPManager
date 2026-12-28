using RDPManager.Core.Connections;
using RDPManager.Integrations.CyberArk;

namespace RDPManager.Desktop.ViewModels;

/// <summary>One line of the "Account" field: inherit, not through CyberArk, a temporary account, or one from the vault.</summary>
/// <param name="Text">What the field shows.</param>
/// <param name="Access">What is saved; null inherits.</param>
public sealed record CyberArkChoice(string Text, CyberArkAccess? Access)
{
    public override string ToString() => Text;

    public static CyberArkChoice TemporaryAccount { get; } = new("Temporary account", new CyberArkAccess());

    /// <summary>"adm-berg@corp.local  ·  Admins" (the safe tells accounts of the same name apart).</summary>
    public static CyberArkChoice For(CyberArkAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new CyberArkChoice(account.SafeName.Length == 0 ? account.DisplayName : $"{account.DisplayName}  ·  {account.SafeName}", AccessWith(account));
    }

    /// <summary>What can sign in to more than one computer: the accounts of a domain (or all, if none is known as one), or a temporary one.</summary>
    public static IReadOnlyList<CyberArkChoice> ForManyComputers(IReadOnlyList<CyberArkAccount> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var unlimited = accounts.Where(a => !a.IsLimitedToComputers).ToList();
        var usable = unlimited.Any(a => a.IsDomainAccount) ? unlimited.Where(a => a.IsDomainAccount) : unlimited;
        return [.. usable.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(For), TemporaryAccount];
    }

    /// <summary>The same, and the accounts that are for <paramref name="host"/> only.</summary>
    public static IReadOnlyList<CyberArkChoice> ForComputer(IReadOnlyList<CyberArkAccount> accounts, string host)
    {
        var forMany = ForManyComputers(accounts);
        var own = accounts.Where(a => a.Computers.Append(a.Address).Any(name => CyberArkAccess.IsSameComputer(name, host))).Select(For);
        return [.. forMany.SkipLast(1), .. own.Where(o => !forMany.Contains(o)), TemporaryAccount];
    }

    /// <summary>The same account (its network may differ), or both not through CyberArk.</summary>
    public bool IsFor(CyberArkAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        return Access is { } own && own.IsUsed == access.IsUsed
            && (!own.IsUsed || (own.AccountId == access.AccountId && (own.AccountId is not null || own.UserName == access.UserName)));
    }

    public static CyberArkAccess AccessWith(CyberArkAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new CyberArkAccess
        {
            AccountId = account.Id,
            UserName = account.UserName,
            Domain = account.Address.Length > 0 ? account.Address : null,
        };
    }
}

/// <summary>One way to connect, to click on: an account of CyberArk, or directly.</summary>
/// <param name="Text">"adm-berg@corp.local".</param>
/// <param name="Access">What is saved; null: the default.</param>
/// <param name="IsSelected">The way it connects now.</param>
/// <param name="Node">The connection it is for; null: all of the user's servers.</param>
public sealed record CyberArkOption(string Text, CyberArkAccess? Access, bool IsSelected, ConnectionNodeViewModel? Node = null)
{
    public override string ToString() => Text;
}
