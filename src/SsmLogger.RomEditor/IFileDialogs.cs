namespace SsmLogger.RomEditor;

/// <summary>
/// The computer's own windows for picking a file or folder: one to pick a ROM to open, one to
/// pick where to save it, and one to pick a folder. Each waits until the user has picked, and
/// gives null if they cancelled.
/// </summary>
/// <remarks>
/// They let the user pick a file anywhere, without typing its path. Not every computer has
/// them built in; where it doesn't, the user types the path instead.
/// </remarks>
public interface IFileDialogs
{
    /// <param name="startFolder">The folder to start in, or null for the computer's usual one.</param>
    /// <returns>The full path of the ROM file picked, or null.</returns>
    string? PickRomToOpen(string? startFolder);

    /// <param name="startFolder">The folder to start in.</param>
    /// <param name="suggestedName">The file name to start with, like "my rom-changed.bin".</param>
    /// <returns>The full path to save to, or null.</returns>
    string? PickWhereToSave(string startFolder, string suggestedName);

    /// <param name="startFolder">The folder to start in, or null for the computer's usual one.</param>
    /// <returns>The full path of the folder picked, or null.</returns>
    string? PickFolder(string? startFolder);
}
