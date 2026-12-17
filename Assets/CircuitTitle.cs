using UnityEngine;

public enum Direction
{
    Up,
    Right,
    Down,
    Left
}

public class CircuitTile : MonoBehaviour
{
    [SerializeField] private bool isCorner;

    public bool HasOpening(Direction direction)
    {
        int clockwiseTurns = Mathf.RoundToInt(-transform.eulerAngles.z / 90f);
        int originalDirection = ((int)direction - clockwiseTurns + 4) % 4;

        return originalDirection == (int)Direction.Right
            || originalDirection == (int)(isCorner ? Direction.Up : Direction.Left);
    }

    public void SetPowered(bool powered)
    {
        SpriteRenderer tileBackground = GetComponent<SpriteRenderer>();
        tileBackground.color = new Color32(24, 43, 62, 255);

        Color32 wireColor = powered
            ? new Color32(64, 255, 224, 255)
            : new Color32(108, 144, 174, 255);

        foreach (SpriteRenderer sprite in GetComponentsInChildren<SpriteRenderer>())
        {
            if (sprite.sortingOrder > 0)
            {
                sprite.color = wireColor;
            }
        }
    }
    private void OnMouseDown()
    {
        if (CircuitCampaign.BlocksBoardInput)
            return;

        transform.Rotate(0f, 0f, -90f);

        CircuitBoard board = GetComponentInParent<CircuitBoard>();
        if (board != null)
        {
            board.RefreshPower();
            board.PlayTileRotationSound();
        }
    }

}