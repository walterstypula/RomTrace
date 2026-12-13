namespace RomTrace.Core;

/// <summary>
/// Finds one kind of cable on this computer. A kind that needs its own drivers, or that only
/// works on some systems, implements this in a project of its own.
/// </summary>
public interface ICableFinder
{
    /// <summary>
    /// The cables of this kind that can be connected to now. Empty when there are none.
    /// </summary>
    IReadOnlyList<Cable> FindCables();
}
