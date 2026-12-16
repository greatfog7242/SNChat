using System.Text.Json.Serialization;

namespace SNChat.Core.Models;

public class AppSettings
{
    /// <summary>
    /// Which revision of this shape the file on disk was written against, so a
    /// default that changes meaning can be applied to an existing file once and
    /// not again.
    ///
    /// Absent - and so zero - in every file written before this existed, which
    /// is exactly the set of files needing the first migration.
    /// <see cref="SettingsService"/> holds the migrations and the current number.
    /// </summary>
    public int Version { get; set; }

    public ProviderSettings Providers { get; set; } = new();
    public DefaultParameters Defaults { get; set; } = new();
    public ToolSettings Tools { get; set; } = new();
    public UIPreferences UI { get; set; } = new();
    public StorageSettings Storage { get; set; } = new();
    public ModeSettings Modes { get; set; } = new();
    public ContextSettings Context { get; set; } = new();
    public BuildToolSettings BuildTools { get; set; } = new();
    public WindowsSystemSettings WindowsSystem { get; set; } = new();
    public BrowserSettings Browser { get; set; } = new();
    public FileToolSettings Files { get; set; } = new();
}

/// <summary>
/// Where the assistant may save a file when asked to write one down.
///
/// This exists because "save that to a file" was a coin toss. The only way to
/// write anything was a filesystem MCP server, whose tools a new conversation
/// does not carry - <see cref="ToolSettings.DefaultToolGroups"/> is empty by
/// design - so the same request succeeded when that group happened to be on and
/// came back "I have no tool for writing files" when it was not. A built-in
/// save_file in a built-in group is in the prompt every time, in every mode.
///
/// Unlike <see cref="BuildToolSettings"/> this is on from the start, because an
/// empty list here would reproduce the problem it was added to fix. What makes
/// that acceptable is <see cref="SaveFolder"/>: the default is one folder that
/// exists for this, not the whole disk, and the tool can only ever write inside
/// the roots listed here.
/// </summary>
public class FileToolSettings
{
    /// <summary>
    /// Whether save_file is offered at all. On by default; turning it off
    /// unregisters the tool rather than leaving it to refuse, so it costs
    /// nothing in the prompt either.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The folder a save lands in when the model gives a bare filename, and the
    /// first of the allowed roots. Empty - the default - means
    /// <see cref="DefaultSaveFolder"/>.
    ///
    /// A folder of its own rather than Documents itself, so that what the
    /// assistant wrote is separable at a glance from what the user did.
    /// </summary>
    public string SaveFolder { get; set; } = string.Empty;

    /// <summary>
    /// Further folders the assistant may save into, for the case where the file
    /// is wanted somewhere it will actually be used. The active project's root
    /// counts as allowed without being listed here, the same way the build tools
    /// treat it.
    /// </summary>
    public List<string> AllowedRoots { get; set; } = new();

    /// <summary>
    /// Whether an existing file may be replaced.
    ///
    /// Off, and the one setting here worth defaulting to off. Writing a new file
    /// costs nothing; replacing one discards whatever it held, with no undo and
    /// no copy in the recycle bin. With this on the model must still pass
    /// overwrite explicitly, so a save that lands on an existing name by
    /// accident is still refused - this decides whether it may ask.
    /// </summary>
    public bool AllowOverwrite { get; set; } = false;

    /// <summary>
    /// Largest file the model may write, in bytes. A guard against a loop that
    /// repeats itself for the whole token budget rather than against malice;
    /// generous enough that no honest document hits it.
    /// </summary>
    public int MaxBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary><c>Documents\SNChat</c>, used when <see cref="SaveFolder"/> is blank.</summary>
    public static string DefaultSaveFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SNChat");

    /// <summary>
    /// The configured save folder, or the default when none is set.
    ///
    /// Not serialized. A get-only property is written to settings.json and then
    /// ignored on the way back in, which leaves a line in the file that looks
    /// like configuration, cannot be configured, and goes stale the moment
    /// SaveFolder changes.
    /// </summary>
    [JsonIgnore]
    public string EffectiveSaveFolder =>
        string.IsNullOrWhiteSpace(SaveFolder) ? DefaultSaveFolder : SaveFolder.Trim();
}

