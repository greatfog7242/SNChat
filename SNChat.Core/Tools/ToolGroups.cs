namespace SNChat.Core.Tools;

/// <summary>
/// The names tools are grouped under, so a conversation can carry the ones it
/// needs and leave the rest out of the prompt.
///
/// Grouping exists because tool definitions are not free and are not small. With
/// the MCP servers connected this app sends 61 of them, which its own log
/// measures at thirteen to twenty-seven thousand prompt tokens before the user
/// has typed anything - most of a local model's context window spent advertising
/// tools that the question at hand does not need. One switch for all of them is
/// the wrong granularity: a conversation about a photograph should not pay for
/// nineteen browser tools.
///
/// Built-in groups are named here because they are fixed. A group from an MCP
/// server takes the server's own configured name, since that is what the user
/// called it and what they will look for in the list.
/// </summary>
public static class ToolGroups
{
    public const string Images = "Image search";
    public const string Diagnostics = "Diagnostics";
    public const string Delegation = "Delegation";
    public const string Skills = "Skills";
    public const string Build = "Build and Git";

    /// <summary>
    /// Writing a file down. One tool, so it is cheap to carry, and built-in so
    /// that every conversation carries it: "save that to a file" is asked in
    /// Chat and Scientific as readily as in Coding, and before this it only
    /// worked when a filesystem MCP server's group happened to be switched on.
    /// </summary>
    public const string Files = "Files";

    /// <summary>
    /// Where a tool registered without a group lands. Nothing in the app does
    /// that - it is for tests and for anything added later that has not been
    /// classified, which should still reach the model rather than vanish.
    /// </summary>
    public const string Other = "Other";
}

/// <summary>
/// One group as the tool picker needs to show it: what it is called, how many
/// tools it holds, and what carrying it costs the prompt.
/// </summary>
/// <param name="Name">
/// The group's name, which is also how a conversation records that it wants it.
/// </param>
/// <param name="IsBuiltIn">
/// Whether these tools are this app's own rather than an MCP server's. Built-in
/// groups are what a new conversation starts with: they are few and their
/// descriptions are short, where a server's are neither.
/// </param>
/// <param name="ToolCount">How many tools the group holds.</param>
/// <param name="EstimatedTokens">
/// What the group's definitions add to every request that carries it, estimated
/// the same crude way the context meter estimates everything else.
/// </param>
public record ToolGroup(string Name, bool IsBuiltIn, int ToolCount, int EstimatedTokens);
