using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// The validated template plus the resolved editor capability surface. The
/// renderer still consumes only WatermarkTemplate as before.
/// </summary>
public sealed record TemplateLoadResult(
    string TemplatePath,
    WatermarkTemplate Template,
    ResolvedCapabilitySet Capabilities);