/// <summary>
/// Lets the model inspect this Windows machine - processes, services, hardware,
/// the registry, network state - through the windows-system-mcp server.
///
/// A settings section of its own rather than a hand-written
/// <see cref="ToolSettings.McpServers"/> entry, because it is the one MCP server
/// worth offering as a switch: the command never varies, and the things it can
/// do to the machine deserve to be visible in Settings rather than buried in
/// JSON. Configuring it by hand still works, and is still guarded - the checks
/// key off tool names, not off this section.
///
/// Off by default. It needs Node.js, it spawns a process at every launch, and
/// what it reports about the machine is worth opting into rather than
/// discovering.
/// </summary>
public class WindowsSystemSettings
{
    /// <summary>Whether to launch the server at startup.</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// How the server is launched. Overridable so a globally installed
    /// windows-system-mcp can be used directly, skipping the npx lookup that
    /// otherwise costs a few seconds of every startup.
    /// </summary>
    public string Command { get; set; } = "npx";

    public string Arguments { get; set; } = "-y windows-system-mcp";

    /// <summary>
    /// Whether the model may kill processes.
    ///
    /// Separate from reading them, and off by default, because the two are not
    /// remotely the same act. Listing processes is a question; killing one
    /// discards whatever that program had not yet saved, and there is no undo.
    /// With this on the user is still asked before each kill - this switch
    /// decides whether the question may be put at all.
    /// </summary>
    public bool AllowProcessControl { get; set; } = false;

    /// <summary>
    /// Whether the model may start, stop, and restart Windows services.
    ///
    /// Off by default for the same reason, only more so: stopping the wrong
    /// service takes down a database, a VPN, or the machine's ability to log
    /// anyone in, and the damage lands outside whatever the model was asked to
    /// do. Each individual call is confirmed as well.
    /// </summary>
    public bool AllowServiceControl { get; set; } = false;
}

/// <summary>
/// Lets the model build and test projects with the toolchains already installed
/// - MSBuild and dotnet for Visual Studio work, Gradle for Android Studio.
///
/// Off until <see cref="AllowedRoots"/> names somewhere, and deliberately so.
/// Building a project runs that project's own scripts: MSBuild targets,
/// build.gradle and pre-build events all execute arbitrary code. Since this
/// model also reads web results and files from MCP servers, text it has been fed
/// can attempt to talk it into building something hostile. Confining it to
/// folders named here by hand keeps the blast radius to projects already trusted.
/// </summary>
public class BuildToolSettings
{
    /// <summary>
    /// Project folders the model may build in, including everything beneath
    /// them. Empty - the default - turns the build tools off entirely rather
    /// than allowing everything.
    /// </summary>
    public List<string> AllowedRoots { get; set; } = new();

    /// <summary>
    /// How long a single build or test run may take before it is stopped and its
    /// process tree killed. A build that hangs would otherwise hold the turn open
    /// indefinitely, and Gradle daemons keep running once orphaned.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Whether the model may run tests as well as build. Separate because a test
    /// suite runs the project's own code, which a compile does not.
    /// </summary>
    public bool AllowTests { get; set; } = true;

    /// <summary>
    /// Whether the model may run a program it built. This is what closes the
    /// write-build-run-fix loop: without it the model compiles something and
    /// never learns whether it works, so it asks the user to paste the output back.
    ///
    /// A step beyond building. A build runs scripts the project's author wrote;
    /// this runs a binary the model itself just produced. It is still confined
    /// to the allowed folders, so in practice that means something it compiled
    /// there.
    /// </summary>
    public bool AllowRun { get; set; } = true;

    /// <summary>
    /// Whether the assistant may commit the project's changes.
    ///
    /// Narrow on purpose: it can stage and commit, and nothing else. Pushing is
    /// outward-facing and irreversible from here; reset, checkout and clean
    /// destroy work, including the checkpoint that makes a run undoable. None of
    /// those are offered at all.
    ///
    /// Committing stays safe because the checkpoint taken before an unattended
    /// run points at the commit it started from, so resetting to it discards
    /// anything committed since. Without this, a run that needs to save stops
    /// and asks - which is not really working on its own.
    /// </summary>
    public bool AllowCommit { get; set; } = true;

    /// <summary>
    /// Time limit for one program run, separate from and much shorter than the
    /// build timeout. A program waiting on input it will never get would
    /// otherwise hold the conversation for the full five minutes.
    /// </summary>
    public int RunTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// The dotnet executable. A bare name is looked up on PATH; give a full path
    /// if several SDKs are installed and the wrong one is being found.
    /// </summary>
    public string DotnetPath { get; set; } = "dotnet";

