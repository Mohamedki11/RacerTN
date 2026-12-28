using UnityEngine;

/// <summary>
/// The rule for every kind of addition: gardens now, later the square, stairs, props, monuments.
/// A new script that follows this rule appears in the World Details window by itself.
/// </summary>
public abstract class WorldDetail
{
    /// <summary>The name next to the tick in the window.</summary>
    public abstract string Title { get; }

    /// <summary>Small numbers are built first (the ground before the things that stand on it).</summary>
    public virtual int Order { get { return 10; } }

    /// <summary>Builds this detail in the patch. Everything it makes goes under "parent". Returns one line for the Console.</summary>
    public abstract string Build(Patch patch, Transform parent);
}
