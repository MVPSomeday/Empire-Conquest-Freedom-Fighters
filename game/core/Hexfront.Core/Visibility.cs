namespace Hexfront.Core;

/// <summary>What one player has seen: tiles currently in sight, and tiles ever seen (fog of war).</summary>
public sealed class PlayerVisibility
{
    private readonly bool[] _visible;
    private readonly bool[] _explored;

    public PlayerVisibility(int tileCount)
    {
        _visible = new bool[tileCount];
        _explored = new bool[tileCount];
    }

    public bool IsVisible(int index) => _visible[index];
    public bool IsExplored(int index) => _explored[index];

    internal void ClearVisible() => Array.Clear(_visible);

    internal void Reveal(int index)
    {
        _visible[index] = true;
        _explored[index] = true;
    }
}
