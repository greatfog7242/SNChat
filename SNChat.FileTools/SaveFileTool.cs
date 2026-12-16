using System.Text;
using Microsoft.Extensions.Logging;
using SNChat.Core.Models;
using SNChat.Core.Services;
using SNChat.Core.Tools;

namespace SNChat.FileTools;

/// <summary>
/// Writes text the assistant has produced to a file on disk.
///
/// The reason this is built in rather than left to a filesystem MCP server is
/// that the server's tools are not in the prompt unless its group is switched
/// on, and a new conversation switches none of them on. So "save that to a
/// file" worked when the user happened to have the group ticked and otherwise
/// came back as "I have no tool for writing files" - the same request, two
/// answers, with nothing on screen to explain the difference. One built-in tool
/// in a built-in group is in every request, under every mode.
///
/// Scope is deliberately one verb. This writes a whole file and does nothing
/// else: no reading, no listing, no deleting, no patching. The filesystem MCP
/// server remains the thing to turn on for real work in a tree; this is for
/// writing something down.
/// </summary>
public class SaveFileTool : ITool
{
    /// <summary>
    /// Where the model is told the file went, and where the guard lets it write.
    /// Both are needed per call rather than at construction: the save folder can
    /// be changed in Settings and the project can be switched in the toolbar,
    /// and the tool is a singleton built once at startup.
    /// </summary>
    private readonly SettingsService _settingsService;
    private readonly ProjectContext _projects;
    private readonly ILogger<SaveFileTool> _logger;

    public string Name => "save_file";

    public string Description =>
        "Write text to a file on disk - a document, some code, a transcript of " +
        "what you just produced. Give a bare filename to save it to the user's " +
        "SNChat folder, or a full path to save it somewhere allowed. Refuses to " +
        "replace an existing file unless you pass overwrite. Text only; it " +
        "cannot write binary files, read files, or delete them.";

    public ToolParameterSchema Parameters => new()
    {
        Properties = new Dictionary<string, ToolParameterProperty>
        {
            ["path"] = new()
            {
                Type = "string",
                Description = "Filename, or a path relative to the save folder, or a full " +
                              "path inside an allowed folder. Include the extension - it is " +
                              "what decides how the file opens. Missing folders are created."
            },
            ["content"] = new()
            {
                Type = "string",
                Description = "The complete text to write. The file is written exactly " +
                              "this, so send the whole thing rather than a fragment."
            },
            ["overwrite"] = new()
            {
                Type = "boolean",
                Description = "Replace the file if it already exists. Defaults to false, " +
                              "which fails rather than discarding what is there. Only say " +
                              "true when the user has asked for that file to be replaced."
            }
        },
        Required = new List<string> { "path", "content" }
    };

    public SaveFileTool(
        SettingsService settingsService,
        ProjectContext projects,
        ILogger<SaveFileTool> logger)
    {
        _settingsService = settingsService;
        _projects = projects;
        _logger = logger;
    }

    public Task<string> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.GetCachedSettings().Files;

        var requested = Text(arguments, "path");

        if (requested.Length == 0)
            return Task.FromResult("Error: no 'path' argument was provided.");

        // An absent content is a different mistake from an empty one: the first
        // is a malformed call, the second is a deliberate empty file.
        if (!arguments.TryGetValue("content", out var rawContent) || rawContent is null)
            return Task.FromResult("Error: no 'content' argument was provided.");

        var content = rawContent.ToString() ?? string.Empty;
        var bytes = Encoding.UTF8.GetByteCount(content);

        if (bytes > settings.MaxBytes)
        {
            return Task.FromResult(
                $"Refused: that is {bytes:N0} bytes and the limit is {settings.MaxBytes:N0}. " +
                "Write less, or raise the limit under Settings - Files.");
        }

        var resolved = Resolve(requested, settings, out var refusal);

        if (resolved == null)
            return Task.FromResult(refusal!);

        if (Directory.Exists(resolved))
            return Task.FromResult($"Refused: '{resolved}' is a folder, not a file.");

        var exists = File.Exists(resolved);

