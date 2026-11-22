using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Models.Templates.Gallery;

public abstract record GalleryOverrideValue;

/// <summary>Read-only indication that a local declaration is absent; never an override payload.</summary>
public sealed record GalleryMissingValue : GalleryOverrideValue;

public sealed record GalleryValue<T>(T Value) : GalleryOverrideValue;

public sealed record GalleryInheritValue : GalleryOverrideValue;

public sealed record GalleryFieldKey(CapabilityTarget Target, string Property);

public sealed record GalleryFieldOverride(CapabilityTarget Target, string Property, GalleryOverrideValue Value)
{
    public GalleryFieldKey Key => new(Target, Property);
}

public sealed record GalleryEditableField(CapabilityTarget Target, CapabilityRule Rule);

public sealed record GalleryMaterialization(TemplateSnapshot Snapshot);

/// <summary>A detached photo-owned published snapshot and its complete sparse configuration.</summary>
public sealed class GalleryWatermarkInstance
{
    // A batch publishes every instance while holding the same gate used by readers.
    internal static object StateGate
    {
        get;
    } = new();

    private ImmutableArray<GalleryFieldOverride> _overrides = [];
    private long                                 _editRevision;

    internal GalleryWatermarkInstance(string photoId, TemplateSnapshot snapshot, TemplateOrigin source,
        TemplateEntryMetadata metadata)
    {
        InstanceId = Guid.NewGuid().ToString("N");
        PhotoId    = photoId;
        Snapshot   = snapshot;
        Source     = source;
        Metadata   = metadata;
    }

    public string InstanceId
    {
        get;
    }

    public string PhotoId
    {
        get;
    }

    public TemplateSnapshot Snapshot
    {
        get;
    }

    public TemplateOrigin Source
    {
        get;
    }

    public TemplateEntryMetadata Metadata
    {
        get;
    }

    public ImmutableArray<GalleryFieldOverride> Overrides
    {
        get
        {
            lock (StateGate)
            {
                return _overrides;
            }
        }
    }

    public long EditRevision
    {
        get
        {
            lock (StateGate)
            {
                return _editRevision;
            }
        }
    }

    internal void Publish(ImmutableArray<GalleryFieldOverride> overrides, bool changed)
    {
        if (!changed)
        {
            return;
        }

        var next = checked(_editRevision + 1);
        _overrides    = overrides;
        _editRevision = next;
    }
}

/// <summary>Validated design candidate; callers can validate photo context before publishing it.</summary>
public sealed class GalleryInstanceCandidate
{
    internal GalleryInstanceCandidate(string instanceId, long expectedRevision,
        ImmutableArray<GalleryFieldOverride> overrides, GalleryMaterialization materialized, bool changed)
    {
        InstanceId       = instanceId;
        ExpectedRevision = expectedRevision;
        Overrides        = overrides;
        Materialized     = materialized;
        Changed          = changed;
    }

    public string InstanceId
    {
        get;
    }

    public long ExpectedRevision
    {
        get;
    }

    public ImmutableArray<GalleryFieldOverride> Overrides
    {
        get;
    }

    public GalleryMaterialization Materialized
    {
        get;
    }

    internal bool Changed
    {
        get;
    }
}
