namespace SNChat.Core.Tools;

/// <summary>
/// Holds the tools available to the model and dispatches calls to them.
/// </summary>
public interface IToolRegistry
{
    /// <summary>Every registered tool, whatever group it is in.</summary>
    IReadOnlyList<ITool> GetTools();

    /// <summary>
    /// The tools in the named groups, which is what a request actually carries.
    /// An unknown name contributes nothing rather than throwing: a conversation
    /// can have been saved while an MCP server was connected and reopened after
    /// it was turned off.
    /// </summary>
    IReadOnlyList<ITool> GetTools(IReadOnlyCollection<string> groups);

    /// <summary>
    /// What groups exist, for the picker and for deciding what a new
    /// conversation starts with. Ordered with the built-in groups first.
    /// </summary>
    IReadOnlyList<ToolGroup> GetGroups();

    ITool? GetTool(string name);

    /// <summary>Registers into <see cref="ToolGroups.Other"/>.</summary>
    void Register(ITool tool);

    /// <summary>
    /// Registers into a named group. <paramref name="builtIn"/> is false for
    /// anything from an MCP server, which is what keeps a new conversation from
    /// starting out carrying all of them.
    /// </summary>
    void Register(ITool tool, string group, bool builtIn = true);

    /// <summary>
    /// Looks up and runs the requested tool. Unknown tool names and thrown
    /// exceptions both come back as <see cref="ToolResult.IsError"/> results so
    /// the conversation can continue instead of tearing down.
    /// </summary>
    Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken = default);
}
