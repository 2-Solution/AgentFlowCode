namespace AgentFlowCode.Application.Execution;

/// <summary>Files and folders of this user alone, and their end, on every system.</summary>
public static class OwnFiles
{
    private const UnixFileMode Folder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>On Windows the folder around it says who may enter.</summary>
    public static DirectoryInfo CreateFolder(string path) =>
        OperatingSystem.IsWindows() ? Directory.CreateDirectory(path) : Directory.CreateDirectory(path, Folder);

    public static FileStream Create(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(path, options);
    }

    /// <summary>Deletes a folder with what is in it. Git marks its objects as read-only, and Windows keeps such files.</summary>
    public static void DeleteFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", all).Where(f => f.IsReadOnly))
            {
                file.IsReadOnly = false;
            }
        }

        Directory.Delete(path, recursive: true);
    }
}
