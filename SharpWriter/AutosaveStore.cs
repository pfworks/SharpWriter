using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SharpWriter.Model;

namespace SharpWriter;

/// <summary>A snapshot found on disk after a crash.</summary>
public sealed record RecoveredDocument(
    string SnapshotPath,
    string? OriginalPath,
    DateTime SavedAt)
{
    /// <summary>What to call it in the recovery prompt.</summary>
    public string DisplayName => OriginalPath == null
        ? "Untitled document"
        : Path.GetFileName(OriginalPath);
}

/// <summary>
/// Periodic snapshots, so an unsaved document survives a crash.
///
/// A snapshot is written as an ordinary .swdoc alongside a small metadata
/// file. Keeping it in the native format rather than something bespoke means a
/// recovered document can simply be opened by hand if the prompt is ever
/// missed or declined.
///
/// The store is deliberately file-system only — no timer, no UI — so the
/// policy can be tested against a temporary directory.
/// </summary>
public sealed class AutosaveStore
{
    private sealed class Metadata
    {
        public string? OriginalPath { get; set; }
        public DateTime SavedAt { get; set; }
        public int ProcessId { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _directory;

    /// <summary>Identifies this session's snapshot, so two windows do not collide.</summary>
    private readonly string _id;

    /// <summary>
    /// Whether the process that wrote a snapshot is still running.
    ///
    /// Injectable because the real check cannot be exercised in a test: a test
    /// writes its snapshot from the very process that is asking, which the
    /// real predicate correctly reports as alive.
    /// </summary>
    private readonly Func<int, bool> _isProcessAlive;

    public AutosaveStore(
        string? directory = null, string? id = null, Func<int, bool>? isProcessAlive = null)
    {
        _directory = directory ?? AppPaths.Recovery;

        _id = id ?? Guid.NewGuid().ToString("N")[..12];
        _isProcessAlive = isProcessAlive ?? IsStillRunning;
    }

    public string Directory => _directory;

    private string SnapshotPath => Path.Combine(_directory, $"{_id}.swdoc");
    private string MetadataPath => Path.Combine(_directory, $"{_id}.meta.json");

    /// <summary>Writes a snapshot. Best-effort: a failure must not interrupt typing.</summary>
    public bool Write(TextDocument document, string? originalPath)
    {
        try
        {
            System.IO.Directory.CreateDirectory(_directory);

            // The document first: a metadata file without its snapshot would
            // advertise a recovery that does not exist.
            File.WriteAllText(SnapshotPath, DocumentFile.Serialize(document));

            File.WriteAllText(MetadataPath, JsonSerializer.Serialize(new Metadata
            {
                OriginalPath = originalPath,
                SavedAt = DateTime.Now,
                ProcessId = Environment.ProcessId,
            }, JsonOptions));

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes this session's snapshot, after a clean save or exit.</summary>
    public void Clear()
    {
        Delete(SnapshotPath);
        Delete(MetadataPath);
    }

    private static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // A snapshot left behind is offered again next launch; harmless.
        }
    }

    /// <summary>
    /// Snapshots left by earlier sessions, newest first. This session's own is
    /// excluded, as is any belonging to a process still running — a second
    /// window is not a crash.
    /// </summary>
    public IReadOnlyList<RecoveredDocument> FindRecoverable()
    {
        var found = new List<RecoveredDocument>();

        try
        {
            if (!System.IO.Directory.Exists(_directory)) return found;

            foreach (var meta in System.IO.Directory.GetFiles(_directory, "*.meta.json"))
            {
                var id = Path.GetFileName(meta).Replace(".meta.json", "", StringComparison.Ordinal);
                if (id == _id) continue;

                var snapshot = Path.Combine(_directory, $"{id}.swdoc");
                if (!File.Exists(snapshot)) { Delete(meta); continue; }

                Metadata? metadata;
                try
                {
                    metadata = JsonSerializer.Deserialize<Metadata>(File.ReadAllText(meta), JsonOptions);
                }
                catch
                {
                    continue;
                }

                if (metadata == null) continue;
                if (_isProcessAlive(metadata.ProcessId)) continue;

                found.Add(new RecoveredDocument(snapshot, metadata.OriginalPath, metadata.SavedAt));
            }
        }
        catch
        {
            return found;
        }

        return found.OrderByDescending(r => r.SavedAt).ToList();
    }

    /// <summary>
    /// Whether the process that wrote a snapshot is still alive. Another live
    /// window's snapshot is not something to recover from.
    /// </summary>
    private static bool IsStillRunning(int processId)
    {
        if (processId <= 0 || processId == Environment.ProcessId) return true;

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch
        {
            // No such process: it is gone, so the snapshot is recoverable.
            return false;
        }
    }

    /// <summary>Discards a recovered snapshot once it has been restored or refused.</summary>
    public void Discard(RecoveredDocument recovered)
    {
        Delete(recovered.SnapshotPath);

        var id = Path.GetFileNameWithoutExtension(recovered.SnapshotPath);
        Delete(Path.Combine(_directory, $"{id}.meta.json"));
    }
}
