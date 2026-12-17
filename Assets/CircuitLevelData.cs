using System;
using UnityEngine;

[CreateAssetMenu(menuName = "Circuit Rescue/Level Data")]
public sealed class CircuitLevelData : ScriptableObject
{
    [Flags]
    public enum Opening { None = 0, Up = 1, Right = 2, Down = 4, Left = 8 }

    [Serializable]
    public struct Tile
    {
        public Opening solution;
        [Range(0, 3)] public int startTurns;
        public bool locked;
    }

    [Range(3, 8)] public int size = 4;
    [Tooltip("Zero-based cell index, counted across rows from the top left.")]
    public int source;
    public int targetA;
    [Tooltip("Use -1 for a level without a second target.")]
    public int targetB = -1;
    public Tile[] cells;

    public bool IsValid()
    {
        if (size < 3 || size > 8 || cells == null || cells.Length != size * size
            || source < 0 || targetA < 0 || source >= cells.Length || targetA >= cells.Length
            || targetB < -1 || targetB >= cells.Length
            || source % size != 0 || targetA % size != size - 1
            || (targetB >= 0 && targetB / size != size - 1)
            || source == targetA || targetA == targetB || source == targetB)
            return false;

        foreach (Tile tile in cells)
        {
            int mask = (int)tile.solution;
            if (mask <= 0 || mask > 15 || tile.startTurns < 0 || tile.startTurns > 3
                || (tile.locked && tile.startTurns != 0))
                return false;
        }

        return true;
    }
}
