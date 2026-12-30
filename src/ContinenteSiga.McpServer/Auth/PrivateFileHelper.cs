using System.Text;

namespace ContinenteSiga.McpServer.Auth;

internal static class PrivateFileHelper
{
    public static void EnsurePrivateDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode dirMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath, dirMode);
            }
            else
            {
                File.SetUnixFileMode(directoryPath, dirMode);
            }
        }
        else
        {
            Directory.CreateDirectory(directoryPath);
        }
    }

    public static async Task WriteAllTextPrivateAsync(string filePath, string content, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            EnsurePrivateDirectory(directory);
        }

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        var bytes = Encoding.UTF8.GetBytes(content);

        try
        {
            var options = CreatePrivateWriteStreamOptions();
            await using (var fs = new FileStream(tempPath, options))
            {
                await fs.WriteAsync(bytes, cancellationToken);
                await fs.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static void WriteAllTextPrivate(string filePath, string content)
    {
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            EnsurePrivateDirectory(directory);
        }

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        var bytes = Encoding.UTF8.GetBytes(content);

        try
        {
            var options = CreatePrivateWriteStreamOptions();
            using (var fs = new FileStream(tempPath, options))
            {
                fs.Write(bytes);
                fs.Flush();
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static FileStreamOptions CreatePrivateWriteStreamOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None
        };

        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure
        }
    }
}
