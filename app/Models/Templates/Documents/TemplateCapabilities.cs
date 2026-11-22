using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>
/// The fields Gallery offers for one design. It is derived by <see cref="TemplateCapabilityCatalog"/>
/// and never stored: a template does not declare what may be edited.
/// </summary>
public sealed record TemplateCapabilities
{
    public required ImmutableArray<CapabilityRule> Rules
    {
        get;
        init;
    }
}

public enum CapabilityMode
{
    Editable,
    Readonly,
    Hidden
}

public sealed record CapabilityRule
{
    public required CapabilityTarget Target
    {
        get;
        init;
    }

    public required string Property
    {
        get;
        init;
    }

    public required CapabilityMode Mode
    {
        get;
        init;
    }

    public string? DisplayGroup
    {
        get;
        init;
    }

    /// <summary>Values are interpreted by the fixed property catalog and detached when a snapshot is captured.</summary>
    public ImmutableArray<JsonElement> AllowedValues
    {
        get;
        init;
    } = [];

    public NumericRange? Range
    {
        get;
        init;
    }
}

public sealed record NumericRange
{
    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TemplateCapabilityTarget), "template")]
[JsonDerivedType(typeof(InfoBarCapabilityTarget), "infoBar")]
[JsonDerivedType(typeof(NodeCapabilityTarget), "node")]
public abstract record CapabilityTarget;

public sealed record TemplateCapabilityTarget : CapabilityTarget;

/// <summary>Targets an InfoBar's text defaults and its own position and size properties.</summary>
public sealed record InfoBarCapabilityTarget : CapabilityTarget
{
    public required string InfoBarId
    {
        get;
        init;
    }
}

public sealed record NodeCapabilityTarget : CapabilityTarget
{
    public required string NodeId
    {
        get;
        init;
    }
}
