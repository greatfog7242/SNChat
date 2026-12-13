using CommunityToolkit.Mvvm.ComponentModel;
using SNChat.Core.Tools;

namespace SNChat.App.ViewModels;

/// <summary>
/// One tool group in the picker, with the tick that decides whether this
/// conversation carries it.
///
/// Shows what the group costs as well as what it is called, because the cost is
/// the reason the picker exists: a group's definitions are sent with every
/// single request for as long as it is ticked, so "Chrome DevTools · 19 tools ·
/// 7.8k" is the sentence the user needs in order to choose.
/// </summary>
public partial class ToolGroupChoice : ObservableObject
{
    private readonly Action _onChanged;

    public string Name { get; }
    public bool IsBuiltIn { get; }
    public int ToolCount { get; }
    public int EstimatedTokens { get; }

    [ObservableProperty]
    private bool _isEnabled;

    public ToolGroupChoice(ToolGroup group, bool enabled, Action onChanged)
    {
        Name = group.Name;
        IsBuiltIn = group.IsBuiltIn;
        ToolCount = group.ToolCount;
        EstimatedTokens = group.EstimatedTokens;
        _isEnabled = enabled;
        _onChanged = onChanged;
    }

    /// <summary>
    /// "19 tools · 7.8k tokens" - the standing charge for ticking this, since a
    /// tool count alone does not distinguish two short definitions from twenty
    /// long ones.
    /// </summary>
    public string Summary =>
        $"{ToolCount} tool{(ToolCount == 1 ? "" : "s")} · {Abbreviate(EstimatedTokens)} tokens";

    partial void OnIsEnabledChanged(bool value) => _onChanged();

    private static string Abbreviate(int tokens) => tokens switch
    {
        < 1000 => tokens.ToString(),
        < 10000 => $"{tokens / 1000.0:0.#}k",
        _ => $"{tokens / 1000}k"
    };
}
