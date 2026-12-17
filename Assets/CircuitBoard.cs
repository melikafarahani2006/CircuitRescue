using System.Collections.Generic;
using UnityEngine;

public class CircuitBoard : MonoBehaviour
{
    [SerializeField] private Vector2Int SourceEntry = new Vector2Int(-1, 0);
    [SerializeField] private Vector2Int TargetExit = new Vector2Int(1, 1);
    [SerializeField] private SpriteRenderer targetIndicator;
    [SerializeField] private GameObject successMessage;

    // ترتیب این فهرست با Direction یکی است: بالا، راست، پایین، چپ.
    private static readonly Vector2Int[] NeighborOffsets =
    {
        Vector2Int.up,
        Vector2Int.right,
        Vector2Int.down,
        Vector2Int.left
    };

    private readonly Dictionary<Vector2Int, CircuitTile> tiles =
        new Dictionary<Vector2Int, CircuitTile>();
    private readonly Dictionary<CircuitTile, Quaternion> startingRotations =
    new Dictionary<CircuitTile, Quaternion>();
    private readonly Dictionary<CircuitTile, Quaternion> previousRotations = new Dictionary<CircuitTile, Quaternion>();
    private readonly Stack<(CircuitTile tile, Quaternion rotation)> rotationHistory =
        new Stack<(CircuitTile tile, Quaternion rotation)>();
    public bool CanUndo => rotationHistory.Count > 0;

    public void UndoRotation()
    {
        if (rotationHistory.Count == 0) return;
        var move = rotationHistory.Pop();
        move.tile.transform.localRotation = move.rotation;
        previousRotations[move.tile] = move.rotation;
        PlayTileRotationSound();
        RefreshPower();
    }

    private void Start()
    {
        foreach (CircuitTile tile in GetComponentsInChildren<CircuitTile>())
        {
            Vector3 position = tile.transform.localPosition;
            Vector2Int cell = new Vector2Int(
                Mathf.RoundToInt(position.x),
                Mathf.RoundToInt(position.y)
            );

            tiles.Add(cell, tile);
            startingRotations.Add(tile, tile.transform.localRotation);
            previousRotations.Add(tile, tile.transform.localRotation);
        }

        RefreshPower();
    }
    public void ResetPuzzle()
    {
        PlayCircuitSound("Reset", 0.55f);
        rotationHistory.Clear();
        foreach (var entry in startingRotations)
        {
            entry.Key.transform.localRotation = entry.Value;
            previousRotations[entry.Key] = entry.Value;
        }

        RefreshPower();
    }
    public void RefreshPower()
    {
        foreach (CircuitTile tile in tiles.Values)
        {
            Quaternion current = tile.transform.localRotation;
            if (previousRotations.TryGetValue(tile, out Quaternion previous)
                && Quaternion.Angle(current, previous) > 0.1f)
            {
                rotationHistory.Push((tile, previous));
                previousRotations[tile] = current;
            }

            tile.SetPowered(false);
        }

        var poweredCells = new HashSet<Vector2Int>();

        if (tiles.TryGetValue(SourceEntry, out CircuitTile entry)
            && entry.HasOpening(Direction.Left))
        {
            PowerConnectedTiles(SourceEntry, poweredCells);
        }

        bool targetPowered = poweredCells.Contains(TargetExit)
            && tiles[TargetExit].HasOpening(Direction.Right);
        UpdateCircuitSound(targetPowered);
        if (targetPowered)
            CircuitCampaign.RegisterDemoCompletion();

        SetFanPower(targetPowered);

        SetAirlockPower(targetPowered);

        if (targetIndicator != null)
        {
            targetIndicator.color = targetPowered
                ? new Color32(64, 255, 224, 255)
                : new Color32(108, 144, 174, 255);
        }
        if (successMessage != null)
        {
            successMessage.SetActive(targetPowered);
        }
    }

