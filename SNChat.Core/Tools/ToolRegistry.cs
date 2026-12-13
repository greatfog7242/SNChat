using Microsoft.Extensions.Logging;
using SNChat.Core.Services;

namespace SNChat.Core.Tools;

public class ToolRegistry : IToolRegistry
{
    /// <summary>A tool, and which group it was registered under.</summary>
    private record Entry(ITool Tool, string Group, bool BuiltIn);

    private readonly Dictionary<string, Entry> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<ToolRegistry> _logger;

    /// <summary>
    /// What each group's definitions cost, worked out once. The context meter
    /// recomputes on every keystroke in the input box, and serializing sixty-one
    /// JSON schemas per keystroke is not free. Dropped whenever something is
    /// registered, which only happens at startup.
    /// </summary>
    private IReadOnlyList<ToolGroup>? _groups;

    public ToolRegistry(ILogger<ToolRegistry> logger)
    {
        _logger = logger;
    }

    public void Register(ITool tool) => Register(tool, ToolGroups.Other);

    public void Register(ITool tool, string group, bool builtIn = true)
    {
        // Registration is last-write-wins, and MCP tools are registered after
        // the built-in ones, so a server exposing a name we already use would
        // quietly replace ours. The model would then call what looks like our
        // tool and get somebody else's, which is close to undiagnosable without
        // this line.
        if (_tools.TryGetValue(tool.Name, out var existing))
        {
            _logger.LogWarning(
                "Tool {ToolName} is being replaced: {Existing} from {ExistingGroup} gives way to {Replacement} from {Group}",
                tool.Name, existing.Tool.GetType().Name, existing.Group, tool.GetType().Name, group);
        }

        _tools[tool.Name] = new Entry(tool, group, builtIn);
        _groups = null;

        _logger.LogInformation("Registered tool: {ToolName} in {Group}", tool.Name, group);
    }

    public IReadOnlyList<ITool> GetTools() =>
        _tools.Values.Select(e => e.Tool).ToList();

    public IReadOnlyList<ITool> GetTools(IReadOnlyCollection<string> groups)
    {
        if (groups.Count == 0)
            return Array.Empty<ITool>();

        var wanted = new HashSet<string>(groups, StringComparer.OrdinalIgnoreCase);

        return _tools.Values
            .Where(e => wanted.Contains(e.Group))
            .Select(e => e.Tool)
            .ToList();
    }

    public IReadOnlyList<ToolGroup> GetGroups() => _groups ??= _tools.Values
        .GroupBy(e => e.Group, StringComparer.OrdinalIgnoreCase)
        .Select(g => new ToolGroup(
            g.Key,
            // A group is built-in only if everything in it is. A name shared by
            // this app and an MCP server is already a collision worth treating
            // as the server's, since its definitions are the expensive ones.
            g.All(e => e.BuiltIn),
            g.Count(),
            TokenEstimator.EstimateTools(g.Select(e => e.Tool))))
        .OrderByDescending(g => g.IsBuiltIn)
        .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public ITool? GetTool(string name) =>
        _tools.TryGetValue(name, out var entry) ? entry.Tool : null;

    public async Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken = default)
    {
        var tool = GetTool(call.Name);
        if (tool == null)
        {
            _logger.LogWarning("Model requested unknown tool: {ToolName}", call.Name);
            return new ToolResult
            {
                ToolCallId = call.Id,
                Name = call.Name,
                Content = $"No tool named '{call.Name}' is available.",
                IsError = true
            };
        }

        try
        {
            _logger.LogInformation("Executing tool {ToolName} with {ArgCount} argument(s)",
                call.Name, call.Arguments.Count);

            var content = await tool.ExecuteAsync(call.Arguments, cancellationToken);

            // The head of the result, which is where a tool that refused says
            // why. Only the invocation was logged before, so a tool failing
            // every time was invisible here and showed up only as the model
            // giving up and trying something else.
            _logger.LogDebug("Tool {ToolName} returned: {Result}",
                call.Name,
                content.Length <= 300 ? content : content[..300] + "...");

            return new ToolResult
            {
                ToolCallId = call.Id,
                Name = call.Name,
                Content = content
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Surface failures to the model as text so it can explain or retry,
            // rather than aborting the whole response.
            _logger.LogError(ex, "Tool {ToolName} threw", call.Name);
            return new ToolResult
            {
                ToolCallId = call.Id,
                Name = call.Name,
                Content = $"The tool failed: {ex.Message}",
                IsError = true
            };
        }
    }
}
