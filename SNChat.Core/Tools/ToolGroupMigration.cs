namespace SNChat.Core.Tools;

/// <summary>
/// Brings a conversation's saved tool-group selection up to date when a
/// built-in group has been added since it was written.
///
/// The problem this solves is that a selection records only what is switched
/// *on*. A group absent from the list may have been switched off on purpose, or
/// may not have existed yet, and those want opposite treatment: the first must
/// be left alone, the second must be switched on. A version number is what tells
/// them apart.
///
/// Built-in groups are added because every conversation is meant to have them.
/// A group from an MCP server is added only when it is named in
/// <see cref="Models.ToolSettings.DefaultToolGroups"/> - that setting is the
/// user saying which servers they want by default, so honouring it is reading an
/// instruction rather than guessing. An MCP group named nowhere stays off: it is
/// absent because the server is not running or was never wanted, and switching
/// one on unasked can cost a conversation twenty-six tool definitions.
/// </summary>
public static class ToolGroupMigration
{
    /// <summary>
    /// The current revision of the built-in group list.
    ///
    /// Bump this - and only this - when a built-in group is added that existing
    /// conversations should pick up. Revision 1 added
    /// <see cref="ToolGroups.Files"/>.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The groups a conversation should carry, given what it saved and what
    /// exists now, together with the version to stamp on it.
    ///
    /// A conversation at the current version is returned untouched, so a group
    /// switched off stays off however many times it is reopened. One behind gets
    /// the built-in groups it is missing, once.
    ///
    /// An empty selection is left empty rather than filled in. That is how
    /// "nothing chosen yet" is recorded, and the caller turns it into the
    /// defaults - which already include every built-in group, so there is
    /// nothing here to fix.
    /// </summary>
    /// <param name="defaults">
    /// Groups the user has asked new conversations to carry. Named groups are
    /// added whether or not they are built-in; a name matching nothing currently
    /// available is skipped, so a typo or a server that is switched off does not
    /// leave a phantom in the list.
    /// </param>
    public static (IReadOnlyList<string> Groups, int Version) Apply(
        IReadOnlyList<string>? saved,
        int savedVersion,
        IReadOnlyList<ToolGroup> available,
        IReadOnlyList<string>? defaults = null)
    {
        if (saved is not { Count: > 0 })
            return (saved ?? Array.Empty<string>(), CurrentVersion);

        if (savedVersion >= CurrentVersion)
            return (saved, savedVersion);

        var groups = saved.ToList();

        var wanted = available.Where(group =>
            group.IsBuiltIn
            || defaults?.Contains(group.Name, StringComparer.OrdinalIgnoreCase) == true);

        foreach (var group in wanted)
        {
            if (!groups.Contains(group.Name, StringComparer.OrdinalIgnoreCase))
                groups.Add(group.Name);
        }

        return (groups, CurrentVersion);
    }
}
