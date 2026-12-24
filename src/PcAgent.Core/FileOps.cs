using System.IO.Compression;

namespace PcAgent.Core;

/// <summary>Cross-platform file operations with caps (PROTOCOL.md section 3).</summary>
public static class FileOps
{
    public const int MaxReadBytes = 4 * 1024 * 1024;
    public const int MaxListEntries = 5000;
    public const int MaxSearchResultsCap = 1000;
    public const long MaxUnzipTotalBytes = 2L * 1024 * 1024 * 1024;

    private static FileEntry ToEntry(FileSystemInfo info) => new(
        info.Name,
        info.FullName,
        info is DirectoryInfo,
        info is FileInfo f ? f.Length : 0,
        info.LastWriteTimeUtc.ToString("o"));

    public static List<FileEntry> List(string path)
    {
        if (!Directory.Exists(path))
        {
            if (File.Exists(path))
                throw new AgentException(ErrorCodes.InvalidCommand, "Path is a file, not a folder: " + path);
            throw new AgentException(ErrorCodes.NotFound, "Folder not found: " + path);
        }
        var dir = new DirectoryInfo(path);
        var entries = new List<FileEntry>();
        foreach (var info in dir.EnumerateFileSystemInfos())
        {
            entries.Add(ToEntry(info));
            if (entries.Count >= MaxListEntries) break;
        }
        entries.Sort((a, b) => b.IsDir.CompareTo(a.IsDir) != 0
            ? b.IsDir.CompareTo(a.IsDir)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return entries;
    }

    public static FileReadResult Read(string path, int maxBytes)
    {
        if (!File.Exists(path))
            throw new AgentException(ErrorCodes.NotFound, "File not found: " + path);
        int cap = Math.Clamp(maxBytes <= 0 ? MaxReadBytes : maxBytes, 1, MaxReadBytes);
        var info = new FileInfo(path);
        using var stream = File.OpenRead(path);
        var buffer = new byte[Math.Min(cap, info.Length)];
        int read = 0;
        while (read < buffer.Length)
        {
            int n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        return new FileReadResult(
            Convert.ToBase64String(buffer, 0, read),
            info.Length,
            info.Length > read);
    }

    public static void Write(string path, byte[] content, bool overwrite)
    {
        if (content.Length > MaxReadBytes)
            throw new AgentException(ErrorCodes.TooLarge, "file.write content exceeds 4 MiB cap.");
        if (File.Exists(path) && !overwrite)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "File already exists and overwrite is false: " + path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, content);
    }

    public static void Copy(string from, string to, bool overwrite)
    {
        if (Directory.Exists(from))
        {
            CopyDirectory(from, to, overwrite);
            return;
        }
        if (!File.Exists(from))
            throw new AgentException(ErrorCodes.NotFound, "Source not found: " + from);
        var dir = Path.GetDirectoryName(Path.GetFullPath(to));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.Copy(from, to, overwrite);
    }

    private static void CopyDirectory(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite);
        foreach (var sub in Directory.EnumerateDirectories(from))
            CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)), overwrite);
    }

    public static void Move(string from, string to, bool overwrite)
    {
        if (Directory.Exists(from))
        {
            if (Directory.Exists(to) && !overwrite)
                throw new AgentException(ErrorCodes.InvalidCommand, "Destination exists: " + to);
            if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
            Directory.Move(from, to);
            return;
        }
        if (!File.Exists(from))
            throw new AgentException(ErrorCodes.NotFound, "Source not found: " + from);
        var dir = Path.GetDirectoryName(Path.GetFullPath(to));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.Move(from, to, overwrite);
    }

    public static void Mkdir(string path) => Directory.CreateDirectory(path);

    public static void Delete(string path, bool recursive)
    {
        if (Directory.Exists(path)) { Directory.Delete(path, recursive); return; }
        if (File.Exists(path)) { File.Delete(path); return; }
        throw new AgentException(ErrorCodes.NotFound, "Not found: " + path);
    }

    public static void Zip(IReadOnlyList<string> sources, string zipPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(zipPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var source in sources)
        {
            if (File.Exists(source))
            {
                archive.CreateEntryFromFile(source, Path.GetFileName(source),
                    CompressionLevel.Optimal);
            }
            else if (Directory.Exists(source))
            {
                var baseDir = new DirectoryInfo(source);
                foreach (var file in baseDir.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    var entryName = Path.Combine(baseDir.Name,
                        Path.GetRelativePath(baseDir.FullName, file.FullName))
                        .Replace('\\', '/');
                    archive.CreateEntryFromFile(file.FullName, entryName,
                        CompressionLevel.Optimal);
                }
            }
            else throw new AgentException(ErrorCodes.NotFound, "Zip source not found: " + source);
        }
    }

    public static void Unzip(string zipPath, string destDir)
    {
        if (!File.Exists(zipPath))
            throw new AgentException(ErrorCodes.NotFound, "Zip not found: " + zipPath);
        Directory.CreateDirectory(destDir);
        var destFull = Path.GetFullPath(destDir);
        using var archive = ZipFile.OpenRead(zipPath);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            // Zip-slip protection: every entry must stay inside destDir.
            var target = Path.GetFullPath(Path.Combine(destFull, entry.FullName));
            if (!target.StartsWith(destFull + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)
                && !string.Equals(target, destFull, StringComparison.OrdinalIgnoreCase))
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Zip entry escapes destination folder: " + entry.FullName);
            total += entry.Length;
            if (total > MaxUnzipTotalBytes)
                throw new AgentException(ErrorCodes.TooLarge, "Unzipped size exceeds 2 GiB cap.");
            if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(target); continue; }
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    public static List<FileEntry> Search(string root, string nameContains, int maxResults)
    {
        if (!Directory.Exists(root))
            throw new AgentException(ErrorCodes.NotFound, "Search root not found: " + root);
        int cap = Math.Clamp(maxResults <= 0 ? 100 : maxResults, 1, MaxSearchResultsCap);
        var results = new List<FileEntry>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && results.Count < cap)
        {
            var current = stack.Pop();
            IEnumerable<FileSystemInfo> infos;
            try { infos = new DirectoryInfo(current).EnumerateFileSystemInfos().ToList(); }
            catch { continue; } // inaccessible folder: skip, don't fail whole search
            foreach (var info in infos)
            {
                if (info.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(ToEntry(info));
                    if (results.Count >= cap) break;
                }
                if (info is DirectoryInfo) stack.Push(info.FullName);
            }
        }
        return results;
    }
}
