namespace Parergon.App.Services.Templates.Documents;

/// <summary>
/// 模板校验与编码观测探针：未启用作用域时仅执行一次空引用判断，对生产路径零分配、零锁。
/// </summary>
internal static class TemplateValidationObserver
{
    private static readonly AsyncLocal<Session?> Current = new();

    public static Session BeginScope()
    {
        var previous = Current.Value;
        var session  = new Session(previous);
        Current.Value = session;
        return session;
    }

    public static void RecordDefinitionValidation() => Current.Value?.IncrementDefinitionValidation();

    public static void RecordLibraryValidation() => Current.Value?.IncrementLibraryValidation();

    public static void RecordContentHash() => Current.Value?.IncrementContentHash();

    public static void RecordJsonGuardParse() => Current.Value?.IncrementJsonGuardParse();

    internal sealed class Session : IDisposable
    {
        private readonly Session? _previous;
        private          int      _definitionValidations;
        private          int      _libraryValidations;
        private          int      _contentHashes;
        private          int      _jsonGuardParses;
        private          int      _disposed;

        public Session(Session? previous)
        {
            _previous = previous;
        }

        public int DefinitionValidations => Volatile.Read(ref _definitionValidations);
        public int LibraryValidations    => Volatile.Read(ref _libraryValidations);
        public int ContentHashes         => Volatile.Read(ref _contentHashes);
        public int JsonGuardParses       => Volatile.Read(ref _jsonGuardParses);
        public int TotalValidations      => DefinitionValidations + LibraryValidations;

        public void Reset()
        {
            Interlocked.Exchange(ref _definitionValidations, 0);
            Interlocked.Exchange(ref _libraryValidations, 0);
            Interlocked.Exchange(ref _contentHashes, 0);
            Interlocked.Exchange(ref _jsonGuardParses, 0);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = _previous;
            }
        }

        internal void IncrementDefinitionValidation() => Interlocked.Increment(ref _definitionValidations);

        internal void IncrementLibraryValidation() => Interlocked.Increment(ref _libraryValidations);

        internal void IncrementContentHash() => Interlocked.Increment(ref _contentHashes);

        internal void IncrementJsonGuardParse() => Interlocked.Increment(ref _jsonGuardParses);
    }
}
