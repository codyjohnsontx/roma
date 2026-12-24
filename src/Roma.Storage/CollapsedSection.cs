namespace Roma.Storage;

/// <summary>A section this computer shows collapsed. Never synced: every computer keeps its own.</summary>
internal sealed class CollapsedSection
{
    public required Guid SectionId { get; init; }
}