        if (exists)
        {
            // Two separate gates, and both have to be open. The setting says
            // whether replacing a file is on the table at all; the argument says
            // the model meant this particular one. Without the argument, a model
            // that picks a name already in use would silently destroy a file
            // while believing it had created one.
            if (!settings.AllowOverwrite)
            {
                return Task.FromResult(
                    $"Refused: '{resolved}' already exists, and replacing files is turned " +
                    "off under Settings - Files. Save under a different name, or tell the " +
                    "user where the switch is.");
            }

            if (!Flag(arguments, "overwrite"))
            {
                return Task.FromResult(
                    $"Refused: '{resolved}' already exists. Save under a different name, " +
                    "or call again with overwrite set to true if the user wants it replaced.");
            }
        }

        try
        {
            var folder = Path.GetDirectoryName(resolved);

            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            // No BOM: these files are read by editors, compilers and the user,
            // and a BOM breaks shell scripts and some compilers while helping
            // none of them.
            File.WriteAllText(resolved, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogWarning(ex, "save_file could not write {Path}", resolved);

            return Task.FromResult($"Could not write '{resolved}': {ex.Message}");
        }

        _logger.LogInformation("save_file wrote {Bytes} bytes to {Path}", bytes, resolved);

        return Task.FromResult(
            $"{(exists ? "Replaced" : "Saved")} {resolved} ({bytes:N0} bytes). " +
            "Tell the user the full path.");
    }

    /// <summary>
    /// The full path to write, or null with <paramref name="refusal"/> set to
    /// something the model can act on.
    ///
    /// A relative path always resolves against the save folder, including when a
    /// project is open. Resolving it against the project instead would mean the
    /// same call wrote to two different places depending on a dropdown the model
    /// cannot see; a save meant for the project is an absolute path.
    /// </summary>
    private string? Resolve(string requested, FileToolSettings settings, out string? refusal)
    {
        refusal = null;

        // Caught here rather than after resolving, because resolving normalises
        // the trailing separator away: "notes/" would otherwise quietly become a
        // file called "notes", which is not what anything asking for it meant.
        if (requested[^1] is '/' or '\\')
        {
            refusal = $"Refused: '{requested}' names a folder rather than a file. " +
                      "Give a filename, with the extension.";
            return null;
        }

        var saveFolder = settings.EffectiveSaveFolder;

        var roots = new List<string> { saveFolder };
        roots.AddRange(settings.AllowedRoots);

        // The active project counts without being listed, matching the build
        // tools: choosing a project in the toolbar is already the deliberate act
        // of pointing the assistant at a folder.
        var project = _projects.Current;

        if (project != null && !string.IsNullOrWhiteSpace(project.RootPath))
            roots.Add(project.RootPath);

        var guard = new WorkspaceGuard(roots, "Settings - Files");

        string candidate;

        try
        {
            candidate = Path.IsPathRooted(requested)
                ? requested
                : Path.Combine(saveFolder, requested);

            // Resolved here as well as in the guard, only to tell the two
            // failures apart. The guard answers null for both "not allowed" and
            // "not a path at all", and its message says the former - which for a
            // path too long to resolve would send the model off fixing a
            // permission problem it does not have.
            //
            // Note this does not catch invalid characters: .NET Core's
            // GetFullPath accepts '?' and '*' quite happily and the write is
            // what fails, reported with the system's own reason. That is clear
            // enough, and checking for them here would mean keeping a list of
            // what each filesystem rejects.
            Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            refusal = $"Refused: '{requested}' is not a usable file path ({ex.Message}).";
            return null;
        }

        var resolved = guard.Resolve(candidate);

        if (resolved == null)
        {
            refusal = guard.DenialMessage(requested);
            return null;
        }

        return resolved;
    }

    private static string Text(IReadOnlyDictionary<string, object?> arguments, string key) =>
        arguments.TryGetValue(key, out var value) && value != null
            ? value.ToString()?.Trim() ?? string.Empty
            : string.Empty;

    /// <summary>
    /// A boolean argument, defaulting to false. Models send these as a real
    /// boolean, as "true", and as "True" depending on the provider, so the test
    /// is on the text either way.
    /// </summary>
    private static bool Flag(IReadOnlyDictionary<string, object?> arguments, string key) =>
        bool.TryParse(Text(arguments, key), out var value) && value;
}
