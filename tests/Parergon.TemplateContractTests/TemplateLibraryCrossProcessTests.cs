using System.Diagnostics;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLibraryCrossProcessTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "Parergon.LibraryProcessTests", Guid.NewGuid().ToString("N"));

    private string Store => Path.Combine(_directory, "store");

    [Fact]
    public async Task Separate_processes_cannot_both_commit_one_expected_version()
    {
        using var timeout    = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var       repository = Repository();
        var       original   = await CreateAsync(repository, timeout.Token);
        using var first      = StartWorker(original.TemplateId, "first", "save");
        using var second     = StartWorker(original.TemplateId, "second", "save");
        try
        {
            await WaitForAsync(Path.Combine(_directory, "ready-first"), timeout.Token);
            await WaitForAsync(Path.Combine(_directory, "ready-second"), timeout.Token);
            await File.WriteAllTextAsync(Path.Combine(_directory, "start"), "start", timeout.Token);
            await Task.WhenAll(first.WaitAsync(timeout.Token), second.WaitAsync(timeout.Token));

            var outcomes = new[]
            {
                JsonSerializer.Deserialize<WorkerOutcome>(
                    await File.ReadAllTextAsync(Path.Combine(_directory, "outcome-first"), timeout.Token))!,
                JsonSerializer.Deserialize<WorkerOutcome>(
                    await File.ReadAllTextAsync(Path.Combine(_directory, "outcome-second"), timeout.Token))!,
            };
            var success  = Assert.Single(outcomes, outcome => outcome.Kind == "success");
            var conflict = Assert.Single(outcomes, outcome => outcome.Kind == "conflict");
            Assert.NotEqual(success.ProcessId, conflict.ProcessId);
            Assert.Equal(2, success.EntryVersion);
            Assert.Equal(2, conflict.EntryVersion);
            Assert.Equal(success.Name, conflict.Name);
            var saved = await repository.LoadAsync(original.TemplateId, timeout.Token);
            Assert.Equal(2, saved.EntryVersion);
            Assert.Equal(1, saved.CurrentRevision.ContentRevision);
            Assert.Equal(success.Name, saved.Name);
        }
        finally
        {
            first.Stop();
            second.Stop();
        }
    }

    [Fact]
    public async Task Process_exit_releases_the_lease_without_deleting_its_file()
    {
        using var timeout    = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var       repository = Repository();
        var       original   = await CreateAsync(repository, timeout.Token);
        using var holder     = StartWorker(original.TemplateId, "holder", "hold");
        try
        {
            await WaitForAsync(Path.Combine(_directory, "ready-holder"), timeout.Token);
            holder.Stop();
            await holder.Process.WaitForExitAsync(timeout.Token);
            var saved = await repository.RenameAsync(original.TemplateId, original.EntryVersion, "After process exit",
                timeout.Token);
            Assert.Equal(2, saved.EntryVersion);
            Assert.True(File.Exists(Path.Combine(Store, TemplateLibraryRepository.LockFileName)));
        }
        finally
        {
            holder.Stop();
        }
    }

    private TemplateLibraryRepository Repository() => new(new TemplateDocumentSerializer(),
        new TemplateLibraryStoreOptions { DirectoryPath = Store });

    private static async Task<TemplateLibraryDocument> CreateAsync(TemplateLibraryRepository repository,
        CancellationToken token)
    {
        var serializer = new TemplateDocumentSerializer();
        using var example =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures",
                "template_v8_minimal.json")));
        var snapshot = serializer.CreateSnapshot(
            serializer.DeserializeStoredDefinition(example.RootElement.GetProperty("definition").GetRawText()));
        return await repository.CreateAsync(
            new TemplateEntryMetadata { Name = "Original", ThumbnailId = "preview.classic" }, snapshot, token);
    }

    private Worker StartWorker(string templateId, string role, string mode)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute        = false,
            CreateNoWindow         = true,
            WindowStyle            = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Parergon.TemplateContractTests.dll"));
        start.ArgumentList.Add("-class");
        start.ArgumentList.Add("Parergon.TemplateContractTests.TemplateLibraryProcessWorkerTests");
        start.ArgumentList.Add("-noLogo");
        start.Environment["PARERGON_LIBRARY_TEST_ROOT"] = _directory;
        start.Environment["PARERGON_LIBRARY_TEST_ID"]   = templateId;
        start.Environment["PARERGON_LIBRARY_TEST_ROLE"] = role;
        start.Environment["PARERGON_LIBRARY_TEST_MODE"] = mode;
        return new Worker(Process.Start(start) ??
                          throw new InvalidOperationException("Could not start the library worker."));
    }

    internal static async Task WaitForAsync(string path, CancellationToken token)
    {
        while (!File.Exists(path))
        {
            await Task.Delay(20, token);
        }
    }

    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.LibraryProcessTests")) +
                     Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(_directory);
        if (!target.StartsWith(parent,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The test directory escaped its temporary root.");
        }

        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }
    }

    internal sealed record WorkerOutcome(string Kind, int ProcessId, long EntryVersion, string Name);

    private sealed class Worker : IDisposable
    {
        public Process Process
        {
            get;
        }

        private readonly Task<string> _output;
        private readonly Task<string> _error;

        public Worker(Process process)
        {
            Process = process;
            _output = process.StandardOutput.ReadToEndAsync();
            _error  = process.StandardError.ReadToEndAsync();
        }

        public async Task WaitAsync(CancellationToken token)
        {
            await Process.WaitForExitAsync(token);
            Assert.True(Process.ExitCode == 0, (await _output) + (await _error));
        }

        public void Stop()
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
            }
        }

        public void Dispose()
        {
            Stop();
            Process.WaitForExit();
            Process.Dispose();
        }
    }
}

