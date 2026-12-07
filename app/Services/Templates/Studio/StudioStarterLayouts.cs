using System.Reflection;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>One way to start a new template, matching one template category.</summary>
public sealed record StudioStarterLayout(string Key, TemplateCategory Category);

/// <summary>
/// The starting layouts a new template is made from: one per template category. Each is an ordinary template
/// file built into the application (Services/Templates/Studio/Starters), so it is edited like any template and
/// never appears in the template library.
/// </summary>
public static class StudioStarterLayouts
{
    public const string TopBottom = "top-bottom";
    public const string LeftRight = "left-right";
    public const string Overlay   = "overlay";
    public const string Frame     = "frame";
    public const string Composite = "composite";

    public static IReadOnlyList<StudioStarterLayout> All
    {
        get;
    } =
    [
        new(TopBottom, TemplateCategory.Horizontal),
        new(LeftRight, TemplateCategory.Vertical),
        new(Overlay, TemplateCategory.Overlay),
        new(Composite, TemplateCategory.Composite),
        new(Frame, TemplateCategory.Frame),
    ];

    /// <summary>The template file text of a starter.</summary>
    public static string ReadFile(string key)
    {
        if (All.All(starter => starter.Key != key))
        {
            throw new ArgumentException("Unknown starter layout '" + key + "'.", nameof(key));
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("starters/" + key + ".json")
                           ?? throw new InvalidOperationException("The starter layout '" + key +
                                                                  "' is missing from the application.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static TemplateDefinition Load(TemplateDocumentSerializer serializer, string key) =>
        serializer.DeserializeDefinition(ReadFile(key), "starters/" + key + ".json");
}