    private void PowerConnectedTiles(Vector2Int cell, HashSet<Vector2Int> visited)
    {
        if (!visited.Add(cell))
        {
            return;
        }

        CircuitTile tile = tiles[cell];
        tile.SetPowered(true);

        for (int i = 0; i < NeighborOffsets.Length; i++)
        {
            Vector2Int neighborCell = cell + NeighborOffsets[i];
            Direction opposite = (Direction)((i + 2) % 4);

            if (tile.HasOpening((Direction)i)
                && tiles.TryGetValue(neighborCell, out CircuitTile neighbor)
                && neighbor.HasOpening(opposite))
            {
                PowerConnectedTiles(neighborCell, visited);
            }
        }
    }

    public void OpenVentilationLevel()
    {
        CircuitCampaign.Unlock(2);
        UnityEngine.SceneManagement.SceneManager.LoadScene("Ventilation");
    }

    private SpriteRenderer fanRotor;
    private bool fanPowered;

    private void SetFanPower(bool powered)
    {
        if (fanRotor == null && targetIndicator != null)
        {
            Transform rotor = targetIndicator.transform.Find("FanRotor");
            if (rotor != null)
                fanRotor = rotor.GetComponent<SpriteRenderer>();
        }

        fanPowered = powered;
        if (fanRotor != null)
        {
            fanRotor.color = powered
                ? new Color32(64, 255, 224, 255)
                : new Color32(108, 144, 174, 255);

            if (!powered)
                fanRotor.transform.localRotation = Quaternion.identity;
        }
    }

    private void Update()
    {
        if (fanPowered && fanRotor != null)
            fanRotor.transform.Rotate(0f, 0f, -360f * Time.deltaTime, Space.Self);
    }

    public void OpenAirlockLevel()
    {
        CircuitCampaign.Unlock(3);
        UnityEngine.SceneManagement.SceneManager.LoadScene("Airlock");
    }

    private void SetAirlockPower(bool powered)
    {
        if (targetIndicator == null)
            return;

        Transform doorPanel = targetIndicator.transform.Find("AirlockDoorPanel");
        if (doorPanel != null)
            doorPanel.gameObject.SetActive(!powered);
    }

    public void ReplayDemo()
    {
        if (CircuitCampaign.EnterExpansion())
            return;
        UnityEngine.SceneManagement.SceneManager.LoadScene("CircuitRescue");
    }

    private AudioSource circuitAudioSource;
    private readonly System.Collections.Generic.Dictionary<string, AudioClip> circuitSounds =
        new System.Collections.Generic.Dictionary<string, AudioClip>();
    private bool circuitAudioInitialized;
    private bool wasCircuitPowered;

    public void PlayTileRotationSound()
    {
        PlayCircuitSound("Rotate", 0.55f);
    }

    private void UpdateCircuitSound(bool powered)
    {
        if (circuitAudioInitialized && powered && !wasCircuitPowered)
            PlayCircuitSound("Success", 0.75f);

        circuitAudioInitialized = true;
        wasCircuitPowered = powered;
    }

    private void PlayCircuitSound(string name, float volume)
    {
        if (!circuitSounds.TryGetValue(name, out AudioClip clip))
        {
            clip = Resources.Load<AudioClip>("CircuitRescueAudio/" + name);
            circuitSounds.Add(name, clip);
        }

        if (clip == null)
            return;

        if (circuitAudioSource == null)
        {
            circuitAudioSource = gameObject.AddComponent<AudioSource>();
            circuitAudioSource.playOnAwake = false;
            circuitAudioSource.spatialBlend = 0f;
        }

        circuitAudioSource.PlayOneShot(clip, volume * CircuitCampaign.EffectsVolume);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartStationMusic()
    {
        AudioClip track = Resources.Load<AudioClip>("CircuitRescueAudio/StationDrift");
        if (track == null)
            return;

        var player = new GameObject("Station Music");
        DontDestroyOnLoad(player);
        AudioSource music = player.AddComponent<AudioSource>();
        music.playOnAwake = false;
        music.spatialBlend = 0f;
        music.loop = true;
        music.volume = 0.36f;
        music.clip = track;
        music.Play();
    }
}
