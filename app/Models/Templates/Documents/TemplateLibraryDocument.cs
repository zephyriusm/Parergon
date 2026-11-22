using System.Collections.Immutable;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>What a template file says about itself for the library; none of it is part of the design.</summary>
public sealed record TemplateFileHeader
{
    public required string Id
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public string Description
    {
        get;
        init;
    } = "";

    public TemplateCategory? Category
    {
        get;
        init;
    }

    public ImmutableArray<string> Tags
    {
        get;
        init;
    } = [];

    public required string ThumbnailId
    {
        get;
        init;
    }
}

/// <summary>A template file: an optional library header and the design.</summary>
public sealed record TemplateFile(TemplateFileHeader? Header, TemplateDefinition Definition)
{
    /// <summary>Where an editor finds the JSON Schema for this file. It is kept as written and means nothing to the reader.</summary>
    public string? Schema
    {
        get;
        init;
    }
}

/// <summary>A detached, complete design. Resource bytes are deliberately external.</summary>
public sealed record TemplateSnapshot
{
    public required string ContentHash
    {
        get;
        init;
    }

    public required TemplateDefinition Definition
    {
        get;
        init;
    }

    /// <summary>The fields Gallery offers for this design; derived from it, not persisted.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TemplateCapabilities Capabilities => TemplateCapabilityCatalog.Derive(Definition);
}

public sealed record TemplateRevision
{
    public required string TemplateId
    {
        get;
        init;
    }

    public required long ContentRevision
    {
        get;
        init;
    }

    public required TemplateSnapshot Snapshot
    {
        get;
        init;
    }
}

public enum TemplateSourceKind
{
    BuiltIn,
    User
}

public enum TemplateCategory
{
    None,
    Horizontal,
    Vertical,
    Overlay,
    Composite,
    Frame
}

/// <summary>Where a design came from. A derived template records it and never follows later changes to the source.</summary>
public sealed record TemplateOrigin
{
    public string? TemplateId
    {
        get;
        init;
    }

    /// <summary>The source's name when the design was taken, shown as “based on …” even after the source changes or is deleted.</summary>
    public string? TemplateName
    {
        get;
        init;
    }

    public long? ContentRevision
    {
        get;
        init;
    }

    public string? DraftId
    {
        get;
        init;
    }

    public string? InstanceId
    {
        get;
        init;
    }
}

/// <summary>The schema-v2 library envelope. Versions describe content and storage independently.</summary>
public sealed record TemplateLibraryDocument
{
    public required int SchemaVersion
    {
        get;
        init;
    }

    public required string TemplateId
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public string Description
    {
        get;
        init;
    } = "";

    public ImmutableArray<string> Tags
    {
        get;
        init;
    } = [];

    public TemplateCategory Category
    {
        get;
        init;
    } = TemplateCategory.None;

    public required TemplateSourceKind Source
    {
        get;
        init;
    }

    public required string ThumbnailId
    {
        get;
        init;
    }

    public required TemplateRevision CurrentRevision
    {
        get;
        init;
    }

    public required long EntryVersion
    {
        get;
        init;
    }

    public required DateTimeOffset CreatedAt
    {
        get;
        init;
    }

    public required DateTimeOffset UpdatedAt
    {
        get;
        init;
    }

    public TemplateOrigin? Origin
    {
        get;
        init;
    }
}
