using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDocumentValidator {
    private sealed partial class Validation {
        public void Capabilities(TemplateCapabilities? capabilities, string path) {
            if (capabilities is null) {
                Error(path, "A complete capabilities document is required.");
                return;
            }
            if (capabilities.FormatVersion != 2) Error(path + ".formatVersion", "Only capabilities format version 2 is supported.");
            if (!Array(capabilities.Rules, path + ".rules")) return;
            var declared = new HashSet<(string Kind, string Id, string? Placement, string Property)>();
            var expanded = new HashSet<(string Kind, string Id, string Placement, string Property)>();
            for (var i = 0; i < capabilities.Rules.Length; i++) {
                var rule = capabilities.Rules[i];
                var rulePath = $"{path}.rules[{i}]";
                if (rule is null) { Error(rulePath, "A capability rule is required."); continue; }
                EnumValue(rule.Mode, rulePath + ".mode");
                if (rule.DisplayGroup is not null) Id(rule.DisplayGroup, rulePath + ".displayGroup");
                var targetValid = Target(rule.Target, rule.Property, rulePath + ".target", out var targetKind,
                    out var targetId, out var placementId, out var appearances);
                if (!KnownProperty(rule.Property)) Error(rulePath + ".property", "The property is not in the fixed capability catalog.");
                if (targetValid && KnownProperty(rule.Property)) {
                    if (!declared.Add((targetKind, targetId, placementId, rule.Property))) {
                        Error(rulePath, "The same target/property is declared more than once.");
                    }
                    foreach (var appearance in appearances) {
                        if (!expanded.Add((targetKind, targetId, appearance, rule.Property))) {
                            Error(rulePath, "Capability rules overlap after expanding placement appearances.");
                        }
                    }
                }
                CapabilityConstraints(rule, rulePath);
            }
        }

        private bool Target(CapabilityTarget? target, string? property, string path, out string kind,
            out string id, out string? placementId, out IEnumerable<string> appearances) {
            kind = "";
            id = "";
            placementId = null;
            appearances = [];
            switch (target) {
                case TemplateCapabilityTarget:
                    kind = "template";
                    appearances = [""];
                    if (property is not ("formatting.locale" or "formatting.cameraModelSymbols" or "formatting.onMissing")) {
                        Error(path, "This property cannot target the template.");
                    }
                    return true;
                case PlacementCapabilityTarget placement:
                    kind = "placement";
                    id = placement.PlacementId ?? "";
                    if (!Id(placement.PlacementId, path + ".placementId") || !_placements.TryGetValue(placement.PlacementId, out var placed)) {
                        Error(path + ".placementId", "The target placement does not exist.");
                        return false;
                    }
                    appearances = [""];
                    if (!PlacementProperty(property, placed)) Error(path, "This property is not supported by the target placement kind.");
                    return true;
                case InfoBarCapabilityTarget bar:
                    kind = "infoBar";
                    id = bar.InfoBarId ?? "";
                    placementId = bar.PlacementId;
                    if (!Id(bar.InfoBarId, path + ".infoBarId") || !_bars.ContainsKey(bar.InfoBarId)) {
                        Error(path + ".infoBarId", "The target InfoBar does not exist.");
                        return false;
                    }
                    if (!StyleProperty(property)) Error(path, "Only text style properties may target an InfoBar.");
                    appearances = Appearances(bar.InfoBarId, bar.PlacementId, path);
                    return true;
                case NodeCapabilityTarget node:
                    kind = "node";
                    id = node.NodeId ?? "";
                    placementId = node.PlacementId;
                    if (!Id(node.NodeId, path + ".nodeId") || !_nodes.TryGetValue(node.NodeId, out var entry)) {
                        Error(path + ".nodeId", "The target node does not exist.");
                        return false;
                    }
                    if (!NodeProperty(property, entry)) Error(path, "This property is not supported by the target node kind or root.");
                    appearances = Appearances(entry.InfoBarId, node.PlacementId, path);
                    return true;
                default:
                    Error(path, "A typed template, InfoBar, placement, or node target is required.");
                    return false;
            }
        }

        private IEnumerable<string> Appearances(string infoBarId, string? placementId, string path) {
            if (placementId is null) {
                return _placements.Values.Where(p => string.Equals(p.InfoBarId, infoBarId, StringComparison.Ordinal))
                    .Select(p => p.PlacementId);
            }
            if (!Id(placementId, path + ".placementId")
                || !_placements.TryGetValue(placementId, out var placement)
                || !string.Equals(placement.InfoBarId, infoBarId, StringComparison.Ordinal)) {
                Error(path + ".placementId", "The target is not owned by the InfoBar referenced by this placement.");
                return [];
            }
            return [placementId];
        }

        private static bool StyleProperty(string? property) => property is "text.font.familyId" or "text.font.weight"
            or "text.font.slant" or "text.font.fallbackFamilyIds" or "text.fontSize" or "text.lineHeight" or "text.foreground" or "text.align";

        private static bool NodeProperty(string? property, NodeEntry entry) => property switch {
            "text.content" => entry.Node is TextNode,
            "node.enabled" => true,
            "node.size.width" or "node.size.height" => !entry.IsRoot,
            "graphic.source" => entry.Node is LogoNode,
            "graphic.assetId" => entry.Node is IconNode,
            "graphic.tint" or "graphic.opacity" => entry.Node is LogoNode or IconNode,
            "container.padding" or "container.background" or "container.border" or "container.radius" => entry.Node is ContainerNode,
            "stack.gap" or "stack.separator" or "stack.direction" or "stack.crossAlign" => entry.Node is ContainerNode { Layout: StackLayout },
            _ => StyleProperty(property),
        };

        private static bool PlacementProperty(string? property, InfoBarPlacement placement) => property switch {
            "placement.thickness" => placement is FramePlacement,
            "placement.width" or "placement.height" or "placement.anchor" or "placement.offset" or "placement.reference" or "placement.clip" => placement is OverlayPlacement,
            "placement.inset" or "placement.emptyBehavior" => true,
            _ => false,
        };

        private static bool KnownProperty(string? property) => StyleProperty(property) || property is "text.content"
            or "node.enabled" or "node.size.width" or "node.size.height"
            or "graphic.source" or "graphic.assetId" or "graphic.tint" or "graphic.opacity"
            or "container.padding" or "container.background" or "container.border" or "container.radius"
            or "stack.gap" or "stack.separator" or "stack.direction" or "stack.crossAlign" or "placement.thickness"
            or "placement.width" or "placement.height" or "placement.anchor" or "placement.offset"
            or "placement.reference" or "placement.clip" or "placement.inset" or "placement.emptyBehavior"
            or "formatting.locale" or "formatting.cameraModelSymbols" or "formatting.onMissing";

        private static bool NumericProperty(string? property) => property is "text.font.weight" or "text.lineHeight"
            or "graphic.opacity" or "container.radius" or "stack.gap";

        private void CapabilityConstraints(CapabilityRule rule, string path) {
            if (rule.Range is not null) {
                if (!NumericProperty(rule.Property)) Error(path + ".range", "A scalar range is only valid for numeric properties.");
                Range(rule.Range, path + ".range", rule.Property);
            }
            if (Array(rule.AllowedUnits, path + ".allowedUnits")) {
                var units = new HashSet<FontSizeUnit>();
                for (var i = 0; i < rule.AllowedUnits.Length; i++) {
                    EnumValue(rule.AllowedUnits[i], $"{path}.allowedUnits[{i}]");
                    if (!units.Add(rule.AllowedUnits[i])) Error($"{path}.allowedUnits[{i}]", "The font size unit is duplicated.");
                }
                if (rule.AllowedUnits.Length > 0 && rule.Property != "text.fontSize") {
                    Error(path + ".allowedUnits", "Only FontSize capabilities declare allowedUnits.");
                }
            }
            if (rule.Ranges is { } ranges) {
                if (rule.Property != "text.fontSize") Error(path + ".ranges", "Per-unit ranges are only valid for FontSize.");
                if (ranges.Du is not null) FontRange(ranges.Du, FontSizeUnit.Du, rule.AllowedUnits, path + ".ranges.du");
                if (ranges.Pt is not null) FontRange(ranges.Pt, FontSizeUnit.Pt, rule.AllowedUnits, path + ".ranges.pt");
                if (ranges.Du is null && ranges.Pt is null) Error(path + ".ranges", "A ranges object must declare at least one unit range.");
            }
            if (!Array(rule.AllowedValues, path + ".allowedValues")) return;
            var checkedValues = new List<JsonElement>();
            for (var i = 0; i < rule.AllowedValues.Length; i++) {
                var value = rule.AllowedValues[i];
                var valuePath = $"{path}.allowedValues[{i}]";
                if (!JsonValue(value, valuePath)) continue;
                AllowedValue(value, rule.Property, valuePath);
                foreach (var previous in checkedValues) {
                    if (JsonElement.DeepEquals(previous, value)) {
                        Error(valuePath, "An allowed value is duplicated.");
                        break;
                    }
                }
                checkedValues.Add(value);
                if (rule.Range is { } range && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var scalar)) {
                    InRange(scalar, range, valuePath);
                }
                if (rule.Property == "text.fontSize" && value.ValueKind == JsonValueKind.Object
                    && value.TryGetProperty("value", out var magnitude) && magnitude.ValueKind == JsonValueKind.Number
                    && magnitude.TryGetDouble(out var fontSize)
                    && value.TryGetProperty("unit", out var unit) && unit.ValueKind == JsonValueKind.String) {
                    var fontUnit = unit.GetString() == "du" ? FontSizeUnit.Du : FontSizeUnit.Pt;
                    if (!rule.AllowedUnits.IsDefaultOrEmpty && !rule.AllowedUnits.Contains(fontUnit)) {
                        Error(valuePath + ".unit", "The allowed value uses a disallowed font size unit.");
                    }
                    var unitRange = fontUnit == FontSizeUnit.Du ? rule.Ranges?.Du : rule.Ranges?.Pt;
                    if (unitRange is not null) InRange(fontSize, unitRange, valuePath + ".value");
                }
            }
        }

        private void Range(NumericRange range, string path, string? property) {
            if (range.Min is null && range.Max is null) Error(path, "A range must declare at least one bound.");
            if (range.Min is { } min) NumericBound(min, path + ".min", property);
            if (range.Max is { } max) NumericBound(max, path + ".max", property);
            if (range.Min > range.Max) Error(path, "The minimum exceeds the maximum.");
        }

        private void NumericBound(double value, string path, string? property) {
            if (property == "text.font.weight") {
                if (!double.IsFinite(value) || value < 1 || value > 1000 || value != Math.Truncate(value)) {
                    Error(path, "Font weight bounds must be integers from 1 to 1000.");
                }
            } else if (property == "graphic.opacity") UnitInterval(value, path);
            else if (property is "text.fontSize" or "text.lineHeight") Positive(value, path);
            else Nonnegative(value, path);
        }

        private void FontRange(NumericRange range, FontSizeUnit unit, ImmutableArray<FontSizeUnit> allowed, string path) {
            Range(range, path, "text.fontSize");
            if (!allowed.IsDefaultOrEmpty && !allowed.Contains(unit)) Error(path, "A unit range cannot describe a disallowed unit.");
        }

        private void InRange(double value, NumericRange range, string path) {
            if ((range.Min is { } min && value < min) || (range.Max is { } max && value > max)) {
                Error(path, "The allowed value lies outside the capability range.");
            }
        }

        private bool JsonValue(JsonElement element, string path) {
            try {
                using var document = TemplateJsonGuard.Parse(element.GetRawText());
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException) {
                Error(path, "A valid detached JSON value is required: " + exception.Message);
                return false;
            }
            var before = Errors.Count;
            var pending = new Stack<(JsonElement Value, string Path)>();
            pending.Push((element, path));
            while (pending.TryPop(out var item)) {
                switch (item.Value.ValueKind) {
                    case JsonValueKind.Object:
                        var names = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var property in item.Value.EnumerateObject()) {
                            if (!names.Add(property.Name)) Error(item.Path + "." + property.Name, "JSON properties cannot be repeated.");
                            Unicode(property.Name, item.Path);
                            pending.Push((property.Value, item.Path + "." + property.Name));
                        }
                        break;
                    case JsonValueKind.Array:
                        var i = 0;
                        foreach (var child in item.Value.EnumerateArray()) pending.Push((child, $"{item.Path}[{i++}]"));
                        break;
                    case JsonValueKind.String: Unicode(item.Value.GetString(), item.Path); break;
                    case JsonValueKind.Number:
                        if (!item.Value.TryGetDouble(out var number) || !double.IsFinite(number)) Error(item.Path, "A finite numeric value is required.");
                        break;
                    case JsonValueKind.True or JsonValueKind.False: break;
                    default: Error(item.Path, "Null and undefined are not typed capability values."); break;
                }
            }
            return before == Errors.Count;
        }

        private void AllowedValue(JsonElement value, string? property, string path) {
            if (StyleProperty(property) && value.ValueKind == JsonValueKind.Object
                && value.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String && mode.GetString() == "inherit") {
                if (value.EnumerateObject().Count() != 1) Error(path, "An inherit marker cannot carry other values.");
                return;
            }
            switch (property) {
                case "text.content": Read<DesignTextContent>(value, path, Content); break;
                case "text.font.familyId" or "graphic.assetId": Read<string>(value, path, ResourceId); break;
                case "text.font.weight": Read<int>(value, path, (weight, p) => NumericBound(weight, p, property)); break;
                case "text.font.slant": Read<FontSlant>(value, path, EnumValue); break;
                case "text.font.fallbackFamilyIds": Read<ImmutableArray<string>>(value, path, ResourceIds); break;
                case "text.fontSize": Read<DesignFontSize>(value, path, FontSize); break;
                case "text.lineHeight": Read<LineHeight>(value, path, LineHeight); break;
                case "text.foreground": Read<ForegroundSpec>(value, path, Foreground); break;
                case "text.align": Read<TextAlignment>(value, path, EnumValue); break;
                case "node.enabled" or "formatting.cameraModelSymbols": Read<bool>(value, path, (_, _) => { }); break;
                case "node.size.width" or "node.size.height" or "placement.width" or "placement.height":
                    Read<AxisSize>(value, path, (axis, p) => Axis(axis, p)); break;
                case "placement.thickness": Read<AxisSize>(value, path, (axis, p) => Axis(axis, p, photoOnly: true, allowFill: false)); break;
                case "graphic.source": Read<LogoSourceSpec>(value, path, LogoSource); break;
                case "graphic.tint": Read<GraphicTint>(value, path, Tint); break;
                case "graphic.opacity": Read<double>(value, path, UnitInterval); break;
                case "container.padding" or "placement.inset": Read<Insets>(value, path, Insets); break;
                case "container.background": Read<BackgroundSpec>(value, path, Background); break;
                case "container.border": Read<ContainerBorder>(value, path, Border); break;
                case "container.radius" or "stack.gap": Read<double>(value, path, Nonnegative); break;
                case "stack.separator": Read<SeparatorSpec>(value, path, Separator); break;
                case "stack.direction": Read<StackDirection>(value, path, EnumValue); break;
                case "stack.crossAlign": Read<CrossAlignment>(value, path, EnumValue); break;
                case "placement.anchor": Read<OverlayAnchor>(value, path, EnumValue); break;
                case "placement.offset": Read<DesignOffset>(value, path, Offset); break;
                case "placement.reference": Read<OverlayReference>(value, path, (reference, p) => OverlayReference(reference, p, requireExisting: true)); break;
                case "placement.clip": Read<OverlayClip>(value, path, EnumValue); break;
                case "placement.emptyBehavior": Read<EmptyBehavior>(value, path, EnumValue); break;
                case "formatting.locale": Read<string>(value, path, Locale); break;
                case "formatting.onMissing": Read<MissingValuePolicy>(value, path, Missing); break;
            }
        }

        private void Read<T>(JsonElement value, string path, Action<T, string> validate) {
            try {
                var typed = value.Deserialize<T>(TemplateDocumentSerializer.Options);
                if (typed is null) Error(path, "A typed value is required.");
                else validate(typed, path);
            }
            catch (JsonException exception) {
                Error(path, "The capability value does not match the property type: " + exception.Message);
            }
        }
    }
}
