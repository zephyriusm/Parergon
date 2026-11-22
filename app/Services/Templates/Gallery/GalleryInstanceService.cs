using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Gallery;

/// <summary>Edits fixed-schema fields without consulting the live library or application defaults.</summary>
public sealed partial class GalleryInstanceService(TemplateDocumentSerializer serializer)
{
    private readonly TemplateDocumentSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    public GalleryWatermarkInstance Apply(TemplateLibraryDocument document, string photoId)
    {
        ValidatePhotoId(photoId);
        var captured = _serializer.Deserialize(_serializer.Serialize(document));
        return new(photoId, captured.CurrentRevision.Snapshot,
            new TemplateOrigin
            {
                TemplateId = captured.TemplateId, ContentRevision = captured.CurrentRevision.ContentRevision,
            }, TemplateEntryMetadata.FromDocument(captured));
    }

    public IReadOnlyList<GalleryEditableField> GetFields(GalleryWatermarkInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return Fields(instance.Snapshot).Where(field => field.Rule.Mode != CapabilityMode.Hidden).ToArray();
    }

    public GalleryOverrideValue GetDeclaredValue(GalleryWatermarkInstance instance, CapabilityTarget target,
        string property)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var key = new GalleryFieldKey(target, property);
        var field = Fields(instance.Snapshot)
                        .SingleOrDefault(item => new GalleryFieldKey(item.Target, item.Rule.Property) == key)
                    ?? throw new InvalidOperationException("The target/property is not declared by this snapshot.");
        if (field.Rule.Mode == CapabilityMode.Hidden)
        {
            throw new InvalidOperationException("The field is hidden.");
        }

        lock (GalleryWatermarkInstance.StateGate)
        {
            return instance.Overrides.FirstOrDefault(item => item.Key == key)?.Value
                   ?? Declared(instance.Snapshot.Definition, target, property);
        }
    }

    public GalleryInstanceCandidate CaptureCandidate(GalleryWatermarkInstance instance,
        IEnumerable<GalleryFieldOverride> edits, IEnumerable<GalleryFieldKey>? resets = null)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(edits);
        lock (GalleryWatermarkInstance.StateGate)
        {
            var fields = Fields(instance.Snapshot)
                .ToDictionary(field => new GalleryFieldKey(field.Target, field.Rule.Property));
            var pending = instance.Overrides.ToDictionary(item => item.Key);
            var written = new HashSet<GalleryFieldKey>();
            foreach (var reset in resets ?? [])
            {
                EnsureWritable(fields, reset);
                if (!written.Add(reset))
                {
                    throw new InvalidOperationException("A target/property occurs more than once in the command.");
                }

                pending.Remove(reset);
            }

            foreach (var edit in edits)
            {
                ArgumentNullException.ThrowIfNull(edit);
                EnsureWritable(fields, edit.Key);
                if (!written.Add(edit.Key))
                {
                    throw new InvalidOperationException("A target/property occurs more than once in the command.");
                }

                var captured = Capture(edit);
                ValidateValue(fields[edit.Key].Rule, captured);
                pending[edit.Key] = captured;
            }

            var overrides = pending.Values.OrderBy(item => Key(item.Key), StringComparer.Ordinal).ToImmutableArray();
            var changed   = !SameOverrides(instance.Overrides, overrides);
            return new(instance.InstanceId, instance.EditRevision, overrides,
                Materialize(instance.Snapshot, overrides), changed);
        }
    }

    public void Commit(GalleryWatermarkInstance instance, GalleryInstanceCandidate candidate) =>
        CommitBatch([(instance, candidate)]);

    public void CommitBatch(
        IEnumerable<(GalleryWatermarkInstance Instance, GalleryInstanceCandidate Candidate)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var captured = candidates.ToArray();
        lock (GalleryWatermarkInstance.StateGate)
        {
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (instance, candidate) in captured)
            {
                ArgumentNullException.ThrowIfNull(instance);
                ArgumentNullException.ThrowIfNull(candidate);
                if (!identities.Add(instance.InstanceId))
                {
                    throw new InvalidOperationException("A batch cannot contain the same instance twice.");
                }

                if (candidate.InstanceId != instance.InstanceId || candidate.ExpectedRevision != instance.EditRevision)
                {
                    throw new InvalidOperationException(
                        "The Gallery instance changed after this command was captured.");
                }

                if (candidate.Changed && instance.EditRevision == long.MaxValue)
                {
                    throw new OverflowException("The instance edit revision is exhausted.");
                }
            }

            foreach (var (instance, candidate) in captured)
            {
                instance.Publish(candidate.Overrides, candidate.Changed);
            }
        }
    }

    public GalleryMaterialization Materialize(GalleryWatermarkInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (GalleryWatermarkInstance.StateGate)
        {
            return Materialize(instance.Snapshot, instance.Overrides);
        }
    }

    public StudioDraft CreateDraft(GalleryWatermarkInstance instance)
    {
        var materialized = Materialize(instance);
        return StudioDraft.Create(materialized.Snapshot,
            instance.Metadata with { Origin = instance.Source with { InstanceId = instance.InstanceId } },
            instance.Source with { InstanceId = instance.InstanceId }, _serializer);
    }

    private static IEnumerable<GalleryEditableField> Fields(TemplateSnapshot snapshot) =>
        snapshot.Capabilities.Rules.Select(rule => new GalleryEditableField(rule.Target, rule));

    private static IEnumerable<DesignNode> Flatten(DesignNode node)
    {
        yield return node;
        if (node is not ContainerNode container)
        {
            yield break;
        }

        foreach (var slot in container.Children)
        {
            foreach (var child in Flatten(slot.Node))
            {
                yield return child;
            }
        }
    }

    private static void EnsureWritable(IReadOnlyDictionary<GalleryFieldKey, GalleryEditableField> fields,
        GalleryFieldKey key)
    {
        if (!fields.TryGetValue(key, out var field) || field.Rule.Mode != CapabilityMode.Editable)
        {
            throw new InvalidOperationException("The snapshot does not allow editing this target/property.");
        }
    }

    /// <summary>
    /// Checks the limits Gallery itself places on a field. Whether the value is a valid design value is
    /// decided when the candidate is materialized into a complete, validated snapshot.
    /// </summary>
    private static void ValidateValue(CapabilityRule rule, GalleryFieldOverride edit)
    {
        switch (edit.Value)
        {
            case GalleryValue<double> number when rule.Range is { } range:
                InRange(number.Value, range);
                break;
            case GalleryValue<int> number when rule.Range is { } range:
                InRange(number.Value, range);
                break;
        }

        static void InRange(double value, NumericRange range)
        {
            if ((range.Min is { } min && value < min) || (range.Max is { } max && value > max))
            {
                throw new JsonException("The field value lies outside the range Gallery offers.");
            }
        }
    }

    private static bool SameOverrides(ImmutableArray<GalleryFieldOverride> left,
        ImmutableArray<GalleryFieldOverride> right) =>
        left.Length == right.Length && left.All(item => right.Any(other => item.Key == other.Key
                                                                           && JsonElement.DeepEquals(
                                                                               Element(item.Value, item.Property),
                                                                               Element(other.Value, other.Property))));

    private static string Key(GalleryFieldKey key) =>
        JsonSerializer.Serialize(key.Target, TemplateDocumentSerializer.Options) + "/" + key.Property;
}
