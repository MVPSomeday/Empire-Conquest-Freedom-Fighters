using System;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>Where saves live on disk (Godot's per-user folder, e.g. %APPDATA%\Godot\app_userdata\Hexfront\saves) and how to read and write them.</summary>
public static class SaveStore
{
    public const string Dir = "user://saves";
    public const string Extension = ".hexsave";

    /// <summary>Written by F5 and read by F9 in an offline game.</summary>
    public static string QuickSavePath => $"{Dir}/quicksave{Extension}";

    /// <summary>Updated after every command of an offline game, so closing the window never loses anything.</summary>
    public static string OfflineAutosavePath => $"{Dir}/offline-autosave{Extension}";

    public static string NewOnlinePath() => $"{Dir}/online-{DateTime.Now:yyyyMMdd-HHmmss}{Extension}";

    public static bool Exists(string path) => FileAccess.FileExists(path);

    /// <summary>The most recently written online save, or null if there are none.</summary>
    public static string? LatestOnline()
    {
        using var dir = DirAccess.Open(Dir);
        if (dir is null) return null;

        return dir.GetFiles()
            .Where(f => f.StartsWith("online-") && f.EndsWith(Extension))
            .Select(f => $"{Dir}/{f}")
            .OrderByDescending(p => FileAccess.GetModifiedTime(p))
            .FirstOrDefault();
    }

    /// <summary>Writes via a temporary file so a crash mid-save can't corrupt the previous save.</summary>
    public static bool Write(string path, SaveData data, out string? error)
    {
        error = null;
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Dir));

        string temp = path + ".tmp";
        using (var file = FileAccess.Open(temp, FileAccess.ModeFlags.Write))
        {
            if (file is null)
            {
                error = $"Couldn't write {path} ({FileAccess.GetOpenError()}).";
                return false;
            }
            file.StoreString(SaveFile.Write(data));
        }

        var result = DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(temp), ProjectSettings.GlobalizePath(path));
        if (result != Error.Ok)
        {
            error = $"Couldn't finish saving {path} ({result}).";
            return false;
        }
        return true;
    }

    /// <summary>Reads and validates a save (the format and that every command replays).</summary>
    public static SaveData? Read(string path, out string? error)
    {
        error = null;
        if (!FileAccess.FileExists(path))
        {
            error = "There's no save file at " + path;
            return null;
        }

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            error = $"Couldn't open {path} ({FileAccess.GetOpenError()}).";
            return null;
        }

        var data = SaveFile.Read(file.GetAsText(), out error);
        if (data is null) return null;

        return SaveFile.Restore(data, out error) is null ? null : data;
    }
}