// Only the parent process tests select this class. It is deliberately skipped
// when the complete suite is run directly without the worker environment.
public sealed class TemplateLibraryProcessWorkerTests
{
    [Fact]
    public async Task Run_isolated_store_operation()
    {
        var directory = Environment.GetEnvironmentVariable("PARERGON_LIBRARY_TEST_ROOT");
        Assert.SkipUnless(directory is not null, "Only launched by the cross-process library tests.");
        var parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.LibraryProcessTests")) +
                     Path.DirectorySeparatorChar;
        Assert.StartsWith(parent, Path.GetFullPath(directory!),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var role = Environment.GetEnvironmentVariable("PARERGON_LIBRARY_TEST_ROLE")!;
        Assert.Contains(role, new[] { "first", "second", "holder" });
        var       templateId = Environment.GetEnvironmentVariable("PARERGON_LIBRARY_TEST_ID")!;
        var       mode       = Environment.GetEnvironmentVariable("PARERGON_LIBRARY_TEST_MODE");
        var       store      = Path.Combine(directory!, "store");
        using var timeout    = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        if (mode == "hold")
        {
            using var lease = new FileStream(Path.Combine(store, TemplateLibraryRepository.LockFileName),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            await File.WriteAllTextAsync(Path.Combine(directory!, "ready-" + role), "ready", timeout.Token);
            await Task.Delay(Timeout.Infinite, timeout.Token);
            return;
        }

        var repository = new TemplateLibraryRepository(new TemplateDocumentSerializer(),
            new TemplateLibraryStoreOptions { DirectoryPath = store });
        var original = await repository.LoadAsync(templateId, timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(directory!, "ready-" + role), "ready", timeout.Token);
        await TemplateLibraryCrossProcessTests.WaitForAsync(Path.Combine(directory!, "start"), timeout.Token);
        TemplateLibraryCrossProcessTests.WorkerOutcome outcome;
        try
        {
            var saved = await repository.SaveAsync(templateId, original.EntryVersion,
                TemplateEntryMetadata.FromDocument(original) with { Name = role }, original.CurrentRevision.Snapshot,
                timeout.Token);
            outcome = new("success", Environment.ProcessId, saved.EntryVersion, saved.Name);
        }
        catch (TemplateLibraryConflictException exception)
        {
            Assert.NotNull(exception.Latest);
            outcome = new("conflict", Environment.ProcessId, exception.Latest.EntryVersion, exception.Latest.Name);
        }

        await File.WriteAllTextAsync(Path.Combine(directory!, "outcome-" + role), JsonSerializer.Serialize(outcome),
            timeout.Token);
    }
}
