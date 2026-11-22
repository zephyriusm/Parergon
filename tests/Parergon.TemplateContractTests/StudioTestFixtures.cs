using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.TemplateContractTests;

internal static class StudioTestFixtures
{
    /// <summary>An empty overlay InfoBar on the photo, with node IDs derived from its own ID.</summary>
    public static OverlayInfoBar Overlay(string id = "overlay") => new()
    {
        Id         = id,
        Background = new SolidBackground { Color = "#FFFFFFFF" },
        Reference  = new PhotoOverlayReference(),
        Root = new ContainerNode
        {
            NodeId = id + "-root", Layout = new StackLayout { Direction = StackDirection.Horizontal }
        },
    };

    /// <summary>The fixture's frame InfoBar moved to the given side, or removed when no side is given.</summary>
    public static TemplateDefinition OnSide(TemplateDefinition definition, FrameSide? side)
    {
        var bar   = definition.FrameBars().Single();
        var empty = new NoFrameEdge();
        var frame = new DesignFrame { Top = empty, Right = empty, Bottom = empty, Left = empty };
        return definition with
        {
            Frame = side is { } target ? frame.WithEdge(target, new InfoBarFrameEdge { Bar = bar.Bar }) : frame
        };
    }

    public static TemplateLibraryDocument Document(bool builtIn = false)
    {
        var serializer = new TemplateDocumentSerializer();
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")));
        var snapshot = serializer.CreateSnapshot(
            serializer.DeserializeStoredDefinition(json.RootElement.GetProperty("definition").GetRawText()));
        var id = builtIn ? "classic_camera" : "58748a06a4844e30a73e70a990d816d1";
        return new TemplateLibraryDocument
        {
            SchemaVersion   = 2,
            TemplateId      = id,
            Name            = "Camera",
            Description     = "Description",
            Source          = builtIn ? TemplateSourceKind.BuiltIn : TemplateSourceKind.User,
            ThumbnailId     = "preview.classic",
            CurrentRevision = new TemplateRevision { TemplateId = id, ContentRevision = 3, Snapshot = snapshot },
            EntryVersion    = 7,
            CreatedAt       = new DateTimeOffset(2026, 10, 27, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt       = new DateTimeOffset(2026, 10, 27, 1, 0, 0, TimeSpan.Zero),
        };
    }
}

internal sealed class ControlledStudioRepository : ITemplateLibraryRepository
{
    private readonly TemplateDocumentSerializer _serializer = new();
    private          int                        _calls;

    public ControlledStudioRepository(TemplateLibraryDocument initial) => Latest = initial;

    public TemplateLibraryDocument Latest
    {
        get;
        private set;
    }

    public bool PauseWrites
    {
        get;
        init;
    }

    public bool ConflictOnDelete
    {
        get;
        init;
    }

    public Exception? Failure
    {
        get;
        init;
    }

    public Action? AfterCommit
    {
        get;
        init;
    }

    public int Calls => _calls;

    public TaskCompletionSource Started
    {
        get;
    } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Release
    {
        get;
    } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TemplateEntryMetadata? CapturedMetadata
    {
        get;
        private set;
    }

    public TemplateSnapshot? CapturedSnapshot
    {
        get;
        private set;
    }

    public string? DeletedTemplateId
    {
        get;
        private set;
    }

    public long? DeletedExpectedVersion
    {
        get;
        private set;
    }

    public Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TemplateLibraryLoadResult>>([new("memory", Latest, null)]);

    public Task<TemplateLibraryDocument> LoadAsync(string templateId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Latest);

    public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
        CancellationToken cancellationToken = default) => WriteAsync(null, null, metadata, snapshot, cancellationToken);

    public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
        TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) =>
        WriteAsync(templateId, expectedEntryVersion, metadata, snapshot, cancellationToken);

    public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(string templateId, long expectedEntryVersion, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        cancellationToken.ThrowIfCancellationRequested();
        if (Failure is not null)
        {
            throw Failure;
        }

        if (ConflictOnDelete || Latest.TemplateId != templateId || Latest.EntryVersion != expectedEntryVersion)
        {
            throw new TemplateLibraryConflictException(templateId, expectedEntryVersion, Latest);
        }

        DeletedTemplateId      = templateId;
        DeletedExpectedVersion = expectedEntryVersion;
        return Task.CompletedTask;
    }

    private async Task<TemplateLibraryDocument> WriteAsync(string? id, long? expected, TemplateEntryMetadata metadata,
        TemplateSnapshot snapshot, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        CapturedMetadata = metadata;
        CapturedSnapshot = snapshot;
        Started.TrySetResult();
        if (PauseWrites)
        {
            await Release.Task.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Failure is not null)
        {
            throw Failure;
        }

        if (id is not null && (Latest.TemplateId != id || Latest.EntryVersion != expected))
        {
            throw new TemplateLibraryConflictException(id, expected!.Value, Latest);
        }

        var templateId = id ?? Guid.NewGuid().ToString("N");
        var document = new TemplateLibraryDocument
        {
            SchemaVersion = 2,
            TemplateId    = templateId,
            Name          = metadata.Name,
            Description   = metadata.Description,
            Tags          = metadata.Tags,
            Category      = metadata.Category,
            Source        = TemplateSourceKind.User,
            ThumbnailId   = metadata.ThumbnailId,
            Origin        = metadata.Origin,
            CurrentRevision = new TemplateRevision
            {
                TemplateId = templateId,
                ContentRevision = id is null
                    ? 1
                    : Latest.CurrentRevision.ContentRevision
                      + (snapshot.ContentHash == Latest.CurrentRevision.Snapshot.ContentHash ? 0 : 1),
                Snapshot = snapshot,
            },
            EntryVersion = id is null ? 1 : Latest.EntryVersion + 1,
            CreatedAt    = id is null ? Latest.CreatedAt.AddDays(1) : Latest.CreatedAt,
            UpdatedAt    = Latest.UpdatedAt.AddDays(1),
        };
        Latest = _serializer.Deserialize(_serializer.Serialize(document));
        AfterCommit?.Invoke();
        return Latest;
    }
}
