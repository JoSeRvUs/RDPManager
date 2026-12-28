using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;
using RDPManager.Integrations.CyberArk;

namespace RDPManager.Desktop.ViewModels;

/// <summary>One level a value can be inherited from, e.g. a folder ("Sites › Vienna") or "app defaults".</summary>
public sealed record InheritanceLevel(string Label, ConnectionSettings Settings);

/// <summary>
/// Edits the overrides of one level (app defaults, folder or connection). Every option offers "Inherit" and names where the
/// value comes from.
/// </summary>
public sealed partial class SettingsOverridesViewModel : ObservableObject
{
    private readonly string _inheritLabel;
    private IReadOnlyList<InheritanceLevel> _chain = [];
    private readonly CyberArkAccess? _savedCyberArk;
    private IReadOnlyList<CyberArkAccount> _cyberArkAccounts = [];
    private bool _forAllServers;

    /// <summary>The CyberArk fields are there (switched on in the settings, and the company uses its cloud gateway).</summary>
    [ObservableProperty]
    private bool _offersCyberArk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesCyberArk), nameof(HasCyberArkNetwork))]
    private CyberArkChoice? _cyberArkChoice;

    [ObservableProperty]
    private string _cyberArkNetwork = string.Empty;

    [ObservableProperty]
    private string _cyberArkSource = string.Empty;

    [ObservableProperty]
    private string _cyberArkHint = string.Empty;

    [ObservableProperty]
    private int _serverAuthenticationIndex;

    [ObservableProperty]
    private int _performanceIndex;

    [ObservableProperty]
    private string _gatewayHost = string.Empty;

    [ObservableProperty]
    private string _gatewayPort = string.Empty;

    [ObservableProperty]
    private string _gatewayHint = string.Empty;

    [ObservableProperty]
    private string _serverAuthenticationSource = string.Empty;

    [ObservableProperty]
    private string _performanceSource = string.Empty;

    public SettingsOverridesViewModel(ConnectionSettings overrides, ConnectionSettings inherited, string inheritLabel = "Inherit")
        : this(overrides, [new InheritanceLevel("app defaults", inherited)], inheritLabel)
    {
    }

    public SettingsOverridesViewModel(ConnectionSettings overrides, IReadOnlyList<InheritanceLevel> chain, string inheritLabel = "Inherit")
    {
        ArgumentNullException.ThrowIfNull(overrides);
        _inheritLabel = inheritLabel;
        Toggles =
        [
            new BoolSettingViewModel(this, "Clipboard", null, overrides.RedirectClipboard, s => s.RedirectClipboard),
            new BoolSettingViewModel(this, "Printers", null, overrides.RedirectPrinters, s => s.RedirectPrinters),
            new BoolSettingViewModel(this, "Smart cards", null, overrides.RedirectSmartCards, s => s.RedirectSmartCards),
            new BoolSettingViewModel(this, "Sound", null, overrides.RedirectAudioPlayback, s => s.RedirectAudioPlayback),
            new BoolSettingViewModel(this, "Microphone", null, overrides.RedirectMicrophone, s => s.RedirectMicrophone),
            new BoolSettingViewModel(this, "Console session", "mstsc /admin", overrides.ConnectToConsole, s => s.ConnectToConsole),
            new BoolSettingViewModel(this, "All monitors", null, overrides.UseAllMonitors, s => s.UseAllMonitors),
            new BoolSettingViewModel(this, "Windows keys", "Win, Alt+Tab, ...", overrides.WindowsKeysInSession, s => s.WindowsKeysInSession),
        ];
        ServerAuthenticationIndex = overrides.ServerAuthentication switch
        {
            ServerAuthenticationMode.Warn => 1,
            ServerAuthenticationMode.Require => 2,
            _ => 0,
        };
        PerformanceIndex = overrides.Performance switch
        {
            PerformanceProfile.Auto => 1,
            PerformanceProfile.Lan => 2,
            PerformanceProfile.Wan => 3,
            _ => 0,
        };
        GatewayHost = overrides.GatewayHost ?? string.Empty;
        GatewayPort = overrides.GatewayPort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _savedCyberArk = overrides.CyberArk;
        CyberArkNetwork = overrides.CyberArk?.Network ?? string.Empty;
        SetInherited(chain);
    }

    public ObservableCollection<CyberArkChoice> CyberArkChoices { get; } = [];

    /// <summary>The network belongs to an account chosen here, not to an inherited one.</summary>
    public bool HasCyberArkNetwork => CyberArkChoice?.Access is { IsUsed: true };

    /// <summary>CyberArk signs in, so the connection's own user name has no use.</summary>
    public bool UsesCyberArk => OffersCyberArk && (CyberArkChoice?.Access ?? Effective(_chain).CyberArk) is { IsUsed: true };

    /// <summary>Shows the CyberArk fields with the accounts the user may use (none while signed out).</summary>
    /// <param name="accounts">The accounts CyberArk offers.</param>
    /// <param name="isSignedIn">Signed out, a hint says where the accounts are.</param>
    /// <param name="forAllServers">The app's defaults: only accounts good for many computers, and nothing to inherit.</param>
    internal void OfferCyberArk(IReadOnlyList<CyberArkAccount> accounts, bool isSignedIn, bool forAllServers = false)
    {
        _cyberArkAccounts = accounts;
        _forAllServers = forAllServers;
        CyberArkHint = isSignedIn ? string.Empty : "Not signed in";
        OffersCyberArk = true;
        FillCyberArkChoices();
        OnPropertyChanged(nameof(UsesCyberArk));
    }

    private void FillCyberArkChoices()
    {
        var selected = CyberArkChoice is { } current ? current.Access : _savedCyberArk;
        CyberArkChoices.Clear();
        if (_forAllServers)
        {
            // Untouched, it stays undecided: the first sign-in asks.
            CyberArkChoices.Add(new CyberArkChoice("Direct connection", _savedCyberArk is { IsUsed: true } ? CyberArkAccess.NotUsed : _savedCyberArk));
            foreach (var account in CyberArkChoice.ForManyComputers(_cyberArkAccounts))
            {
                CyberArkChoices.Add(account);
            }
        }
        else
        {
            var inherited = Effective(_chain).CyberArk;
            CyberArkChoices.Add(new CyberArkChoice($"{_inheritLabel} ({(inherited is { IsUsed: true } ? inherited.DisplayName : "direct connection")})", null));
            CyberArkChoices.Add(new CyberArkChoice("Direct connection", CyberArkAccess.NotUsed));
            CyberArkChoices.Add(CyberArkChoice.TemporaryAccount);
            foreach (var account in _cyberArkAccounts.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                CyberArkChoices.Add(CyberArkChoice.For(account));
            }
        }

        var choice = selected is null ? CyberArkChoices[0] : CyberArkChoices.FirstOrDefault(c => c.IsFor(selected));
        if (choice is null)
        {
            choice = new CyberArkChoice(selected!.DisplayName, selected); // signed out, or no longer offered
            CyberArkChoices.Add(choice);
        }

        CyberArkChoice = choice;
    }

    private CyberArkAccess? ChosenCyberArk()
    {
        var access = CyberArkChoice is { } choice ? choice.Access : _savedCyberArk;
        return access is { IsUsed: true } && OffersCyberArk
            ? access with { Network = string.IsNullOrWhiteSpace(CyberArkNetwork) ? null : CyberArkNetwork.Trim() }
            : access;
    }

    partial void OnCyberArkChoiceChanged(CyberArkChoice? value) => RefreshSources();

    public ObservableCollection<BoolSettingViewModel> Toggles { get; }

    public IEnumerable<BoolSettingViewModel> DeviceToggles => Toggles.Take(5);

    public IEnumerable<BoolSettingViewModel> DisplayToggles => Toggles.Skip(5);

    public ObservableCollection<string> ServerAuthenticationOptions { get; } = [];

    public ObservableCollection<string> PerformanceOptions { get; } = [];

    public void SetInherited(ConnectionSettings inherited) => SetInherited([new InheritanceLevel("app defaults", inherited)]);

    public void SetInherited(IReadOnlyList<InheritanceLevel> chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        _chain = chain;
        var inherited = Effective(chain);
        foreach (var toggle in Toggles)
        {
            toggle.SetInherited(_inheritLabel, toggle.Read(inherited), SourceOf(s => toggle.Read(s)));
        }

        var index = ServerAuthenticationIndex;
        var inheritedAuth = inherited.ServerAuthentication == ServerAuthenticationMode.Require ? "require" : "warn";
        ServerAuthenticationOptions.Clear();
        ServerAuthenticationOptions.Add($"{_inheritLabel} ({inheritedAuth})");
        ServerAuthenticationOptions.Add("Warn if untrusted");
        ServerAuthenticationOptions.Add("Require trusted");
        ServerAuthenticationIndex = index;

        var performanceIndex = PerformanceIndex;
        var inheritedPerformance = inherited.Performance switch
        {
            PerformanceProfile.Lan => "LAN",
            PerformanceProfile.Wan => "WAN",
            _ => "automatic",
        };
        PerformanceOptions.Clear();
        PerformanceOptions.Add($"{_inheritLabel} ({inheritedPerformance})");
        PerformanceOptions.Add("Automatic");
        PerformanceOptions.Add("LAN, full quality");
        PerformanceOptions.Add("WAN, fewer effects");
        PerformanceIndex = performanceIndex;

        GatewayHint = string.IsNullOrWhiteSpace(inherited.GatewayHost)
            ? string.Empty
            : $"Inherited: {inherited.GatewayHost}:{inherited.GatewayPort ?? 443} ({SourceOf(s => s.GatewayHost)})";
        if (OffersCyberArk)
        {
            FillCyberArkChoices();
        }

        RefreshSources();
    }

    private static ConnectionSettings Effective(IReadOnlyList<InheritanceLevel> chain)
    {
        var effective = ConnectionSettings.Empty;
        foreach (var level in chain)
        {
            effective = effective.InheritFrom(level.Settings);
        }

        return effective;
    }

    /// <summary>"from Sites › Vienna", "from app defaults" or "built-in".</summary>
    internal string SourceOf(Func<ConnectionSettings, object?> read)
    {
        foreach (var level in _chain)
        {
            if (read(level.Settings) is not null)
            {
                return level.Label == "built-in" ? "built-in" : $"from {level.Label}";
            }
        }

        return "built-in";
    }

    partial void OnServerAuthenticationIndexChanged(int value) => RefreshSources();

    partial void OnPerformanceIndexChanged(int value) => RefreshSources();

    private void RefreshSources()
    {
        ServerAuthenticationSource = ServerAuthenticationIndex == 0 ? SourceOf(s => s.ServerAuthentication) : string.Empty;
        PerformanceSource = PerformanceIndex == 0 ? SourceOf(s => s.Performance) : string.Empty;
        CyberArkSource = CyberArkChoice is { Access: null } && Effective(_chain).CyberArk is not null ? SourceOf(s => s.CyberArk) : string.Empty;
    }

    public string? Validate()
    {
        if (!string.IsNullOrWhiteSpace(GatewayPort) &&
            (!int.TryParse(GatewayPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535))
        {
            return "Gateway port: 1 to 65535";
        }

        if (OffersCyberArk && CyberArkNetwork.Contains('/', StringComparison.Ordinal))
        {
            return "Network: no slash allowed";
        }

        return null;
    }

    public ConnectionSettings ToSettings()
    {
        bool? Value(int i) => Toggles[i].Value;
        int? gatewayPort = int.TryParse(GatewayPort, NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : null;
        return new ConnectionSettings
        {
            RedirectClipboard = Value(0),
            RedirectPrinters = Value(1),
            RedirectSmartCards = Value(2),
            RedirectAudioPlayback = Value(3),
            RedirectMicrophone = Value(4),
            ConnectToConsole = Value(5),
            UseAllMonitors = Value(6),
            WindowsKeysInSession = Value(7),
            ServerAuthentication = ServerAuthenticationIndex switch
            {
                1 => ServerAuthenticationMode.Warn,
                2 => ServerAuthenticationMode.Require,
                _ => null,
            },
            Performance = PerformanceIndex switch
            {
                1 => PerformanceProfile.Auto,
                2 => PerformanceProfile.Lan,
                3 => PerformanceProfile.Wan,
                _ => null,
            },
            GatewayHost = string.IsNullOrWhiteSpace(GatewayHost) ? null : GatewayHost.Trim(),
            GatewayPort = gatewayPort,
            CyberArk = ChosenCyberArk(),
        };
    }
}

/// <summary>One on/off option with an explicit "inherit" choice (index 0 = inherit, 1 = on, 2 = off).</summary>
public sealed partial class BoolSettingViewModel : ObservableObject
{
    private readonly Func<ConnectionSettings, bool?> _read;
    private string _inheritedSource = string.Empty;

    [ObservableProperty]
    private int _selectedIndex;

    [ObservableProperty]
    private string _source = string.Empty;

    internal BoolSettingViewModel(SettingsOverridesViewModel owner, string label, string? description, bool? value, Func<ConnectionSettings, bool?> read)
    {
        _ = owner;
        Label = label;
        Description = description;
        _read = read;
        SelectedIndex = value switch { true => 1, false => 2, null => 0 };
    }

    public string Label { get; }

    public string? Description { get; }

    public ObservableCollection<string> Options { get; } = ["Inherit", "On", "Off"];

    public bool? Value => SelectedIndex switch { 1 => true, 2 => false, _ => null };

    public bool IsOverridden => SelectedIndex != 0;

    internal bool? Read(ConnectionSettings settings) => _read(settings);

    internal void SetInherited(string inheritLabel, bool? inherited, string source)
    {
        var index = SelectedIndex;
        Options[0] = $"{inheritLabel} ({(inherited ?? false ? "on" : "off")})";
        SelectedIndex = index;
        _inheritedSource = source;
        Source = IsOverridden ? string.Empty : _inheritedSource;
    }

    partial void OnSelectedIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsOverridden));
        Source = IsOverridden ? string.Empty : _inheritedSource;
    }
}
