using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 2: the template grid, copies of built-in templates and the recorded source template.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioTemplateEntryTests
{
    [Fact]
    public async Task A_built_in_template_opens_as_a_clean_copy_whose_first_save_prompts_and_allows_the_suggested_name()
    {
        var       builtIn    = StudioTestFixtures.Document(builtIn: true);
        var       repository = new ControlledStudioRepository(builtIn);
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);

        await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
        var draft = workspace.ActiveDraft!;
        Assert.True(draft.IsCopy);
        Assert.Equal("Camera copy", draft.Metadata.Name);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal("Unsaved copy", workspace.DraftStateText);
        Assert.Equal("Based on Camera", workspace.BasedOnText);
        Assert.False(workspace.ShowsStartPage);

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        Assert.Equal("Save template", workspace.NamingDialogTitle);
        Assert.Equal("Camera copy", workspace.SaveName);
        Assert.Equal(0, repository.Calls);

        await workspace.ConfirmNameCommand.ExecuteAsync(null);
        Assert.False(workspace.IsNamingDialogOpen);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal(1, repository.Calls);
        var origin = Assert.IsType<TemplateOrigin>(repository.CapturedMetadata!.Origin);
        Assert.Equal(builtIn.TemplateId, origin.TemplateId);
        Assert.Equal("Camera", origin.TemplateName);
        Assert.Equal(3, origin.ContentRevision);
        Assert.Equal("Camera copy", repository.Latest.Name);
        Assert.Equal(repository.Latest.TemplateId, draft.SaveTarget!.TemplateId);
        // The saved copy still reads as based on its source.
        Assert.Equal("Based on Camera", workspace.BasedOnText);

        workspace.MetadataDescription = "Saved again";
        Assert.True(workspace.TryApplyInputs());
        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.False(workspace.IsNamingDialogOpen);
        Assert.Equal(2, repository.Calls);
    }

    [Fact]
    public async Task Closing_an_untouched_copy_asks_nothing_and_writes_nothing()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document(builtIn: true));
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        await workspace.OpenTemplateCommand.ExecuteAsync(workspace.LibraryEntries[0]);

        workspace.CloseDraftCommand.Execute(null);
        Assert.False(workspace.IsDraftChangeConfirmationOpen);
        Assert.False(workspace.HasDraft);
        Assert.True(workspace.ShowsStartPage);
        Assert.Equal(0, repository.Calls);
    }

    [Fact]
    public async Task A_user_template_opens_in_place_and_create_from_this_starts_a_copy()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        var entry = workspace.LibraryEntries[0];

        await workspace.OpenTemplateCommand.ExecuteAsync(entry);
        Assert.False(workspace.ActiveDraft!.IsCopy);
        Assert.Equal(entry.TemplateId, workspace.ActiveDraft.SaveTarget!.TemplateId);
        Assert.Equal("", workspace.BasedOnText);

        workspace.CloseDraftCommand.Execute(null);
        await workspace.DeriveTemplateCommand.ExecuteAsync(entry);
        Assert.True(workspace.ActiveDraft!.IsCopy);
        Assert.Null(workspace.ActiveDraft.SaveTarget);
        Assert.Equal("Based on Camera v3", workspace.BasedOnText);
    }

    [Fact]
    public async Task Duplicate_writes_a_based_on_copy_into_my_templates()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document(builtIn: true));
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Empty(workspace.MyTemplates);

        await workspace.DuplicateTemplateCommand.ExecuteAsync(workspace.LibraryEntries[0]);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.False(workspace.HasDraft);
        var card = Assert.Single(workspace.MyTemplates);
        Assert.Equal("Camera copy", card.Entry.Name);
        Assert.Equal("builtin.classic-camera", card.Entry.Document.Origin!.TemplateId);
        Assert.Contains("Based on Camera", card.DetailLabel);
    }

    [Fact]
    public void The_grid_lists_my_templates_newest_first_then_built_in_ones_and_search_narrows_both()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       basis     = StudioTestFixtures.Document();

        StudioLibraryEntryViewModel Entry(string name, int day, bool builtIn) => new(basis with
        {
            TemplateId = builtIn ? "builtin." + name.ToLowerInvariant() : Guid.NewGuid().ToString("N"),
            Name = name,
            Source = builtIn ? TemplateSourceKind.BuiltIn : TemplateSourceKind.User,
            UpdatedAt = basis.CreatedAt.AddDays(day),
        });

        foreach (var entry in new[] { Entry("Older", 1, false), Entry("Newer", 5, false), Entry("Classic", 0, true) })
        {
            workspace.LibraryEntries.Add(entry);
        }

        Assert.Equal(["Newer", "Older"], workspace.MyTemplates.Select(card => card.Entry.Name));
        Assert.Equal(["Classic"], workspace.BuiltInTemplates.Select(card => card.Entry.Name));
        Assert.True(workspace.ShowsStartPage);

        workspace.TemplateSearchText = "old";
        Assert.Equal(["Older"], workspace.MyTemplates.Select(card => card.Entry.Name));
        Assert.Empty(workspace.BuiltInTemplates);
        workspace.TemplateSearchText = "nothing like it";
        Assert.True(workspace.HasNoTemplateMatches);
    }

    [Fact]
    public Task Starter_layouts_follow_category_filter_search_text_and_culture_changes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var originalCurrentUiCulture              = CultureInfo.CurrentUICulture;
            var originalDefaultThreadCurrentUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
            var localization                          = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
            var serializer = new TemplateDocumentSerializer();
            using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(serializer), serializer, localization);
            try
            {
                Assert.Equal(StudioStarterLayouts.All.Select(starter => starter.Key),
                    workspace.FilteredStarterOptions.Select(option => option.Key));
                Assert.True(workspace.HasFilteredStarterOptions);
                Assert.False(workspace.HasNoTemplateMatches);

                // 1. 切换分类筛选仅缩小 FilteredStarterOptions，不影响全量 StarterOptions。
                workspace.TemplateFilters.Single(filter => filter.Category == TemplateCategory.Vertical)
                    .SelectCommand.Execute(null);
                Assert.Equal([StudioStarterLayouts.LeftRight],
                    workspace.FilteredStarterOptions.Select(option => option.Key));
                Assert.Equal(5, workspace.StarterOptions.Count);

                workspace.TemplateFilters[0].SelectCommand.Execute(null);
                Assert.Equal(5, workspace.FilteredStarterOptions.Count);

                // 2. 搜索框按名称与描述（含多词与大小写不敏感）过滤起始布局，并与分类筛选取交集。
                workspace.TemplateSearchText = "SIDE bars";
                Assert.Equal([StudioStarterLayouts.LeftRight],
                    workspace.FilteredStarterOptions.Select(option => option.Key));

                workspace.TemplateSearchText = "corner";
                Assert.Equal([StudioStarterLayouts.Overlay],
                    workspace.FilteredStarterOptions.Select(option => option.Key));

                workspace.TemplateFilters.Single(filter => filter.Category == TemplateCategory.Vertical)
                    .SelectCommand.Execute(null);
                Assert.Empty(workspace.FilteredStarterOptions);
                Assert.False(workspace.HasFilteredStarterOptions);
                Assert.True(workspace.HasNoTemplateMatches);

                // 3. 仅起始布局命中时，不显示“没有匹配的模板”。
                workspace.LibraryEntries.Add(
                    new StudioLibraryEntryViewModel(StudioTestFixtures.Document(builtIn: true)));
                workspace.TemplateFilters[0].SelectCommand.Execute(null);
                workspace.TemplateSearchText = "white border";
                Assert.Equal([StudioStarterLayouts.Frame],
                    workspace.FilteredStarterOptions.Select(option => option.Key));
                Assert.Empty(workspace.MyTemplates);
                Assert.Empty(workspace.BuiltInTemplates);
                Assert.True(workspace.HasFilteredStarterOptions);
                Assert.False(workspace.HasNoTemplateMatches);

                workspace.TemplateSearchText = "nothing like it";
                Assert.False(workspace.HasFilteredStarterOptions);
                Assert.True(workspace.HasNoTemplateMatches);

                // 4. 切换语言后，起始布局的本地化标签刷新并按新语言重新匹配搜索词。
                workspace.TemplateSearchText = "";
                localization.SetCulture("zh-CN");
                Assert.Equal("左右栏",
                    workspace.StarterOptions.Single(option => option.Key == StudioStarterLayouts.LeftRight).Label);
                workspace.TemplateSearchText = "左右栏";
                Assert.Equal([StudioStarterLayouts.LeftRight],
                    workspace.FilteredStarterOptions.Select(option => option.Key));
            }
            finally
            {
                localization.SetCulture(originalCurrentUiCulture.Name);
                CultureInfo.DefaultThreadCurrentUICulture = originalDefaultThreadCurrentUiCulture;
                CultureInfo.CurrentUICulture              = originalCurrentUiCulture;
            }
        });

    [Fact]
    public async Task Saving_a_user_template_renders_its_thumbnail_on_the_sample_and_a_failure_is_silent()
    {
        var directory = Path.Combine(Path.GetTempPath(), "parergon-thumbs-" + Guid.NewGuid().ToString("N"));
        var sample    = Path.Combine(directory, "sample.png");
        Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(sample, [0], TestContext.Current.CancellationToken);
        try
        {
            var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
            var previews   = new RecordingPreviews();
            var serializer = new TemplateDocumentSerializer();
            using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(serializer), serializer,
                new LocalizationService("en-US", preferencePath: null),
                previews, samplePhoto: new StudioSamplePhoto { Path = sample },
                thumbnails: new UserTemplateThumbnailStore(Path.Combine(directory, "thumbs")));
            workspace.OpenDraft(StudioDraft.FromLibrary(repository.Latest));
            workspace.MetadataDescription = "Changed";
            await workspace.SaveCommand.ExecuteAsync(null);
            await workspace.ThumbnailWork;

            Assert.False(workspace.HasError, workspace.ErrorMessage);
            var request = Assert.Single(previews.Requests, item => item.LongEdge == 480);
            Assert.Equal(Path.GetFullPath(sample), Path.GetFullPath(request.Path));
            Assert.Equal("ILCE-7M4", request.Metadata!.CameraModel);
            Assert.False(File.Exists(Path.Combine(directory, "thumbs", repository.Latest.TemplateId + ".png")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void An_origin_name_needs_the_source_id()
    {
        var document = StudioTestFixtures.Document() with
        {
            Origin = new TemplateOrigin { DraftId = Guid.NewGuid().ToString("N"), TemplateName = "Orphan" }
        };
        var serializer = new TemplateDocumentSerializer();
        Assert.ThrowsAny<Exception>(() => serializer.Serialize(document));
        var named = StudioTestFixtures.Document() with
        {
            Origin = new TemplateOrigin
            {
                TemplateId = "classic_camera", TemplateName = "Classic", ContentRevision = 6
            }
        };
        Assert.Equal("Classic", serializer.Deserialize(serializer.Serialize(named)).Origin!.TemplateName);
    }

    [Fact]
    public async Task Saving_an_untitled_new_template_prompts_for_a_name_and_then_saves_under_that_name()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        workspace.NewCommand.Execute(null);
        Assert.Equal("Untitled template", workspace.DraftDisplayName);
        Assert.Null(workspace.ActiveDraft!.SaveTarget);

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        Assert.Equal("Save template", workspace.NamingDialogTitle);
        Assert.Equal("Untitled template", workspace.SaveName);
        Assert.Equal(0, repository.Calls);

        workspace.SaveName = "My clean frame";
        await workspace.ConfirmNameCommand.ExecuteAsync(null);
        Assert.False(workspace.IsNamingDialogOpen);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal(1, repository.Calls);
        Assert.Equal("My clean frame", repository.Latest.Name);
        Assert.Equal("My clean frame", workspace.DraftDisplayName);
        Assert.Equal(repository.Latest.TemplateId, workspace.ActiveDraft.SaveTarget!.TemplateId);
        Assert.False(workspace.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Renaming_an_unsaved_draft_away_and_back_to_its_generated_name_still_prompts_on_save(
        bool copyFromBuiltIn)
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document(builtIn: true));
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);

        string initialName;
        if (copyFromBuiltIn)
        {
            await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
            initialName = "Camera copy";
        }
        else
        {
            workspace.NewCommand.Execute(null);
            initialName = "Untitled template";
        }

        Assert.Equal(initialName, workspace.DraftDisplayName);

        // Manually rename away and then change back to the generated name.
        workspace.MetadataName = "Custom draft";
        Assert.True(workspace.TryApplyInputs());
        workspace.MetadataName = initialName;
        Assert.True(workspace.TryApplyInputs());

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        Assert.Equal(initialName, workspace.SaveName);
        Assert.Equal(0, repository.Calls);
        workspace.CancelDialogCommand.Execute(null);

        // Rename away and undo back to the generated name.
        workspace.MetadataName = "Temporary name";
        Assert.True(workspace.TryApplyInputs());
        Assert.True(workspace.UndoCommand.CanExecute(null));
        workspace.UndoCommand.Execute(null);
        Assert.Equal(initialName, workspace.DraftDisplayName);

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        Assert.Equal(initialName, workspace.SaveName);
        Assert.Equal(0, repository.Calls);
    }

    [Fact]
    public async Task A_copy_with_a_custom_name_skips_the_naming_prompt_on_save()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document(builtIn: true));
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));

        workspace.MetadataName = "My camera";
        Assert.True(workspace.TryApplyInputs());

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.False(workspace.IsNamingDialogOpen);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal(1, repository.Calls);
        Assert.Equal("My camera", repository.Latest.Name);
    }

    [Fact]
    public async Task A_photo_effect_draft_keeping_its_initial_name_prompts_on_save_and_accepts_prefilled_name()
    {
        var       source     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(source);
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        var       origin     = new TemplateOrigin { InstanceId = "source-photo-instance" };
        var draft = StudioDraft.Create(source.CurrentRevision.Snapshot,
            TemplateEntryMetadata.FromDocument(source) with { Origin = origin }, origin);
        workspace.OpenDraft(draft);
        Assert.Equal("Camera", workspace.DraftDisplayName);

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        Assert.Equal("Camera", workspace.SaveName);
        Assert.Equal(0, repository.Calls);

        await workspace.ConfirmNameCommand.ExecuteAsync(null);
        Assert.False(workspace.IsNamingDialogOpen);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal(1, repository.Calls);
        Assert.Equal("Camera", repository.Latest.Name);
        Assert.Equal("source-photo-instance", repository.CapturedMetadata!.Origin!.InstanceId);
    }

    [Fact]
    public async Task Delete_current_template_is_locked_for_built_in_and_unsaved_drafts_until_saved()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document(builtIn: true));
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.False(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
        Assert.Equal("", workspace.DeleteCurrentTemplateToolTip);

        // 内置模板打开为副本，应提示内置模板与未保存副本不可删除并置灰。
        await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
        Assert.False(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
        Assert.Equal("Built-in templates and unsaved copies cannot be deleted.",
            workspace.DeleteCurrentTemplateToolTip);

        // 新建未保存草稿，应提示未保存的模板不可删除，可直接关闭草稿。
        workspace.NewCommand.Execute(null);
        Assert.False(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
        Assert.Equal("Unsaved templates cannot be deleted. Close the draft to discard it.",
            workspace.DeleteCurrentTemplateToolTip);

        // 再次从内置模板派生并在保存入库后，删除当前模板变为可用（先确认放弃上面新建的未保存草稿）。
        await workspace.OpenTemplateCommand.ExecuteAsync(workspace.BuiltInTemplates[0].Entry);
        Assert.True(workspace.IsDraftChangeConfirmationOpen);
        workspace.ConfirmDiscardCommand.Execute(null);
        Assert.False(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
        Assert.Equal("Built-in templates and unsaved copies cannot be deleted.",
            workspace.DeleteCurrentTemplateToolTip);
        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.IsNamingDialogOpen);
        await workspace.ConfirmNameCommand.ExecuteAsync(null);
        Assert.True(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
        Assert.Equal("Delete template", workspace.DeleteCurrentTemplateToolTip);
    }

    [Fact]
    public async Task Deleting_active_saved_user_template_confirms_removes_entry_and_thumbnail_then_closes_draft()
    {
        var directory = Path.Combine(Path.GetTempPath(), "parergon-delete-active-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var document   = StudioTestFixtures.Document();
            var repository = new ControlledStudioRepository(document);
            var serializer = new TemplateDocumentSerializer();
            var thumbPath  = Path.Combine(directory, document.TemplateId + ".png");
            await File.WriteAllBytesAsync(thumbPath, [1, 2, 3], TestContext.Current.CancellationToken);
            using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(serializer), serializer,
                new LocalizationService("en-US", preferencePath: null),
                thumbnails: new UserTemplateThumbnailStore(directory));
            await workspace.InitializeAsync(TestContext.Current.CancellationToken);

            // 从我的模板派生未保存副本同样不可删除。
            await workspace.DeriveTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
            Assert.False(workspace.DeleteCurrentTemplateCommand.CanExecute(null));
            Assert.Equal("Unsaved templates cannot be deleted. Close the draft to discard it.",
                workspace.DeleteCurrentTemplateToolTip);
            workspace.CloseDraftCommand.Execute(null);

            // 打开已保存用户模板并制造未保存修改，顶栏删除仍可执行并弹出二次确认。
            await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
            workspace.MetadataDescription = "Unsaved edits";
            Assert.True(workspace.TryApplyInputs());
            Assert.True(workspace.HasUnsavedChanges);
            Assert.True(workspace.DeleteCurrentTemplateCommand.CanExecute(null));

            workspace.DeleteCurrentTemplateCommand.Execute(null);
            Assert.True(workspace.IsLibraryDialogOpen);
            Assert.True(workspace.IsLibraryDelete);
            Assert.False(workspace.IsLibraryRename);
            Assert.Equal("Delete template", workspace.LibraryDialogTitle);
            Assert.Equal("Delete", workspace.LibraryDialogConfirmText);
            Assert.Contains("Camera", workspace.LibraryDialogMessage);
            Assert.Contains("removed", workspace.LibraryDialogMessage);
            Assert.Equal(0, repository.Calls);

            // 取消弹窗保留模板和当前草稿。
            workspace.CancelDialogCommand.Execute(null);
            Assert.False(workspace.IsLibraryDialogOpen);
            Assert.True(workspace.HasDraft);
            Assert.Single(workspace.LibraryEntries);
            Assert.True(File.Exists(thumbPath));

            // 确认删除：写库删除、移除缩略图与库条目，并直接退回起始页且显示通知。
            workspace.DeleteCurrentTemplateCommand.Execute(null);
            await workspace.ConfirmLibraryOperationCommand.ExecuteAsync(null);
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            Assert.False(workspace.IsModalOpen);
            Assert.False(workspace.IsDraftChangeConfirmationOpen);
            Assert.False(workspace.HasDraft);
            Assert.True(workspace.ShowsStartPage);
            Assert.Empty(workspace.LibraryEntries);
            Assert.Equal(document.TemplateId, repository.DeletedTemplateId);
            Assert.Equal(document.EntryVersion, repository.DeletedExpectedVersion);
            Assert.False(File.Exists(thumbPath));
            Assert.True(workspace.HasNotification);
            Assert.Equal("Template deleted.", workspace.NotificationMessage);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Conflict_when_deleting_active_template_keeps_open_draft_and_reports_error()
    {
        var       document   = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(document) { ConflictOnDelete = true };
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        await workspace.OpenTemplateCommand.ExecuteAsync(Assert.Single(workspace.LibraryEntries));
        var draft = workspace.ActiveDraft!;

        workspace.DeleteCurrentTemplateCommand.Execute(null);
        Assert.True(workspace.IsLibraryDialogOpen);
        await workspace.ConfirmLibraryOperationCommand.ExecuteAsync(null);

        Assert.False(workspace.IsModalOpen);
        Assert.True(workspace.HasError);
        Assert.Same(draft, workspace.ActiveDraft);
        Assert.False(draft.IsClosed);
        Assert.Single(workspace.LibraryEntries);
    }

    private sealed class RecordingPreviews : ITemplatePreviewService
    {
        public List<(string Path, ImageMetadataOverride? Metadata, int LongEdge)> Requests
        {
            get;
        } = [];

        public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath,
            double? outputPpi = null,
            int previewLongEdge = 1280, CancellationToken cancellationToken = default) =>
            Record(photoPath, null, previewLongEdge);

        public Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
            ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) => Record(photoPath, metadataOverride, previewLongEdge);

        private Task<TemplatePreviewResult> Record(string path, ImageMetadataOverride? metadata, int longEdge)
        {
            Requests.Add((path, metadata, longEdge));
            return Task.FromException<TemplatePreviewResult>(new InvalidOperationException("Recorded only."));
        }
    }
}
