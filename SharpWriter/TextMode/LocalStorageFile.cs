using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace SharpWriter.TextMode;

/// <summary>
/// A path on the local disk as Avalonia's <see cref="IStorageFile"/>, so a
/// file picked on the text screen is handed to exactly the code a file from
/// the system picker would be. Nothing is created until something is written:
/// a Save As that is then abandoned leaves no empty file behind.
/// </summary>
public sealed class LocalStorageFile : IStorageFile
{
    private readonly string _path;

    public LocalStorageFile(string path) => _path = System.IO.Path.GetFullPath(path);

    public string Name => System.IO.Path.GetFileName(_path);

    /// <summary>A file: URI, which is what TryGetLocalPath reads the local path back out of.</summary>
    public Uri Path => new(_path);

    public bool CanBookmark => false;

    public Task<StorageItemProperties> GetBasicPropertiesAsync()
    {
        var info = new FileInfo(_path);
        return Task.FromResult(info.Exists
            ? new StorageItemProperties((ulong)info.Length, info.CreationTime, info.LastWriteTime)
            : new StorageItemProperties());
    }

    public Task<string?> SaveBookmarkAsync() => Task.FromResult<string?>(null);

    public Task<IStorageFolder?> GetParentAsync() => Task.FromResult<IStorageFolder?>(null);

    public Task<Stream> OpenReadAsync() => Task.FromResult<Stream>(File.OpenRead(_path));

    /// <summary>Truncating, so writing a shorter file over a longer one leaves nothing of the old one.</summary>
    public Task<Stream> OpenWriteAsync() => Task.FromResult<Stream>(
        new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None));

    public Task DeleteAsync()
    {
        File.Delete(_path);
        return Task.CompletedTask;
    }

    public Task<IStorageItem?> MoveAsync(IStorageFolder destination) =>
        throw new NotSupportedException("Text-mode files are not moved.");

    public void Dispose() { }
}
