namespace GowEditor.Core;

public abstract class PackageFile
{
    public string Name { get; protected set; } = string.Empty;
    public abstract Stream OpenRead();
    public abstract long Length { get; }
}

public class DiskPackageFile : PackageFile
{
    private readonly string _path;

    public DiskPackageFile(string path)
    {
        _path = path;
        Name = Path.GetFileName(path);
    }

    public override Stream OpenRead() => File.OpenRead(_path);
    public override long Length => new FileInfo(_path).Length;
}

public class MemoryPackageFile : PackageFile
{
    private readonly byte[] _data;

    public MemoryPackageFile(string name, byte[] data)
    {
        Name = name;
        _data = data;
    }

    public override Stream OpenRead() => new MemoryStream(_data, writable: false);
    public override long Length => _data.Length;
}

public class TocPackageFile : PackageFile
{
    private readonly PakReader _pakReader;
    private readonly int _pakIndex;
    private readonly long _byteOffset;
    private readonly long _size;

    public TocPackageFile(string name, PakReader pakReader, int pakIndex, long byteOffset, long size)
    {
        Name = name;
        _pakReader = pakReader;
        _pakIndex = pakIndex;
        _byteOffset = byteOffset;
        _size = size;
    }

    public override Stream OpenRead()
    {
        var data = _pakReader.ReadEntry(_pakIndex, _byteOffset, _size);
        return new MemoryStream(data, writable: false);
    }

    public override long Length => _size;
}
