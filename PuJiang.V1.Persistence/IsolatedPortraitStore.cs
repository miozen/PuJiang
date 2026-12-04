namespace PuJiang.V1.Persistence;

// Portraits are owned by the isolated sample directory; original user files are never moved or deleted.
public sealed class IsolatedPortraitStore(IsolatedTestDatabase database)
{
    private (string Root, string Sample) Paths()
    {
        var path = Path.GetFullPath(database.DatabasePath);
        return (Path.GetDirectoryName(path) ?? throw new InvalidOperationException("样本目录无效。"), Path.GetFileNameWithoutExtension(path));
    }
    private static bool SafeToken(string token) => Guid.TryParseExact(token, "N", out _);
    public async Task<string> CopyAsync(byte[] bytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0 || bytes.Length > 16 * 1024 * 1024) throw new InvalidOperationException("头像文件为空或超过 16 MB。");
        var (root, sample) = Paths();
        using var lease = new ControlledPathLease(); lease.PinDirectories(root);
        var images = Path.Combine(root, "Portraits"); Directory.CreateDirectory(images); lease.PinDirectories(images);
        var sampleImages = Path.Combine(images, sample); Directory.CreateDirectory(sampleImages); lease.PinDirectories(sampleImages);
        var token = Guid.NewGuid().ToString("N"); var path = Path.Combine(sampleImages, token + ".image");
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await stream.WriteAsync(bytes, ct); await stream.FlushAsync(ct); return token;
    }
    public async Task<byte[]> ReadAsync(string token, CancellationToken ct = default)
    {
        if (!SafeToken(token)) throw new InvalidOperationException("头像引用无效。");
        var (root, sample) = Paths(); var directory = Path.Combine(root, "Portraits", sample);
        using var lease = new ControlledPathLease(); lease.PinDirectories(directory);
        var path = Path.Combine(directory, token + ".image"); lease.PinFile(path, allowWrite: false);
        var info = new FileInfo(path); if (info.Length <= 0 || info.Length > 16 * 1024 * 1024) throw new InvalidOperationException("头像文件大小无效。");
        return await File.ReadAllBytesAsync(path, ct);
    }
}
