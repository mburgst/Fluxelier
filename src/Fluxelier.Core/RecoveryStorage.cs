using System.Security.Cryptography;
using System.Text.Json;

namespace Fluxelier.Core;

public sealed record RecoveryEntry(Guid Id, string Name, DateTimeOffset SavedAt, string Fingerprint, string? Error);

/// <summary>Private crash snapshots, never an autosave over a user's session. One writer per instance.</summary>
public sealed class RecoveryStorage : IDisposable
{
    public const int MaximumEntries = 16;
    public const int MaximumBytes = 6 * 1024 * 1024;
    private sealed record Envelope(int Version, DateTimeOffset SavedAt, byte[] Project);
    private readonly string _root;
    private Guid _id = Guid.NewGuid();
    private FileStream _lease;
    private readonly SemaphoreSlim _serial = new(1);
    private bool _disposed;
    public RecoveryStorage(string root)
    {
        _root=Path.GetFullPath(root); Directory.CreateDirectory(_root); _lease=Lock(_id);
    }
    private string PathFor(Guid id) => Path.Combine(_root,id.ToString("N")+".recovery.json");
    private string LockPath(Guid id) => Path.Combine(_root,id.ToString("N")+".lock");
    private FileStream Lock(Guid id) => new(LockPath(id),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    private static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] ReadBounded(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>MaximumBytes) throw new InvalidDataException("Recovery snapshot exceeds 6 MiB; original retained.");
        var bytes=new byte[(int)file.Length]; file.ReadExactly(bytes); return bytes;
    }
    private static Envelope Parse(byte[] bytes)
    {
        var data=JsonSerializer.Deserialize<Envelope>(bytes) ?? throw new InvalidDataException("Empty recovery snapshot.");
        if(data.Version!=1 || data.Project is null) throw new InvalidDataException("Unsupported recovery snapshot.");
        return data;
    }
    public IReadOnlyList<RecoveryEntry> List()
    {
        var entries=new List<RecoveryEntry>();
        foreach(var path in Directory.EnumerateFiles(_root,"*.recovery.json").Take(256))
        {
            if(!Guid.TryParseExact(Path.GetFileName(path).Split('.')[0],"N",out var id) || id==_id) continue;
            FileStream lease;
            try { lease=Lock(id); } catch(IOException) { continue; } // A running instance owns this snapshot.
            using(lease) {
                byte[] bytes;
                try { bytes=ReadBounded(path); }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
                    entries.Add(new(id,"Unreadable snapshot",File.GetLastWriteTimeUtc(path),"",e.Message)); continue;
                }
                try { var data=Parse(bytes); var project=ProjectStorage.Deserialize(data.Project);
                    var name=project.Name ?? "Untitled recovery";
                    entries.Add(new(id,name.Length>128 ? name[..128] : name,data.SavedAt,Fingerprint(bytes),null)); }
                catch(Exception e) when(e is JsonException or InvalidDataException or NotSupportedException) {
                    entries.Add(new(id,"Damaged or unsupported snapshot",File.GetLastWriteTimeUtc(path),Fingerprint(bytes),e.Message));
                }
            }
        }
        return entries.OrderByDescending(e=>e.SavedAt).ToArray();
    }
    /// <summary>Returns the time in the snapshot only after the atomic replacement succeeds.</summary>
    public async Task<DateTimeOffset> WriteAsync(MixerProject project, CancellationToken cancellation = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellation.ThrowIfCancellationRequested();
        // Only freeze the live object here. Take the slot in request order and always continue off the control owner,
        // even when WaitAsync completes immediately. Never hand a mutable project to the worker.
        var frozen = ProjectStorage.Serialize(project);
        var savedAt = DateTimeOffset.UtcNow;
        await _serial.WaitAsync(cancellation).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellation.ThrowIfCancellationRequested();
            var snapshot = ProjectStorage.Deserialize(frozen);
            foreach (var layer in snapshot.Layers) layer.ActiveSlot = null;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, savedAt, ProjectStorage.Serialize(snapshot)));
            if (bytes.Length > MaximumBytes) throw new InvalidDataException("Recovery snapshot exceeds 6 MiB.");
            await WriteBytes(bytes, cancellation);
            return savedAt;
        }
        finally { _serial.Release(); }
    }

    private async Task WriteBytes(byte[] bytes,CancellationToken cancellation)
    {
        var temporary=PathFor(_id)+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            ObjectDisposedException.ThrowIf(_disposed,this); cancellation.ThrowIfCancellationRequested();
            using var catalog=new FileStream(Path.Combine(_root,"catalog.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(!File.Exists(PathFor(_id)) && Directory.EnumerateFiles(_root,"*.recovery.json").Take(MaximumEntries).Count()>=MaximumEntries)
                throw new IOException("Recovery storage is full. Review old snapshots in Save → Recovery; none were deleted.");
            await using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,8192,FileOptions.Asynchronous)) {
                await file.WriteAsync(bytes,cancellation); await file.FlushAsync(cancellation); file.Flush(flushToDisk:true);
            }
            cancellation.ThrowIfCancellationRequested(); File.Move(temporary,PathFor(_id),overwrite:true);
        }
        finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
    public RecoveryClaim Claim(RecoveryEntry entry)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(entry.Id==_id || string.IsNullOrEmpty(entry.Fingerprint)) throw new InvalidOperationException("This snapshot cannot be claimed.");
        var lease=Lock(entry.Id);
        try {
            var path=PathFor(entry.Id); var bytes=ReadBounded(path);
            if(Fingerprint(bytes)!=entry.Fingerprint) throw new IOException("Recovery snapshot changed. Refresh the list.");
            return new(entry.Id,lease,path,bytes);
        } catch { lease.Dispose(); throw; }
    }
    public sealed class RecoveryClaim : IDisposable
    {
        private readonly FileStream _lease; private readonly string _path; private readonly byte[] _bytes; private bool _closed;
        internal Guid Id { get; }
        internal string Path => _path;
        internal RecoveryClaim(Guid id,FileStream lease,string path,byte[] bytes) { Id=id; _lease=lease; _path=path; _bytes=bytes; }
        public MixerProject Read(MixerLimits limits)
        {
            ObjectDisposedException.ThrowIf(_closed,this);
            var project=ProjectStorage.Deserialize(Parse(_bytes).Project); ProjectStorage.Validate(project,limits);
            foreach(var layer in project.Layers) layer.ActiveSlot=null;
            return project;
        }
        public void Delete() { ObjectDisposedException.ThrowIf(_closed,this); if(Fingerprint(ReadBounded(_path))!=Fingerprint(_bytes))throw new IOException("Recovery snapshot changed; nothing deleted."); File.Delete(_path); }
        internal FileStream Transfer()
        {
            ObjectDisposedException.ThrowIf(_closed,this);
            if(Fingerprint(ReadBounded(_path))!=Fingerprint(_bytes))throw new IOException("Recovery snapshot changed; nothing adopted.");
            _closed=true; return _lease;
        }
        public void Dispose() { if(_closed)return; _closed=true; _lease.Dispose(); }
    }
    public async Task AdoptAsync(RecoveryClaim claim)
    {
        await _serial.WaitAsync().ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try {
            ObjectDisposedException.ThrowIf(_disposed,this);
            if(!string.Equals(claim.Path,PathFor(claim.Id),OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidOperationException("Recovery snapshot belongs to another storage directory.");
            if(File.Exists(PathFor(_id)))throw new InvalidOperationException("Save or discard the current recovery snapshot before restoring another.");
            // Transfer the continuously held lease. The durable file stays in place even at full capacity.
            var lease=claim.Transfer(); var oldId=_id; _id=claim.Id; _lease.Dispose(); _lease=lease;
            try { File.Delete(LockPath(oldId)); } catch(IOException) { }
        } finally { _serial.Release(); }
    }
    public async Task ClearAsync()
    {
        await _serial.WaitAsync().ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try { ObjectDisposedException.ThrowIf(_disposed,this); File.Delete(PathFor(_id)); }
        finally { _serial.Release(); }
    }
    // Caller drains its writes first. Disposal alone retains the last crash snapshot.
    public void Dispose() { if(_disposed)return; _disposed=true; _lease.Dispose(); try { File.Delete(LockPath(_id)); } catch(IOException) { } }
}
