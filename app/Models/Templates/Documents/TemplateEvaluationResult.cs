using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>One evaluated appearance; no resolved value is written back to the published snapshot.</summary>
public sealed record TemplateOccurrence(string PlacementId, string InfoBarId, string NodeId);

public sealed record TemplateAutomaticForeground(ContrastReference Reference, string PlacementId);

public sealed record TemplateEvaluationResult(
    ContainerPaintDocument Document,
    IReadOnlyDictionary<string, TemplateAutomaticForeground> AutomaticForegrounds,
    IReadOnlyDictionary<string, TemplateOccurrence> Occurrences);