    /// <summary>
    /// The cmake executable, for C/C++ projects. Empty is the normal case: the
    /// PATH is searched, and then every Visual Studio installation, which is
    /// where cmake usually turns out to be - Visual Studio bundles it but does
    /// not add it to the PATH, so it is invisible to anything not launched from
    /// a developer command prompt. Set a full path to override that search.
    /// </summary>
    public string CMakePath { get; set; } = string.Empty;

    /// <summary>
    /// MSBuild.exe from a Visual Studio installation, used in preference to
    /// dotnet for solutions that need the full framework - anything with a
    /// classic .NET Framework project, which "dotnet build" cannot build.
    /// Empty means always use dotnet.
    /// </summary>
    public string MsBuildPath { get; set; } = string.Empty;
}

/// <summary>
/// When to fold the older part of a conversation into a summary. Every turn
/// resends the whole history, so a long conversation eventually fills the
/// model's context window - at which point the request stops being merely
/// expensive and starts being rejected outright. Compacting trades the exact
/// wording of early messages for room to keep going.
/// </summary>
public class ContextSettings
{
    /// <summary>
    /// Compact on its own once <see cref="CompactThresholdPercent"/> is reached,
    /// rather than waiting to be asked. The meter and the Compact button stay
    /// available either way, so turning this off means manual-only.
    /// </summary>
    public bool AutoCompact { get; set; } = true;

    /// <summary>
    /// How full the window has to get before compacting, as a percentage.
    /// Deliberately short of 100: the reply has to fit as well as the prompt,
    /// and compacting itself needs room to send what it is summarizing.
    /// </summary>
    public int CompactThresholdPercent { get; set; } = 80;

    /// <summary>
    /// How many of the most recent messages are left untouched. Compacting
    /// everything would summarize away the exchange in progress, which is the
    /// part the next answer depends on most.
    /// </summary>
    public int KeepRecentMessages { get; set; } = 6;

    /// <summary>
    /// Window size assumed for a model whose provider does not report one.
    /// Ollama is the usual case: its model list carries no context length, so
    /// without a figure here the meter would have nothing to measure against.
    /// </summary>
    public int FallbackWindowTokens { get; set; } = 8192;
}

/// <summary>The answering styles offered in the main window's Mode picker.</summary>
public static class ChatMode
{
    public const string Chat = "Chat";
    public const string Coding = "Coding";
    public const string Scientific = "Scientific";

    public static readonly string[] All = { Chat, Coding, Scientific };
}

/// <summary>
/// A standing instruction per mode, sent ahead of the conversation. Held as a
/// system prompt rather than pasted onto each message so that switching mode
/// changes how the next answer comes back without leaving the old instruction
/// buried in turns already saved.
/// </summary>
public class ModeSettings
{
    /// <summary>
    /// Which mode was in use when the app last ran. Kept here beside the
    /// prompts, matching how the last provider and model are remembered.
    /// </summary>
    public string LastMode { get; set; } = ChatMode.Chat;

    public string ChatPrompt { get; set; } =
        "Answer plainly and conversationally. Get to the point, and say when " +
        "you are unsure rather than guessing with confidence.";

    public string CodingPrompt { get; set; } =
        "You are helping with software. Prefer complete, runnable code over " +
        "fragments, and match the conventions of the code you are shown. " +
        "Point out edge cases, error handling and anything that looks like a " +
        "bug. When you are uncertain whether an API exists, say so rather " +
        "than inventing one.";

    public string ScientificPrompt { get; set; } =
        "Answer with precision. Carry units through calculations and state " +
        "the assumptions a result depends on. Separate what is established " +
        "from what is contested or speculative, and give the reasoning rather " +
        "than only the conclusion.";

    /// <summary>
    /// The prompt for a mode, or empty for an unknown one, so a hand-edited
    /// settings file naming a mode that does not exist simply adds nothing.
    /// </summary>
    public string PromptFor(string mode) => mode switch
    {
        ChatMode.Chat => ChatPrompt,
        ChatMode.Coding => CodingPrompt,
        ChatMode.Scientific => ScientificPrompt,
        _ => string.Empty
    };

    /// <summary>
    /// The whole system prompt for a request: this mode's standing instruction
    /// first, then whatever a template set, separated by a blank line. Either
    /// may be absent - a mode can be blanked out in Settings, and most
    /// templates carry no system prompt - and an empty result means no system
    /// message should be sent at all rather than an empty one.
    /// </summary>
    public string BuildSystemPrompt(string mode, string? templatePrompt)
    {
        var parts = new[] { PromptFor(mode), templatePrompt }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.Trim());

