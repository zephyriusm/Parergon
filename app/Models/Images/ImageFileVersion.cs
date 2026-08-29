namespace Watermark.App.Models.Images;

/// <summary>
/// A deterministic snapshot of the local source at collection import time.
/// Folder watching is deliberately outside this phase; re-adding a changed
/// path refreshes the version and invalidates the corresponding thumbnail.
/// </summary>
public readonly record struct ImageFileVersion(long Length, long LastWriteUtcTicks);
