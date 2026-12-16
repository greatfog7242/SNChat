namespace SNChat.Core.Models;

public class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "New Conversation";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? ParentBranchId { get; set; }
    public int BranchPoint { get; set; } = -1;

    /// <summary>
    /// The project this conversation is working in, or null for an ordinary
    /// chat. Decides which folder the build and run tools may touch and how much
    /// the assistant may do unattended.
    ///
    /// A real field rather than an entry in <see cref="ConversationMetadata.CustomData"/>,
    /// which is never written to the stored file and would be silently lost.
    /// </summary>
    public Guid? ProjectId { get; set; }

    /// <summary>
    /// The template's standing instruction for this conversation, sent ahead of
    /// every message. Stored here because it used to live only in the view model
    /// and was therefore lost on restart and whenever an old conversation was
    /// reopened - so a conversation carried on under instructions it no longer
    /// had, silently.
    ///
    /// Safe to keep in the frontmatter only since the reader stopped splitting
    /// on the "---" substring; a multi-line value used to tear the file in half.
    /// </summary>
    public string SystemPrompt { get; set; } = string.Empty;

    /// <summary>Which template supplied it, for the label in the toolbar.</summary>
    public string TemplateName { get; set; } = string.Empty;

    /// <summary>
    /// Which tool groups this conversation carries. Kept per conversation
    /// because tool definitions are most of what a request sends - sixty-one of
    /// them measured at thirteen to twenty-seven thousand prompt tokens - and
    /// what a particular conversation needs is nothing like all of them.
    ///
    /// Saved so that reopening a conversation does not quietly change what the
    /// model can do, the same reason the system prompt is saved. Absent from
    /// anything written before this existed, which reads as "nothing chosen" and
    /// gets the defaults rather than no tools at all.
    /// </summary>
    public List<string> ToolGroups { get; set; } = new();

    /// <summary>
    /// Which revision of the built-in group list <see cref="ToolGroups"/> was
    /// written against, so a group added later can be switched on once for a
    /// conversation that predates it and not again.
    ///
    /// This exists because <see cref="ToolGroups"/> records only what is *on*,
    /// and absence is therefore ambiguous: a group missing from the list may
    /// have been switched off deliberately, or may not have existed when the
    /// list was written. Without a way to tell those apart, adding a built-in
    /// group means either overriding the user's choice every time a
    /// conversation is reopened, or never reaching conversations that already
    /// had a selection.
    ///
    /// The second is what happened when save_file was added. Worse than it
    /// sounds, because a new conversation inherits the selection on screen - so
    /// one stale list seeded every conversation made after it, and the tool
    /// stayed invisible in conversations created long after it shipped.
    ///
    /// Absent - and so zero - in every file written before this existed, which
    /// is exactly the set needing the first migration.
    /// <see cref="ToolGroupMigration"/> holds it and the current number.
    /// </summary>
    public int ToolGroupsVersion { get; set; }

    public List<Message> Messages { get; set; } = new();
    public ConversationMetadata Metadata { get; set; } = new();
    public string? FilePath { get; set; }
}