        return string.Join("\n\n", parts);
    }
}

public class ProviderSettings
{
    /// <summary>
    /// Where Ollama is listening. Points at this machine by default, but an
    /// instance shared over a network is addressed here - the serving machine
    /// must be started with OLLAMA_HOST=0.0.0.0 to accept anything other than
    /// its own loopback.
    /// </summary>
    public string OllamaBaseUrl { get; set; } = "http://localhost:11434";

    /// <summary>
    /// How much context Ollama should serve a model with, sent as num_ctx.
    ///
    /// One figure for every request, and that is the optimisation rather than a
    /// simplification. The window is fixed when the model is <em>loaded</em>, not
    /// when it is asked a question, so a request asking for a different size
    /// means a different runner: Ollama unloads what it has and reads the
    /// weights off disk again.
    ///
    /// Leaving this at zero sends nothing and lets Ollama size the window per
    /// request - which it does from the length of that request's prompt. Since
    /// every turn is a slightly different length, every turn asked for a
    /// slightly different window, and Ollama's log showed the consequence
    /// plainly: forty-six chat requests, forty-six model loads, fifteen of them
    /// explicitly `reason="runner options changed"` with a num_ctx that was never
    /// the same twice. Each one cost several seconds of reading the weights back
    /// and threw away the prompt cache, so every turn re-read its own history
    /// from scratch.
    ///
    /// 32768 because that is what fits beside a 27B model at q4 on a 24 GB card,
    /// and because it is comfortably more than a conversation reaches before
    /// compaction. It costs memory: the KV cache grows with this number, so too
    /// large a value pushes layers off the GPU and slows generation badly, or
    /// fails to load at all. A card smaller than 24 GB wants a smaller model
    /// rather than a smaller window - see OLLAMA_PERFORMANCE.md.
    ///
    /// Capped at the model's trained length when that is known, since asking for
    /// more than a model was built for does not give it a longer memory.
    /// </summary>
    public int OllamaContextWindow { get; set; } = DefaultContextWindow;

    /// <summary>
    /// What <see cref="OllamaContextWindow"/> starts at, named because the
    /// migration in <see cref="SettingsService"/> needs the same figure.
    /// </summary>
    public const int DefaultContextWindow = 32768;

    /// <summary>
    /// How long Ollama keeps the model in memory after answering, sent as
    /// keep_alive with every request.
    ///
    /// Thirty minutes because Ollama's default of five is slightly less than the
    /// time spent reading one answer before asking the next, so the common case
    /// was paying a full reload for having thought about the reply. This is also
    /// why the server-wide OLLAMA_KEEP_ALIVE variable has no effect here: the
    /// per-request value wins.
    /// </summary>
    public string OllamaKeepAlive { get; set; } = "30m";

    /// <summary>
    /// Whether thinking-capable models may reason before answering.
    ///
    /// Off, because reasoning is generated at the same speed as an answer and
    /// counted against the same window, and nothing here keeps it - the
    /// deliberation is shown as a progress line while it arrives and then
    /// discarded. On a 27B that was routinely longer than the reply it preceded,
    /// which is most of the reason an answer took minutes rather than seconds.
    ///
    /// Turn it on for a model whose answers are visibly worse without it. Models
    /// that cannot think refuse the option outright; the provider discovers that
    /// by being refused once and carries on without it.
    /// </summary>
    public bool OllamaThinking { get; set; } = false;

    public string FreeTokenApiKey { get; set; } = string.Empty;
    public string FreeTokenBaseUrl { get; set; } = "https://api.freetoken.ai/v1";
    public string OpenRouterApiKey { get; set; } = string.Empty;
    public string OpenRouterBaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    /// <summary>
    /// Model-id prefixes whose traffic should be pinned to one upstream
    /// provider, for providers you have given OpenRouter your own key for
    /// (Settings -> Integrations on openrouter.ai).
    ///
    /// Without pinning, a request that your own key cannot serve is quietly
    /// retried against a different provider and billed to OpenRouter credits
    /// instead of your quota. Pinning turns that into a visible error.
    ///
    /// Never applied to ":free" models: those are the shared-pool variants that
    /// your own key has nothing to do with. Add entries by hand as you add keys.
    /// </summary>
    public Dictionary<string, string> OpenRouterByokProviders { get; set; } = new()
    {
        ["google/"] = "google-ai-studio"
    };

