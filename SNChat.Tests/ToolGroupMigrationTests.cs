using SNChat.Core.Tools;

namespace SNChat.Tests;

/// <summary>
/// A saved selection records only what is switched on, so a group missing from
/// it is ambiguous - switched off on purpose, or not yet invented. These two
/// want opposite treatment, and the version is the only thing that tells them
/// apart.
///
/// Written after save_file shipped invisible: conversations that already had a
/// selection never picked up the new group, and because a new conversation
/// inherits the selection on screen, one stale list seeded every conversation
/// made after it. The symptom was the assistant saying it had no tool for
/// writing files, truthfully, weeks after the tool existed.
/// </summary>
public class ToolGroupMigrationTests
{
    private static ToolGroup BuiltIn(string name) => new(name, true, 1, 100);
    private static ToolGroup FromServer(string name) => new(name, false, 1, 100);

    private static readonly IReadOnlyList<ToolGroup> Available = new[]
    {
        BuiltIn(ToolGroups.Build),
        BuiltIn(ToolGroups.Skills),
        BuiltIn(ToolGroups.Files),
        FromServer("Playground")
    };

    [Fact]
    public void A_selection_written_before_a_group_existed_picks_it_up()
    {
        var (groups, version) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build, ToolGroups.Skills }, savedVersion: 0, Available);

        Assert.Contains(ToolGroups.Files, groups);
        Assert.Equal(ToolGroupMigration.CurrentVersion, version);
    }

    /// <summary>
    /// The whole reason for the version. Having been brought up to date once,
    /// the conversation is stamped, and a group the user then switches off has
    /// to stay off however many times they reopen it.
    /// </summary>
    [Fact]
    public void A_group_switched_off_after_the_migration_stays_off()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build }, ToolGroupMigration.CurrentVersion, Available);

        Assert.DoesNotContain(ToolGroups.Files, groups);
        Assert.DoesNotContain(ToolGroups.Skills, groups);
    }

    /// <summary>
    /// An MCP server's group named nowhere is absent because the server is not
    /// running or was never wanted. Switching one on by guess would hand a
    /// conversation tools the user never connected and spend its context
    /// advertising them - Chrome DevTools alone is twenty-six definitions.
    /// </summary>
    [Fact]
    public void A_group_from_an_MCP_server_is_not_added_unless_it_is_asked_for()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build }, savedVersion: 0, Available);

        Assert.DoesNotContain("Playground", groups);
    }

    /// <summary>
    /// DefaultToolGroups is the user saying which servers they want carried, so
    /// honouring it is following an instruction rather than guessing. Without
    /// this, someone whose whole workflow is a filesystem server had to re-tick
    /// it in every conversation.
    /// </summary>
    [Fact]
    public void An_MCP_group_the_settings_ask_for_is_added()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build },
            savedVersion: 0,
            Available,
            defaults: new[] { "Playground" });

        Assert.Contains("Playground", groups);
    }

    /// <summary>
    /// A name matching nothing available - a typo, or a server switched off
    /// since - would otherwise be written into the conversation as a group that
    /// does not exist, which the picker cannot show and the user cannot untick.
    /// </summary>
    [Fact]
    public void A_default_naming_nothing_available_is_skipped()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build },
            savedVersion: 0,
            Available,
            defaults: new[] { "Server That Is Not Running" });

        Assert.DoesNotContain("Server That Is Not Running", groups);
    }

    /// <summary>
    /// The defaults only apply while bringing a stale list up to date. Once
    /// stamped, unticking a server has to stick - otherwise the setting becomes
    /// a thing that overrides the user on every open.
    /// </summary>
    [Fact]
    public void A_default_group_switched_off_after_the_migration_stays_off()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { ToolGroups.Build },
            ToolGroupMigration.CurrentVersion,
            Available,
            defaults: new[] { "Playground" });

        Assert.DoesNotContain("Playground", groups);
    }

    /// <summary>
    /// Empty means "nothing chosen yet", which the caller turns into the
    /// defaults - and those already include every built-in group. Filling it in
    /// here would instead make it mean "chosen nothing", which is the one thing
    /// it must not mean.
    /// </summary>
    [Fact]
    public void An_empty_selection_is_left_empty_so_it_still_reads_as_never_chosen()
    {
        var (groups, version) = ToolGroupMigration.Apply(
            Array.Empty<string>(), savedVersion: 0, Available);

        Assert.Empty(groups);
        Assert.Equal(ToolGroupMigration.CurrentVersion, version);
    }

    [Fact]
    public void A_missing_selection_is_treated_as_an_empty_one()
    {
        var (groups, _) = ToolGroupMigration.Apply(null, savedVersion: 0, Available);

        Assert.Empty(groups);
    }

    /// <summary>
    /// Group names are compared the way the picker compares them, so a
    /// hand-edited conversation naming "files" is not given a second copy.
    /// </summary>
    [Fact]
    public void A_group_already_present_under_a_different_case_is_not_added_twice()
    {
        var (groups, _) = ToolGroupMigration.Apply(
            new[] { "files" }, savedVersion: 0, Available);

        Assert.Single(groups, g => string.Equals(g, "files", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A file written by a newer build is left alone rather than rewritten
    /// against a list this build knows less about - the same rule
    /// <see cref="SNChat.Core.Services.SettingsService"/> follows.
    /// </summary>
    [Fact]
    public void A_selection_from_a_newer_build_is_left_alone()
    {
        var saved = new[] { ToolGroups.Build };

        var (groups, version) = ToolGroupMigration.Apply(
            saved, ToolGroupMigration.CurrentVersion + 5, Available);

        Assert.Equal(saved, groups);
        Assert.Equal(ToolGroupMigration.CurrentVersion + 5, version);
    }
}
