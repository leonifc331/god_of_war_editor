namespace GowEditor.Core;

public interface IFileSystem
{
    Stream OpenRead(string path);
    bool FileExists(string path);
    long GetFileSize(string path);
}

public class DiskFileSystem : IFileSystem
{
    public Stream OpenRead(string path) => File.OpenRead(path);
    public bool FileExists(string path) => File.Exists(path);
    public long GetFileSize(string path) => new FileInfo(path).Length;
}
