namespace CoWork.Server;

/// <summary>One kind of document a connection kind opens by its id: its stored name (issue, page), what people call it, an example id
/// (LUM-142), and whether CoWork may save it back (a page in a service CoWork only reads is read only here).</summary>
public sealed record OutsideDocumentKind(string Kind, string Noun, string? Example, bool Writes);

/// <summary>A document outside CoWork as its service has it now: its title, its text (Markdown), its revision (whatever changes when it
/// changes: an issue's updated time), its address, and the fields that stay the service's (state, assignee, team), read only here.</summary>
public sealed record OutsideDocument(string Title, string Text, string Revision, string? Url, IReadOnlyList<OutsideField> Fields);

public sealed record OutsideField(string Label, string Value);

/// <summary>
/// What a connection kind does for documents that live in its service (writing together, slice 3: an issue's description; decision 8: a page
/// read only here): read one by its id, save its text back, and leave a note naming who edited it (a comment), always as the company
/// (CoWork). A package's kind declares it in its connection.json (<c>documents</c>), through its MCP server's tools; a git host kind in its own
/// file (GitHub's issues). Nothing vendor-specific leaves the kind.
/// </summary>
public interface IOutsideDocuments
{
    IReadOnlyList<OutsideDocumentKind> DocumentKinds { get; }
    /// <summary>How a document's id names the resource it's in, among what the connection reaches: a Linear team's key (LUM in LUM-142), a
    /// repository (lumen-labs/checkout-app in lumen-labs/checkout-app#88); null when the id isn't one of this kind's.</summary>
    string? ResourceNamed(string kind, string id);
    Task<OutsideDocument?> ReadDocumentAsync(KindSetup setup, ConnectionRow connection, string kind, string id, CancellationToken ct);
    /// <summary>Saves the document's text; returns its revision after.</summary>
    Task<string> SaveDocumentAsync(KindSetup setup, ConnectionRow connection, string kind, string id, string text, CancellationToken ct);
    /// <summary>A note on the document people in the service read (a comment): who edited it in CoWork. Nothing when the kind has no way to.</summary>
    Task NoteAsync(KindSetup setup, ConnectionRow connection, string kind, string id, string text, CancellationToken ct);
}