    /// <summary>
    /// Model ids to offer in the main window's dropdown. OpenRouter carries
    /// several hundred tool-capable models, which is unusable as a flat list,
    /// so the picker in Settings narrows it to the handful actually used.
    /// Empty means offer all of them.
    /// </summary>
    public List<string> OpenRouterSelectedModels { get; set; } = new();
    public string AnthropicApiKey { get; set; } = string.Empty;
    public string OpenAIApiKey { get; set; } = string.Empty;

    /// <summary>Google Cloud API key for the Custom Search JSON API.</summary>
    public string GoogleApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Programmable Search Engine ID ("cx"). The engine must have
    /// "Search the entire web" and image search enabled, or results are empty.
    /// </summary>
    public string GoogleSearchEngineId { get; set; } = string.Empty;
}

public static class ImageSourcePreference
{
    /// <summary>Use Google when configured, otherwise Wikimedia Commons.</summary>
    public const string Auto = "Auto";
    public const string Google = "Google";
    public const string Commons = "Wikimedia Commons";

    public static readonly string[] All = { Auto, Google, Commons };
}

public class DefaultParameters
{
    public double Temperature { get; set; } = 0.7;
    /// <summary>
    /// Generous because reasoning models spend this budget thinking before they
    /// write anything: at 2048 one can hit the limit mid-thought and return an
    /// answer of nothing at all, having looked like it worked the whole time.
    /// </summary>
    public int MaxTokens { get; set; } = 8192;
    public double TopP { get; set; } = 0.9;

    /// <summary>Used on first run, before anything has been picked.</summary>
    public string DefaultProvider { get; set; } = "Ollama";
    public string DefaultModel { get; set; } = string.Empty;

    /// <summary>
    /// Provider and model in use when the app last ran, restored on launch so a
    /// session picks up where the previous one left off. Kept apart from
    /// DefaultProvider so that switching provider in the main window does not
    /// silently rewrite the default configured in Settings. Empty until
    /// something has been selected, in which case the defaults above apply.
    /// </summary>
    public string LastProvider { get; set; } = string.Empty;
    public string LastModel { get; set; } = string.Empty;
}

public class ToolSettings
{
    /// <summary>
    /// Whether the Tools switch starts on. Leaving it on means the model can
    /// search without the switch having to be found first, at the cost of
    /// sending every tool definition with each request: that is a larger prompt
    /// on every turn, which a local model pays for in noticeably slower replies.
    /// Turn it off here to go back to opting in per session.
    /// </summary>
    public bool EnabledByDefault { get; set; } = true;

    /// <summary>
    /// Tool groups a new conversation starts with, on top of the built-in ones -
    /// which it always starts with, being few and briefly described. The
    /// ToolGroups class explains the split.
    ///
    /// Empty by default, so a new conversation carries none of the MCP servers'
    /// definitions until it asks for them. That is the whole point: with all of
    /// them on, a new conversation begins having already spent most of a local
    /// model's context window on tools the question may not need. Name a server
    /// here - exactly as it is named in the picker - to have it on from the start.
    /// </summary>
    public List<string> DefaultToolGroups { get; set; } = new();

    /// <summary>One of <see cref="ImageSourcePreference"/>.</summary>
    public string ImageSource { get; set; } = ImageSourcePreference.Auto;

    /// <summary>
    /// Falls back to Wikimedia Commons when the chosen source returns nothing,
    /// which also covers running out of Google's daily quota.
    /// </summary>
    public bool FallbackToCommons { get; set; } = true;

    /// <summary>One of <see cref="WebSourcePreference"/>.</summary>
    public string WebSource { get; set; } = WebSourcePreference.Auto;

    /// <summary>
    /// Applies Google's SafeSearch filter to both web and image results.
    /// Has no effect on the DuckDuckGo or Wikipedia lookups.
    /// </summary>
    public bool SafeSearch { get; set; } = true;

    /// <summary>
    /// MCP (Model Context Protocol) servers to connect to.
    /// Each server provides tools that the LLM can use.
    /// </summary>
    public List<McpServerConfig> McpServers { get; set; } = new();

    /// <summary>
    /// How many rounds of tool calls the model may make before it has to answer.
    /// Raise it for research that needs several searches to narrow down; lower
    /// it to fail faster when each round is expensive, as with a large local
    /// model. A round can contain more than one call, so the real number of
    /// calls allowed is higher than this.
    /// </summary>
    public int MaxToolIterations { get; set; } = 10;
}

