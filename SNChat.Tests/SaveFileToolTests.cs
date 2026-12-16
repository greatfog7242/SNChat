using Microsoft.Extensions.Logging.Abstractions;
using SNChat.Core.Models;
using SNChat.Core.Services;
using SNChat.Core.Tools;
using SNChat.FileTools;

namespace SNChat.Tests;

/// <summary>
/// save_file is the one built-in tool that changes something outside this app,
/// so most of what matters here is what it refuses: a path outside the allowed
/// folders, a file that already exists, and content larger than the limit.
///
/// Driven against a real temporary folder rather than a filesystem abstraction,
/// because the containment it relies on is about what Windows does with a path
/// - "..", mixed separators, a folder whose name merely starts with a root's -
/// and that is not worth guessing at.
/// </summary>
public class SaveFileToolTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "snchat-save-" + Guid.NewGuid().ToString("N")[..8]);

    private readonly string _saveFolder;
    private readonly ProjectContext _projects = new();
    private readonly AppSettings _settings = new();

    public SaveFileToolTests()
    {
        _saveFolder = Path.Combine(_root, "saved");

        Directory.CreateDirectory(_root);
        _settings.Files.SaveFolder = _saveFolder;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The real service reads a settings file under AppData, which would make
    /// every assertion here depend on how the developer has their own copy of
    /// the app configured.
    /// </summary>
    private sealed class FixedSettings : SettingsService
    {
        private readonly AppSettings _settings;

        public FixedSettings(AppSettings settings) => _settings = settings;

        public override AppSettings GetCachedSettings() => _settings;
    }

    private SaveFileTool Tool() => new(
        new FixedSettings(_settings), _projects, NullLogger<SaveFileTool>.Instance);

    private Task<string> Save(params (string Key, object? Value)[] arguments) =>
        Tool().ExecuteAsync(arguments.ToDictionary(a => a.Key, a => a.Value));

    [Fact]
    public async Task A_bare_filename_lands_in_the_save_folder()
    {
        var answer = await Save(("path", "notes.md"), ("content", "# Notes"));

        var written = Path.Combine(_saveFolder, "notes.md");

        Assert.True(File.Exists(written));
        Assert.Equal("# Notes", await File.ReadAllTextAsync(written));
        Assert.Contains(written, answer);
    }

    /// <summary>
    /// The save folder does not exist until something is saved, and neither do
    /// subfolders of it - a model asked for "reports/q3.md" should not have to
    /// create the folder first, since it has no tool that could.
    /// </summary>
    [Fact]
    public async Task Missing_folders_are_created()
    {
        await Save(("path", "reports/q3.md"), ("content", "done"));

        Assert.True(File.Exists(Path.Combine(_saveFolder, "reports", "q3.md")));
    }

    [Fact]
    public async Task Nothing_is_written_outside_the_allowed_folders()
    {
        var outside = Path.Combine(_root, "elsewhere.txt");

        var answer = await Save(("path", outside), ("content", "no"));

        Assert.False(File.Exists(outside));
        Assert.Contains("Settings - Files", answer);
    }

    /// <summary>
    /// The guard resolves before comparing, so a path that climbs out of the
    /// save folder is judged by where it lands rather than by how it is spelt.
    /// </summary>
    [Fact]
    public async Task A_path_that_climbs_out_of_the_save_folder_is_refused()
    {
        var answer = await Save(("path", @"..\escaped.txt"), ("content", "no"));

        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
        Assert.Contains("outside the folders", answer);
    }

    [Fact]
    public async Task A_folder_whose_name_merely_starts_with_the_root_is_refused()
    {
        // "...\saved-elsewhere" shares a prefix with "...\saved" but is not
        // inside it, which a naive prefix check would miss.
        var answer = await Save(("path", _saveFolder + "-elsewhere\\x.txt"), ("content", "no"));

        Assert.Contains("outside the folders", answer);
    }

    [Fact]
    public async Task An_existing_file_is_not_replaced_without_being_asked()
    {
        _settings.Files.AllowOverwrite = true;

        Directory.CreateDirectory(_saveFolder);
        var existing = Path.Combine(_saveFolder, "keep.txt");
        await File.WriteAllTextAsync(existing, "original");

        var answer = await Save(("path", "keep.txt"), ("content", "replacement"));

        Assert.Equal("original", await File.ReadAllTextAsync(existing));
        Assert.Contains("already exists", answer);
    }

    [Fact]
    public async Task An_existing_file_is_replaced_when_asked_and_allowed()
    {
        _settings.Files.AllowOverwrite = true;

        Directory.CreateDirectory(_saveFolder);
        var existing = Path.Combine(_saveFolder, "keep.txt");
        await File.WriteAllTextAsync(existing, "original");

        await Save(("path", "keep.txt"), ("content", "replacement"), ("overwrite", true));

        Assert.Equal("replacement", await File.ReadAllTextAsync(existing));
    }

    /// <summary>
    /// The setting is the outer gate: with it off, asking does not help, and the
    /// refusal says where the switch is so the model reports it rather than
    /// trying a third spelling of the same call.
    /// </summary>
    [Fact]
    public async Task Overwriting_stays_refused_while_the_setting_is_off()
    {
        Directory.CreateDirectory(_saveFolder);
        var existing = Path.Combine(_saveFolder, "keep.txt");
        await File.WriteAllTextAsync(existing, "original");

        var answer = await Save(("path", "keep.txt"), ("content", "replacement"), ("overwrite", true));

        Assert.Equal("original", await File.ReadAllTextAsync(existing));
        Assert.Contains("Settings - Files", answer);
    }

    /// <summary>
    /// Providers disagree about whether a boolean argument arrives as a bool or
    /// as the word, and a flag read as false here silently protects a file the
    /// user asked to have replaced.
    /// </summary>
    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public async Task Overwrite_is_understood_however_the_provider_spells_it(string flag)
    {
        _settings.Files.AllowOverwrite = true;

        Directory.CreateDirectory(_saveFolder);
        var existing = Path.Combine(_saveFolder, "keep.txt");
        await File.WriteAllTextAsync(existing, "original");

        await Save(("path", "keep.txt"), ("content", "replacement"), ("overwrite", flag));

        Assert.Equal("replacement", await File.ReadAllTextAsync(existing));
    }

    [Fact]
    public async Task The_active_project_may_be_saved_into_without_being_listed()
    {
        var project = Path.Combine(_root, "project");
        Directory.CreateDirectory(project);
        _projects.Current = new Project { Name = "scratch", RootPath = project };

        var target = Path.Combine(project, "src", "Program.cs");

        await Save(("path", target), ("content", "class P {}"));

        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task A_folder_named_in_settings_may_be_saved_into()
    {
        var extra = Path.Combine(_root, "extra");
        Directory.CreateDirectory(extra);
        _settings.Files.AllowedRoots.Add(extra);

        var target = Path.Combine(extra, "note.txt");

        await Save(("path", target), ("content", "ok"));

        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Content_larger_than_the_limit_is_refused()
    {
        _settings.Files.MaxBytes = 16;

        var answer = await Save(("path", "big.txt"), ("content", new string('x', 64)));

        Assert.False(File.Exists(Path.Combine(_saveFolder, "big.txt")));
        Assert.Contains("limit", answer);
    }

    /// <summary>
    /// The limit counts encoded bytes rather than characters, since that is what
    /// the file costs - and the two differ by three times for text that is not
    /// Latin.
    /// </summary>
    [Fact]
    public async Task The_limit_counts_bytes_rather_than_characters()
    {
        _settings.Files.MaxBytes = 20;

        // Ten characters, thirty bytes in UTF-8.
        var answer = await Save(("path", "cjk.txt"), ("content", new string('文', 10)));

        Assert.Contains("limit", answer);
    }

    [Fact]
    public async Task A_missing_argument_is_reported_rather_than_guessed_at()
    {
        Assert.Contains("'path'", await Save(("content", "orphan")));
        Assert.Contains("'content'", await Save(("path", "lonely.txt")));
    }

    /// <summary>
    /// Distinct from an absent one: a model asked to create a placeholder should
    /// get an empty file rather than an error.
    /// </summary>
    [Fact]
    public async Task An_empty_content_writes_an_empty_file()
    {
        await Save(("path", "blank.txt"), ("content", string.Empty));

        Assert.Equal(string.Empty, await File.ReadAllTextAsync(Path.Combine(_saveFolder, "blank.txt")));
    }

    [Fact]
    public async Task A_path_naming_a_folder_is_refused()
    {
        Assert.Contains("folder", await Save(("path", "subdir/"), ("content", "no")));
    }

    /// <summary>
    /// A filename Windows will not accept has to come back as what it is. Told
    /// instead that the path was outside the allowed folders, a model goes off
    /// fixing a permission problem it does not have.
    ///
    /// Note where this is caught: .NET Core's GetFullPath accepts '?' without
    /// complaint, so nothing rejects the name until the write itself - which
    /// reports the filesystem's own reason, and is why the tool does not keep a
    /// list of characters per platform.
    /// </summary>
    [Fact]
    public async Task A_filename_windows_will_not_accept_is_reported_as_a_write_failure()
    {
        var answer = await Save(("path", "what?.txt"), ("content", "no"));

        Assert.Contains("Could not write", answer);
        Assert.DoesNotContain("outside the folders", answer);
    }

    /// <summary>
    /// A BOM breaks shell scripts and some compilers, and the files this writes
    /// are meant to be used rather than only read back here.
    /// </summary>
    [Fact]
    public async Task Files_are_written_as_UTF8_without_a_byte_order_mark()
    {
        await Save(("path", "plain.txt"), ("content", "hello"));

        var bytes = await File.ReadAllBytesAsync(Path.Combine(_saveFolder, "plain.txt"));

        Assert.Equal(new byte[] { 0x68, 0x65, 0x6C, 0x6C, 0x6F }, bytes);
    }

    [Fact]
    public void The_default_save_folder_is_a_folder_of_its_own_under_documents()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        Assert.Equal(Path.Combine(documents, "SNChat"), FileToolSettings.DefaultSaveFolder);
        Assert.Equal(FileToolSettings.DefaultSaveFolder, new FileToolSettings().EffectiveSaveFolder);
    }

    /// <summary>
    /// The whole point of the tool. A conversation that carries only the
    /// built-in groups - which is every new conversation - has to have a way to
    /// write a file, or "save that to a file" goes back to being a coin toss.
    /// </summary>
    [Fact]
    public void Saving_is_a_built_in_group_so_every_conversation_carries_it()
    {
        var registry = new ToolRegistry(NullLogger<ToolRegistry>.Instance);

        registry.Register(Tool(), ToolGroups.Files);

        var group = Assert.Single(registry.GetGroups(), g => g.Name == ToolGroups.Files);

        Assert.True(group.IsBuiltIn);
        Assert.Single(registry.GetTools(new[] { ToolGroups.Files }));
    }
}
