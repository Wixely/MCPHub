using CommunityToolkit.Mvvm.Input;

namespace MCPHub.App.ViewModels;

/// <summary>
/// One entry in a service's Config dropdown — a friendly label, the file it opens, and the command
/// that opens it.
/// </summary>
public sealed partial class ConfigFileViewModel : ViewModelBase
{
    private readonly Action<string> _open;
    private readonly Func<string>? _describe;

    public ConfigFileViewModel(string fileName, string displayName, bool isPrimary, Action<string> open,
        Func<string>? describe = null)
    {
        _describe = describe;
        FileName = fileName;
        DisplayName = displayName;
        IsPrimary = isPrimary;
        _open = open;
    }

    /// <summary>The config file this entry opens, e.g. <c>remote_admin_windows_servers.json</c>.</summary>
    public string FileName { get; }

    /// <summary>Label shown in the menu, e.g. "Windows servers".</summary>
    public string DisplayName { get; }

    /// <summary>True for the service's own <c>{Name}.json</c>.</summary>
    public bool IsPrimary { get; }

    /// <summary>
    /// Tooltip: the file this entry opens, so the friendly label is never ambiguous. Worked out when
    /// asked, because a setting in the main configuration can move it while MCPHub runs.
    /// </summary>
    public string ToolTip => _describe?.Invoke() ?? FileName;

    [RelayCommand]
    private void Open() => _open(FileName);
}
