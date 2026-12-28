using CommunityToolkit.Mvvm.ComponentModel;
using RDPManager.Core.Connections;

namespace RDPManager.Desktop.ViewModels;

/// <summary>Asks once with which CyberArk account the user's servers are opened, or whether directly.</summary>
public sealed partial class CyberArkAccountPromptViewModel : ObservableObject
{
    [ObservableProperty]
    private CyberArkChoice? _choice;

    [ObservableProperty]
    private string _network;

    [ObservableProperty]
    private string? _error;

    public CyberArkAccountPromptViewModel(IReadOnlyList<CyberArkChoice> choices, CyberArkAccess? current)
    {
        ArgumentNullException.ThrowIfNull(choices);
        _network = current?.Network ?? string.Empty;
        var selected = current is { IsUsed: true } ? choices.FirstOrDefault(c => c.IsFor(current)) ?? new CyberArkChoice(current.DisplayName, current) : choices[0];
        Choices = choices.Contains(selected) ? choices : [selected, .. choices];
        Choice = selected;
    }

    public IReadOnlyList<CyberArkChoice> Choices { get; }

    /// <summary>What was decided; null when the dialog was only closed.</summary>
    public CyberArkAccess? Access { get; private set; }

    public bool TryComplete()
    {
        if (Network.Contains('/', StringComparison.Ordinal))
        {
            Error = "Network: no slash allowed";
            return false;
        }

        Access = Choice?.Access is { } access ? access with { Network = string.IsNullOrWhiteSpace(Network) ? null : Network.Trim() } : null;
        return Access is not null;
    }

    public void ConnectDirectly() => Access = CyberArkAccess.NotUsed;
}
