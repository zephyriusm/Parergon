using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryPreviewObjectLocatorTests {
    private static readonly DuRect Canvas = new(0, 0, 1000, 800);

    [Fact]
    public void Shared_nodes_and_bars_resolve_all_appearances_but_scoped_targets_resolve_only_their_placement() {
        var firstText = Box("arbitrary-first-key", new(50, 620, 300, 40));
        var secondText = Box("arbitrary-second-key", new(50, 720, 300, 40));
        var first = Placement("first", Box("root-one", new(0, 600, 1000, 100), firstText));
        var second = Placement("second", Box("root-two", new(0, 700, 1000, 100), secondText));
        var plan = Plan(first, second) with { Occurrences = new Dictionary<string, TemplateOccurrence> {
            ["root-one"] = new("first", "shared-bar", "root"), ["root-two"] = new("second", "shared-bar", "root"),
            [firstText.NodeId] = new("first", "shared-bar", "caption"), [secondText.NodeId] = new("second", "shared-bar", "caption"),
        } };

        Assert.Equal(new[] { firstText.Bounds, secondText.Bounds }, GalleryPreviewObjectLocator.GetRegions(plan, Node("caption")));
        Assert.Equal(secondText.Bounds, Assert.Single(GalleryPreviewObjectLocator.GetRegions(plan, Node("caption", "second"))));
        Assert.Equal(new[] { first.Bounds, second.Bounds }, GalleryPreviewObjectLocator.GetRegions(plan, new InfoBarCapabilityTarget { InfoBarId = "shared-bar" }));
        Assert.Equal(first.Bounds, Assert.Single(GalleryPreviewObjectLocator.GetRegions(plan, new InfoBarCapabilityTarget { InfoBarId = "shared-bar", PlacementId = "first" })));
        Assert.Equal(second.Bounds, Assert.Single(GalleryPreviewObjectLocator.GetRegions(plan, new PlacementCapabilityTarget { PlacementId = "second" })));
        Assert.Empty(GalleryPreviewObjectLocator.GetRegions(plan, Node("caption", "missing")));
    }

    [Fact]
    public void Regions_and_hits_respect_node_placement_canvas_clips_and_inactive_ancestors() {
        var caption = Box("caption-key", new(-20, 770, 200, 100)) with { Clip = new(-10, 775, 200, 70) };
        var hidden = Box("hidden-parent", new(0, 780, 100, 20), Box("hidden-child", new(0, 780, 100, 20))) with { Participates = false };
        var root = Box("root-key", new(-20, 700, 300, 200), caption, hidden);
        var placement = Placement("frame", root) with { Clip = new(-5, 780, 150, 50) };
        var plan = Plan(placement) with { Occurrences = new Dictionary<string, TemplateOccurrence> {
            [root.NodeId] = new("frame", "bar", "root"), [caption.NodeId] = new("frame", "bar", "caption"),
            ["hidden-parent"] = new("frame", "bar", "group"), ["hidden-child"] = new("frame", "bar", "hidden"),
        } };

        Assert.Equal(new DuRect(0, 780, 145, 20), Assert.Single(GalleryPreviewObjectLocator.GetRegions(plan, Node("caption"))));
        Assert.Empty(GalleryPreviewObjectLocator.GetRegions(plan, Node("hidden")));
        Assert.Empty(GalleryPreviewObjectLocator.GetRegions(plan, Node("group")));
        Assert.Equal(Node("caption"), GalleryPreviewObjectLocator.HitTest(plan, [Node("caption"), Node("hidden")], 10, 790));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [Node("caption")], 150, 790));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [Node("hidden")], 10, 790));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [Node("caption")], 10, 770));
    }

    [Fact]
    public void Hit_testing_prefers_deepest_exposed_nodes_then_the_same_nodes_scoped_target() {
        var leaf = Box("leaf-key", new(20, 620, 100, 20));
        var group = Box("group-key", new(10, 610, 300, 60), leaf);
        var root = Box("root-key", new(0, 600, 1000, 100), group);
        var plan = Plan(Placement("frame", root)) with { Occurrences = new Dictionary<string, TemplateOccurrence> {
            [root.NodeId] = new("frame", "bar", "root"), [group.NodeId] = new("frame", "bar", "group"),
            [leaf.NodeId] = new("frame", "bar", "caption"),
        } };
        var scoped = Node("caption", "frame");
        CapabilityTarget[] targets = [new TemplateCapabilityTarget(), new PlacementCapabilityTarget { PlacementId = "frame" },
            new InfoBarCapabilityTarget { InfoBarId = "bar" }, Node("root"), Node("group"), Node("caption"), scoped];

        Assert.Equal(scoped, GalleryPreviewObjectLocator.HitTest(plan, targets, 25, 625));
        Assert.Equal(Node("caption"), GalleryPreviewObjectLocator.HitTest(plan, targets.Except([scoped]), 25, 625));
        Assert.Equal(Node("group"), GalleryPreviewObjectLocator.HitTest(plan, targets, 300, 650));
        Assert.Equal(Node("root"), GalleryPreviewObjectLocator.HitTest(plan, targets, 800, 650));
    }

    [Fact]
    public void Later_placements_win_before_depth_and_later_siblings_win_at_the_same_depth() {
        var overlap = new DuRect(20, 20, 50, 20);
        var behind = Placement("behind", Box("behind-root", new(0, 0, 100, 100),
            Box("behind-group", new(0, 0, 100, 100), Box("behind-leaf", overlap))));
        var front = Placement("front", Box("front-root", new(0, 0, 100, 100), Box("front-first", overlap), Box("front-last", overlap)));
        var plan = Plan(behind, front) with { Occurrences = new Dictionary<string, TemplateOccurrence> {
            ["behind-leaf"] = new("behind", "bar", "behind"), ["front-first"] = new("front", "bar", "first"),
            ["front-last"] = new("front", "bar", "last"),
        } };

        Assert.Equal(Node("last"), GalleryPreviewObjectLocator.HitTest(plan, [Node("behind"), Node("first"), Node("last")], 25, 25));
        Assert.Equal(Node("first"), GalleryPreviewObjectLocator.HitTest(plan, [Node("behind"), Node("first")], 25, 25));
        Assert.Equal(Node("behind"), GalleryPreviewObjectLocator.HitTest(plan, [Node("behind")], 25, 25));
    }

    [Fact]
    public void Canvas_highlights_do_not_make_empty_photo_space_clickable_and_node_keys_are_never_guessed() {
        var plan = Plan(Placement("frame", Box("caption", new(20, 20, 100, 30))));
        Assert.Equal(Canvas, Assert.Single(GalleryPreviewObjectLocator.GetRegions(plan, new TemplateCapabilityTarget())));
        Assert.Empty(GalleryPreviewObjectLocator.GetRegions(plan, Node("caption")));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [new TemplateCapabilityTarget(), Node("caption")], 25, 25));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [new TemplateCapabilityTarget()], 500, 400));
        Assert.Null(GalleryPreviewObjectLocator.HitTest(plan, [new PlacementCapabilityTarget { PlacementId = "frame" }], double.NaN, 25));
    }

    private static NodeCapabilityTarget Node(string id, string? placement = null) => new() { NodeId = id, PlacementId = placement };
    private static LayoutBox Box(string id, DuRect bounds, params LayoutBox[] children) => new(id, bounds, bounds, Canvas, children, []);
    private static ContainerPlacementLayout Placement(string id, LayoutBox root) => new(id, "evaluated-bar-" + id, root.Bounds, Canvas, root, true);
    private static ContainerNativePlan Plan(params ContainerPlacementLayout[] placements) {
        var pixels = new RasterImageSize(1000, 800);
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        return new(new(pixels, pixels), new(Canvas, Canvas, placements, pixels),
            new NativeCompositionPlan(new(pixels, PixelRect.Empty, new(none, none, none, none), []), []));
    }
}