/// <summary>Configuration for an MCP server.</summary>
public class McpServerConfig
{
    /// <summary>Friendly name for this server (for logging/UI).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Command to execute (e.g., "npx", "python", "node").</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Arguments to pass to the command.</summary>
    public string Arguments { get; set; } = string.Empty;

    /// <summary>
    /// Extra environment variables for the server process, added to the ones it
    /// inherits. Many servers take their endpoint or credentials this way rather
    /// than on the command line - mcp-searxng reads SEARXNG_URL, and API-backed
    /// servers read their key - so without this they cannot be configured at all.
    /// </summary>
    public Dictionary<string, string> Env { get; set; } = new();

    /// <summary>Whether this server should be started automatically.</summary>
    public bool Enabled { get; set; } = true;
}

public static class WebSourcePreference
{
    /// <summary>Use Google when configured, otherwise DuckDuckGo + Wikipedia.</summary>
    public const string Auto = "Auto";
    public const string Google = "Google";
    public const string Encyclopedic = "DuckDuckGo + Wikipedia";

    public static readonly string[] All = { Auto, Google, Encyclopedic };
}

public class UIPreferences
{
    public string Theme { get; set; } = "Light";
    public int FontSize { get; set; } = 14;
    public bool ShowTimestamps { get; set; } = true;
    public bool EnableMarkdown { get; set; } = true;
    public int SidebarWidth { get; set; } = 300;
}

public class StorageSettings
{
    public string ConversationsPath { get; set; } = string.Empty; // Empty means use default
    public bool AutoSave { get; set; } = true;
    public int MaxConversationsToKeep { get; set; } = 1000;
}

/// <summary>
/// Lets the model browse websites, inspect their DOM, console output, and network
/// traffic through the chrome-devtools-mcp server.
///
/// Provides access to Chrome DevTools Protocol capabilities: screenshots,
/// performance traces, network request inspection, console messages, and page
/// navigation. The server is launched with an isolated profile by default to
/// prevent access to authenticated sessions.
///
/// Off by default. It needs Node.js, spawns a Chrome instance at every launch,
/// and network access is worth opting into rather than discovering.
/// </summary>
public class BrowserSettings
{
    /// <summary>Whether to launch the browser server at startup.</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// How the server is launched. Overridable so a globally installed
    /// chrome-devtools-mcp can be used directly.
    /// </summary>
    public string Command { get; set; } = "npx";

    /// <summary>
    /// Arguments for launching the Chrome DevTools MCP server.
    /// Default includes isolated profile, headless mode, and telemetry disabled.
    /// </summary>
    public string Arguments { get; set; } =
        "-y chrome-devtools-mcp@latest --isolated --headless --no-usage-statistics --no-performance-crux";

    /// <summary>
    /// Whether to use an isolated Chrome profile (recommended).
    ///
    /// When true, Chrome runs with no access to your saved logins, cookies, or
    /// browsing history. When false, Chrome can access authenticated sessions,
    /// which means web content the model reads could potentially instruct it to
    /// act as you on sites you're logged into. If disabled, a non-empty
    /// AllowedDomains list is required.
    /// </summary>
    public bool UseIsolatedProfile { get; set; } = true;

    /// <summary>
    /// Domains the model may navigate to. Empty list means allow all and log;
    /// non-empty list enforces the allowlist.
    ///
    /// Required to be non-empty when UseIsolatedProfile is false, to limit the
    /// blast radius of authenticated browsing. Applies to navigate_page and
    /// new_page tools.
    /// </summary>
    public List<string> AllowedDomains { get; set; } = new();

    /// <summary>
    /// Folders the browser's file-writing tools may save into - screenshots,
    /// DOM snapshots, performance traces, Lighthouse reports, heap snapshots.
    ///
    /// The server enforces this itself: chrome-devtools-mcp refuses any file
    /// path outside its configured workspace roots, and with none configured it
    /// allows only the OS temp directory. That default is why "save a screenshot
    /// to C:\somewhere" fails with "not within any of the configured workspace
    /// roots" until a folder is named here.
    ///
    /// Empty - the default - leaves the server on the OS temp directory rather
    /// than opening anything up. Each entry is passed as --workspace, so the
    /// boundary is enforced by the server rather than only by SNChat.
    ///
    /// Relative paths never work regardless of this setting: the server resolves
    /// them against its own working directory, not the user's.
    /// </summary>
    public List<string> WorkspaceRoots { get; set; } = new();
}
