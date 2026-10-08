namespace Parergon.App.Services.Templates;

/// <summary>
/// A dedicated storage directory. Merely configuring or reading the store does
/// not create it.
/// </summary>
public sealed class UserTemplateStoreOptions {
    private string _directoryPath;

    public UserTemplateStoreOptions()
        : this(new ApplicationDataPaths()) {
    }

    internal UserTemplateStoreOptions(ApplicationDataPaths paths) {
        _directoryPath = paths.UserTemplatesDirectory;
        MigrationPaths = paths;
    }

    public string DirectoryPath {
        get => _directoryPath;
        init {
            _directoryPath = value;
            MigrationPaths = null;
        }
    }

    internal ApplicationDataPaths? MigrationPaths { get; private set; }
}
