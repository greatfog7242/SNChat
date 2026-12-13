using Microsoft.Extensions.Logging.Abstractions;
using SNChat.Core.Tools;

namespace SNChat.Tests;

/// <summary>
/// Tools are grouped so a conversation can carry the ones it needs. The reason
/// is measured rather than theoretical: with every MCP server connected this app
/// sent 61 tool definitions with every request, which its own log puts at 13,000
/// to 27,000 prompt tokens before the user has typed - so a new conversation
/// began having already spent most of a local model's context window.
/// </summary>
public class ToolGroupTests
{
    private static ToolRegistry Registry() => new(NullLogger<ToolRegistry>.Instance);

    /// <summary>
    /// A tool whose description is as long as asked for, so a group's estimated
    /// cost can be checked against a figure rather than a feeling.
    /// </summary>
    private sealed class StubTool : ITool
    {
        public string Name { get; }
        public string Description { get; }
        public ToolParameterSchema Parameters { get; } = new();

        public StubTool(string name, int descriptionLength = 0)
        {
            Name = name;
            Description = new string('x', descriptionLength);
        }

        public Task<string> ExecuteAsync(
            IReadOnlyDictionary<string, object?> arguments,
            CancellationToken cancellationToken = default) => Task.FromResult("result");
    }

    [Fact]
    public void A_request_carries_only_the_groups_it_asked_for()
    {
        var registry = Registry();
        registry.Register(new StubTool("find_image"), ToolGroups.Images);
        registry.Register(new StubTool("navigate_page"), "Chrome DevTools", builtIn: false);

        var carried = registry.GetTools(new[] { ToolGroups.Images });

        Assert.Equal("find_image", Assert.Single(carried).Name);
    }

    [Fact]
    public void Asking_for_no_groups_carries_nothing()
    {
        // Not "everything": an empty selection is the Tools switch turned off,
        // and sending the lot would be the behaviour this replaced.
        var registry = Registry();
        registry.Register(new StubTool("find_image"), ToolGroups.Images);

        Assert.Empty(registry.GetTools(Array.Empty<string>()));
    }

    [Fact]
    public void A_group_that_is_no_longer_connected_is_skipped_rather_than_throwing()
    {
        // A conversation saved while an MCP server was running, reopened after
        // it was switched off, names a group that no longer exists.
        var registry = Registry();
        registry.Register(new StubTool("find_image"), ToolGroups.Images);

        var carried = registry.GetTools(new[] { ToolGroups.Images, "Server that went away" });

        Assert.Equal("find_image", Assert.Single(carried).Name);
    }

    [Fact]
    public void Group_names_are_matched_without_regard_to_case()
    {
        var registry = Registry();
        registry.Register(new StubTool("find_image"), ToolGroups.Images);

        Assert.Single(registry.GetTools(new[] { ToolGroups.Images.ToUpperInvariant() }));
    }

    [Fact]
    public void Every_tool_is_still_reachable_whatever_group_it_is_in()
    {
        // The whole registry is what a subagent's allowlist is filtered from,
        // and what ExecuteAsync dispatches through - neither should care which
        // group a tool was put in.
        var registry = Registry();
        registry.Register(new StubTool("find_image"), ToolGroups.Images);
        registry.Register(new StubTool("navigate_page"), "Chrome DevTools", builtIn: false);

        Assert.Equal(2, registry.GetTools().Count);
        Assert.NotNull(registry.GetTool("navigate_page"));
    }

    [Fact]
    public void A_tool_registered_without_a_group_still_reaches_the_model()
    {
        // Via the Other group rather than by vanishing, so anything added later
        // and not yet classified is merely unsorted.
        var registry = Registry();
        registry.Register(new StubTool("unclassified"));

        var group = Assert.Single(registry.GetGroups());

        Assert.Equal(ToolGroups.Other, group.Name);
        Assert.Single(registry.GetTools(new[] { ToolGroups.Other }));
    }

    [Fact]
    public void Built_in_groups_are_listed_first_because_they_are_what_a_new_conversation_gets()
    {
        var registry = Registry();
        registry.Register(new StubTool("navigate_page"), "Chrome DevTools", builtIn: false);
        registry.Register(new StubTool("find_image"), ToolGroups.Images);

        var groups = registry.GetGroups();

        Assert.Equal(ToolGroups.Images, groups[0].Name);
        Assert.True(groups[0].IsBuiltIn);
        Assert.Equal("Chrome DevTools", groups[1].Name);
        Assert.False(groups[1].IsBuiltIn);
    }

    [Fact]
    public void A_group_an_MCP_server_shares_a_name_with_counts_as_the_servers()
    {
        // The cautious reading: a server's definitions are the expensive ones,
        // so a mixed group should not be switched on by default.
        var registry = Registry();
        registry.Register(new StubTool("ours"), "Shared");
        registry.Register(new StubTool("theirs"), "Shared", builtIn: false);

        Assert.False(Assert.Single(registry.GetGroups()).IsBuiltIn);
    }

    [Fact]
    public void A_group_reports_what_carrying_it_costs()
    {
        // Measured on the definitions rather than counted in tools, because two
        // short descriptions and twenty long ones are not the same prompt. The
        // estimator runs at four characters to the token, so 400 characters of
        // description plus the name and an empty schema lands just past 100.
        var registry = Registry();
        registry.Register(new StubTool("tool_one", descriptionLength: 400), ToolGroups.Images);

        var group = Assert.Single(registry.GetGroups());

        Assert.Equal(1, group.ToolCount);
        Assert.InRange(group.EstimatedTokens, 100, 120);
    }

    [Fact]
    public void Registering_again_restates_the_cost_rather_than_serving_a_stale_one()
    {
        // The figure is cached because the context meter recomputes on every
        // keystroke, and sixty-one JSON schemas per keystroke is not free - so
        // the cache has to be dropped when the registry changes.
        var registry = Registry();
        registry.Register(new StubTool("tool_one", descriptionLength: 400), ToolGroups.Images);

        var before = Assert.Single(registry.GetGroups()).EstimatedTokens;

        registry.Register(new StubTool("tool_two", descriptionLength: 400), ToolGroups.Images);

        var after = Assert.Single(registry.GetGroups()).EstimatedTokens;

        Assert.True(after > before, $"expected the second tool to add to {before}, got {after}");
    }
}
