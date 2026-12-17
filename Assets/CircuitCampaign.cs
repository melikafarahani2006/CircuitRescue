using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class CircuitCampaign : MonoBehaviour
{
    private enum ScreenMode { Play, Home, Pause, Levels, Settings, ConfirmQuit, Help, Finale }

    private static readonly string[] DemoScenes = { "CircuitRescue", "Ventilation", "Airlock" };
    private static readonly int[] OffsetX = { 0, 1, 0, -1 };
    private static readonly int[] OffsetY = { -1, 0, 1, 0 };
    private static readonly Color ScreenInk = new Color32(9, 20, 32, 255);
    private static readonly Color Panel = new Color32(17, 33, 48, 255);
    private static readonly Color Edge = new Color32(43, 74, 94, 255);
    private static readonly Color Cyan = new Color32(64, 255, 224, 255);
    private static readonly Color Idle = new Color32(108, 144, 174, 255);
    private static readonly Color Bright = new Color32(221, 240, 249, 255);
    private static readonly Color Gold = new Color32(255, 197, 93, 255);
    private const string SaveKey = "CircuitRescue.LastUnlocked";
    private const string LastLevelKey = "CircuitRescue.CurrentLevel";
    private const string CompletedKey = "CircuitRescue.CompletedLevels";
    private const string MusicKey = "CircuitRescue.Music";
    private const string EffectsKey = "CircuitRescue.Effects";

    private static CircuitCampaign instance;
    public static bool BlocksBoardInput => instance && (instance.level >= 4 || instance.screen != ScreenMode.Play);
    public static float EffectsVolume => PlayerPrefs.GetFloat(EffectsKey, 1f);

    private int level = 1;
    private CircuitLevelData layout;
    private int[] turns;
    private bool[] lit;
    private bool firstPowered, secondPowered, won;
    private bool inSession, waitingForScene;
    private ScreenMode screen = ScreenMode.Home;
    private ScreenMode returnScreen = ScreenMode.Home;
    private string levelError;
    private readonly List<GameObject> hiddenCanvases = new List<GameObject>();
    private const string DraftKey = "CircuitRescue.Draft.";
    private const string FlashKey = "CircuitRescue.ReducedMotion";
    private const int MaxHintCharges = 2;
    private const int HintRechargeSeconds = 300;
    private const string HintKey = "CircuitRescue.HintCharge.V2.";
    private const string PreviousHintKey = "CircuitRescue.HintCharge.";
    private const string LegacyHintKey = "CircuitRescue.HintsUsed.";
    private float solvedTime = -10f;
    private bool reducedMotion;
    private int hint = -1;
    private HintCharge hintCharge;
    private readonly Dictionary<int, HintCharge> testHints = new Dictionary<int, HintCharge>();

    private struct HintCharge
    {
        public int remaining;
        public long nextRecharge;
    }

    private static Sprite roundedButton;
    private readonly List<int> hintRoute = new List<int>();

    private static bool TestMode
    {
        get
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool(TestPreference, false);
#else
            return false;
#endif
        }
    }

#if UNITY_EDITOR
    private const string TestMenu = "Tools/Circuit Rescue/Test All Levels";
    private static string TestPreference => "CircuitRescue.TestLevels." + Application.dataPath;

    [UnityEditor.MenuItem(TestMenu)]
    private static void ToggleTestMode()
    {
        bool enabled = !TestMode;
        UnityEditor.EditorPrefs.SetBool(TestPreference, enabled);
        UnityEditor.Menu.SetChecked(TestMenu, enabled);
        Debug.Log(enabled ? "Circuit Rescue: all levels unlocked for editor testing." :
            "Circuit Rescue: editor level testing disabled.");
    }

    [UnityEditor.MenuItem(TestMenu, true)]
    private static bool ValidateTestMode()
    {
        UnityEditor.Menu.SetChecked(TestMenu, TestMode);
        return true;
    }
#endif
    private readonly Stack<int> undo = new Stack<int>();
    private AudioSource sound;
    private AudioSource music;
    private AudioClip rotate, reset, success;
    private GUIStyle labelStyle, buttonStyle;
    private float musicVolume;
    private readonly CircuitRescuePresentation presentation = new CircuitRescuePresentation();
    private GUIStyle hitStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartCampaign()
    {
        if (instance) return;
        var controller = new GameObject("Circuit Rescue Campaign");
        DontDestroyOnLoad(controller);
        instance = controller.AddComponent<CircuitCampaign>();
        instance.SyncScene(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    public static bool EnterExpansion()
    {
        if (!instance) return false;
        instance.MarkComplete(3);
        instance.OpenLevel(4);
        return true;
    }

    public static void Unlock(int number)
    {
        if (TestMode || number <= PlayerPrefs.GetInt(SaveKey, 1)) return;
        PlayerPrefs.SetInt(SaveKey, Mathf.Min(20, number));
        PlayerPrefs.Save();
    }

    private void Awake()
    {
        SceneManager.sceneLoaded += SyncScene;
        sound = gameObject.AddComponent<AudioSource>();
        sound.spatialBlend = 0f;
        sound.playOnAwake = false;
        rotate = Resources.Load<AudioClip>("CircuitRescueAudio/Rotate");
        reset = Resources.Load<AudioClip>("CircuitRescueAudio/Reset");
        success = Resources.Load<AudioClip>("CircuitRescueAudio/Success");
        musicVolume = PlayerPrefs.GetFloat(MusicKey, 0.36f);
        reducedMotion = PlayerPrefs.GetInt(FlashKey, 0) != 0;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= SyncScene;
        if (instance == this) instance = null;
    }

    private void SyncScene(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;
        int demo = Array.IndexOf(DemoScenes, scene.name);
        level = demo + 1;
        waitingForScene = false;
        if (inSession && level > 0) RememberLevel();
        ApplyCanvasVisibility();
        presentation.BindScene(scene, () => SetScreen(ScreenMode.Pause));
        StyleSceneControls(scene);
    }

    private void Update()
    {
        if (!music)
        {
            GameObject player = GameObject.Find("Station Music");
            if (player) music = player.GetComponent<AudioSource>();
        }

        if (music) music.volume = musicVolume;
        if (level >= 1 && level <= 3) presentation.UpdateSceneLayout();
    }

    private void OpenLevel(int number)
    {
        if (waitingForScene || number < 1 || number > 20) return;

        if (number >= 4)
        {
            CircuitLevelData candidate = Resources.Load<CircuitLevelData>("CircuitRescueLevels/Level" + number.ToString("00"));
            if (!candidate || !candidate.IsValid())
            {
                levelError = "Level " + number + " has missing or invalid data.";
                return;
            }

            layout = candidate;
            BuildHintRoute();
        }
        else if (!Application.CanStreamedLevelBeLoaded(DemoScenes[number - 1]))
        {
            levelError = DemoScenes[number - 1] + " is missing from the active Scene List.";
            return;
        }

        levelError = null;
        inSession = true;
        if (number < 4)
        {
            waitingForScene = true;
            SceneManager.LoadScene(DemoScenes[number - 1]);
            SetScreen(ScreenMode.Play);
            return;
        }

        level = number;
        LoadHintCharge();
        RememberLevel();
        ResetLayout(true);
        SetScreen(ScreenMode.Play);
    }

    private void RememberLevel()
    {
        if (TestMode) return;
        PlayerPrefs.SetInt(LastLevelKey, level);
        PlayerPrefs.Save();
    }

    private void MarkComplete(int number)
    {
        if (TestMode) return;
        int previous = PlayerPrefs.GetInt(CompletedKey, 0);
        int completed = previous | (1 << (number - 1));
        if (completed != previous)
            PlayerPrefs.SetInt(CompletedKey, completed);
        Unlock(number + 1);
        if (completed != previous)
            PlayerPrefs.Save();
    }

    public static void RegisterDemoCompletion()
    {
        if (instance && instance.inSession && instance.screen == ScreenMode.Play
            && instance.level >= 1 && instance.level <= 3)
            instance.MarkComplete(instance.level);
    }

    private void SetScreen(ScreenMode next)
    {
        screen = next;
        levelError = null;
        ApplyCanvasVisibility();
    }

    private void ApplyCanvasVisibility()
    {
        if (screen == ScreenMode.Play && level < 4 && !waitingForScene)
        {
            foreach (GameObject canvas in hiddenCanvases)
                if (canvas) canvas.SetActive(true);
            hiddenCanvases.Clear();
            return;
        }

        hiddenCanvases.RemoveAll(canvas => !canvas);
        foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (!root.activeSelf || !root.GetComponent<Canvas>()) continue;
            hiddenCanvases.Add(root);
            root.SetActive(false);
        }
    }

    private void HandleEscape()
    {
        switch (screen)
        {
            case ScreenMode.Play: SetScreen(ScreenMode.Pause); break;
            case ScreenMode.Pause: SetScreen(ScreenMode.Play); break;
            case ScreenMode.Levels:
            case ScreenMode.Settings:
            case ScreenMode.ConfirmQuit:
            case ScreenMode.Help: SetScreen(returnScreen); break;
            case ScreenMode.Finale: SetScreen(ScreenMode.Home); break;
        }
    }

    private void ResetLayout(bool restoreDraft = false)
    {
        turns = new int[layout.size * layout.size];
        lit = new bool[turns.Length];
        for (int i = 0; i < turns.Length; i++)
            turns[i] = layout.cells[i].startTurns;
        if (restoreDraft) RestoreDraft();
        else ClearDraft();
        undo.Clear();
        hint = -1;
        won = false;
        solvedTime = -10f;
        Trace();
    }

    private void RestoreDraft()
    {
        if (TestMode) return;
        string draft = PlayerPrefs.GetString(DraftKey + level, "");
        if (draft.Length != turns.Length) return;
        for (int i = 0; i < draft.Length; i++)
        {
            int value = draft[i] - '0';
            if (value < 0 || value > 3 || (layout.cells[i].locked && value != layout.cells[i].startTurns))
                return;
        }

        for (int i = 0; i < turns.Length; i++)
            turns[i] = draft[i] - '0';
    }

    private void SaveDraft()
    {
        if (TestMode) return;
        if (won)
        {
            ClearDraft();
            return;
        }

        var encoded = new char[turns.Length];
        for (int i = 0; i < turns.Length; i++)
            encoded[i] = (char)('0' + turns[i]);
        PlayerPrefs.SetString(DraftKey + level, new string(encoded));
        PlayerPrefs.Save();
    }

    private void ClearDraft()
    {
        if (TestMode || !PlayerPrefs.HasKey(DraftKey + level)) return;
        PlayerPrefs.DeleteKey(DraftKey + level);
        PlayerPrefs.Save();
    }

    private int Ports(int index) => RotatedPorts(index, turns[index]);

    private int RotatedPorts(int index, int turn)
    {
        int initial = (int)layout.cells[index].solution;
        return ((initial << turn) | (initial >> (4 - turn))) & 15;
    }

    private void BuildHintRoute()
    {
        hintRoute.Clear();
        int[] parent = new int[layout.cells.Length];
        for (int i = 0; i < parent.Length; i++) parent[i] = -1;

        var order = new List<int> { layout.source };
        parent[layout.source] = layout.source;
        for (int step = 0; step < order.Count; step++)
        {
            int cell = order[step];
            int ports = RotatedPorts(cell, 0);
            for (int direction = 0; direction < 4; direction++)
            {
                if ((ports & (1 << direction)) == 0) continue;
                int x = cell % layout.size + OffsetX[direction];
                int y = cell / layout.size + OffsetY[direction];
                if (x < 0 || y < 0 || x >= layout.size || y >= layout.size) continue;
                int next = y * layout.size + x;
                if (parent[next] >= 0 || (RotatedPorts(next, 0) & (1 << ((direction + 2) % 4))) == 0)
                    continue;
                parent[next] = cell;
                order.Add(next);
            }
        }

        var route = new HashSet<int>();
        AddHintPath(layout.targetA, parent, route);
        AddHintPath(layout.targetB, parent, route);
        foreach (int cell in order)
            if (route.Contains(cell)) hintRoute.Add(cell);
    }

    private void AddHintPath(int target, int[] parent, HashSet<int> route)
    {
        if (target < 0 || parent[target] < 0) return;
        for (int cell = target; cell != layout.source; cell = parent[cell])
            route.Add(cell);
        route.Add(layout.source);
    }

    private int TurnsForHint(int index)
    {
        for (int clicks = 0; clicks < 4; clicks++)
            if (RotatedPorts(index, (turns[index] + clicks) % 4) == RotatedPorts(index, 0)) return clicks;
        return 0;
    }

    private void Trace()
    {
        Array.Clear(lit, 0, lit.Length);
        var frontier = new Queue<int>();
        if ((Ports(layout.source) & 8) != 0)
        {
            lit[layout.source] = true;
            frontier.Enqueue(layout.source);
        }

        while (frontier.Count > 0)
        {
            int cell = frontier.Dequeue();
            int ports = Ports(cell);
            for (int direction = 0; direction < 4; direction++)
            {
                if ((ports & (1 << direction)) == 0) continue;
                int x = cell % layout.size + OffsetX[direction];
                int y = cell / layout.size + OffsetY[direction];
                if (x < 0 || y < 0 || x >= layout.size || y >= layout.size) continue;
                int other = y * layout.size + x;
                if (lit[other] || (Ports(other) & (1 << ((direction + 2) % 4))) == 0) continue;
                lit[other] = true;
                frontier.Enqueue(other);
            }
        }

        firstPowered = lit[layout.targetA] && (Ports(layout.targetA) & 2) != 0;
        secondPowered = layout.targetB >= 0 && lit[layout.targetB] && (Ports(layout.targetB) & 4) != 0;
        bool completed = firstPowered && (layout.targetB < 0 || secondPowered);
        if (completed && !won)
        {
            Play(success);
            solvedTime = Time.unscaledTime;
            MarkComplete(level);
            ClearDraft();
        }

        won = completed;
    }

    private void Play(AudioClip clip)
    {
        if (clip) sound.PlayOneShot(clip, EffectsVolume * 0.6f);
    }

    private void OnGUI()
    {
        if (level == 0) return;
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
        {
            HandleEscape();
            Event.current.Use();
        }

        EnsureStyles();
        Matrix4x4 original = GUI.matrix;
        Rect safe = CircuitRescuePresentation.SafeGuiRect();
        bool compact = safe.width < safe.height * 1.35f;
        bool playingOriginal = screen == ScreenMode.Play && !waitingForScene && level < 4;

        if (!playingOriginal)
        {
            Paint(new Rect(0, 0, Screen.width, Screen.height), ScreenInk);
            presentation.DrawBackdrop(safe);
        }

        try
        {
            if (waitingForScene)
            {
                Caption(safe, "LOADING", 24, Idle);
            }
            else if (screen != ScreenMode.Play)
            {
                Rect frame = CircuitRescuePresentation.Fit(safe, compact ? 560f : 960f, 600f);
                float origin = compact ? -200f : 0f;
                GUI.matrix = CircuitRescuePresentation.Matrix(frame, compact ? 560f : 960f, origin);
                DrawMenu();
            }
            else if (level >= 4)
            {
                float width = compact ? 400f : 800f;
                float height = compact ? 630f : 480f;
                Rect frame = CircuitRescuePresentation.Fit(safe, width, height);
                GUI.matrix = CircuitRescuePresentation.Matrix(frame, width, 0f);
                DrawPuzzle(compact);
            }

        }
        finally
        {
            GUI.matrix = original;
        }
    }

    private void DrawPuzzle(bool compact)
    {
        float width = compact ? 400f : 800f;
        float center = width * 0.5f;
        Caption(new Rect(4, 12, width - 8, 41), "CIRCUIT RESCUE", compact ? 27 : 32, Bright);
        string section = level < 8 ? "BYPASS CIRCUITS" : level < 14 ? "DISTRIBUTION NETWORK" : "STATION CONTROL";
        Caption(new Rect(4, 55, width - 8, 24), $"{level:00} / 20   •   {section}", 13, Idle);

        float gridSize = compact ? 294f : 346f;
        float gridTop = compact ? 103f : 94f;
        float gridLeft = compact ? center - gridSize * 0.5f : 62f;
        Rect frame = new Rect(gridLeft - 33, gridTop - 9, gridSize + 66, gridSize + 46);
        DrawGameplayFrame(frame, new Color32(16, 31, 48, 255), 5f);
        float step = gridSize / layout.size;

        float celebration = reducedMotion || !won ? 0f : Mathf.Clamp01(1f - (Time.unscaledTime - solvedTime) / 0.7f);
        Color poweredWire = Color.Lerp(Cyan, Color.white, celebration * 0.5f);
        for (int i = 0; i < turns.Length; i++)
        {
            var tile = new Rect(gridLeft + i % layout.size * step, gridTop + i / layout.size * step, step - 4, step - 4);
            bool locked = layout.cells[i].locked;
            if (!locked && GUI.Button(tile, GUIContent.none, hitStyle))
            {
                turns[i] = (turns[i] + 1) % 4;
                undo.Push(i);
                if (i == hint && TurnsForHint(i) == 0) hint = -1;
                Play(rotate);
                Trace();
                SaveDraft();
            }

            Paint(tile, i == hint ? Gold : new Color32(53, 88, 115, 255));
            Paint(new Rect(tile.x + 1.5f, tile.y + 1.5f, tile.width - 3f, tile.height - 3f),
                new Color32(24, 43, 62, 255));
            if (lit[i])
            {
                float glow = reducedMotion ? 0.18f : 0.19f + Mathf.Sin(Time.unscaledTime * 2f - i * 0.35f) * 0.045f;
                DrawWire(tile, Ports(i), new Color(Cyan.r, Cyan.g, Cyan.b, glow), 1.65f);
            }
            DrawWire(tile, Ports(i), lit[i] ? poweredWire : Idle);
            if (locked)
                Caption(new Rect(tile.x + 3, tile.y + 2, 24, 14), "PIN", 9, Gold, TextAnchor.MiddleLeft);

            if (i == layout.source)
                presentation.DrawIcon(new Rect(tile.x - 29, tile.center.y - 13, 26, 26), presentation.Battery, Color.white);
            if (i == layout.targetA)
                presentation.DrawIcon(new Rect(tile.xMax + 3, tile.center.y - 13, 26, 26), presentation.Lamp,
                    firstPowered ? Cyan : Idle);
            if (i == layout.targetB)
                presentation.DrawIcon(new Rect(tile.center.x - 13, tile.yMax + 4, 26, 26), presentation.Door,
                    secondPowered ? Cyan : Idle);
        }

        float barTop = frame.yMax + 6f;
        Rect bar = compact ? new Rect(frame.x, barTop, frame.width, 98f)
            : new Rect(frame.xMax + 14f, frame.y, 295f, 260f);
        DrawGameplayFrame(bar, new Color32(16, 31, 48, 255), 1f);
        string status = layout.targetB < 0 ? (firstPowered ? "TARGET ONLINE" : "AWAITING POWER")
            : $"A: {(firstPowered ? "ONLINE" : "OFFLINE")}   /   B: {(secondPowered ? "ONLINE" : "OFFLINE")}";
        if (hint >= 0 && !won)
            status = $"INSPECT ROW {hint / layout.size + 1}, COLUMN {hint % layout.size + 1}";
        if (won) status = level == 20 ? "STATION ONLINE" : "CIRCUIT ONLINE";
        Caption(new Rect(bar.x + 4, bar.y + 3, bar.width - 8, 22), status, 13,
            won ? Cyan : hint >= 0 ? Gold : Bright);

        float buttonWidth = compact ? (bar.width - 30f) * 0.25f : (bar.width - 30f) * 0.5f;
        int columns = compact ? 4 : 2;
        Rect Control(int slot) => new Rect(bar.x + 7f + (slot % columns) * (buttonWidth + 6f),
            bar.y + 40f + (slot / columns) * 51f, buttonWidth, 45f);

        if (Button(Control(0), "UNDO", undo.Count > 0))
        {
            int index = undo.Pop();
            turns[index] = (turns[index] + 3) % 4;
            if (index == hint && TurnsForHint(index) == 0) hint = -1;
            Play(rotate);
            Trace();
            SaveDraft();
        }
        RefreshHintCharge();
        if (Button(Control(1), $"HINT  {hintCharge.remaining}/{MaxHintCharges}",
                !won && hintCharge.remaining > 0 && hint < 0))
            RevealHint();
        if (Button(Control(2), "RESET"))
        {
            Play(reset);
            ResetLayout();
        }
        if (Button(Control(3), "MENU"))
            SetScreen(ScreenMode.Pause);

        if (!won && hintCharge.remaining == 0)
        {
            long seconds = Math.Max(0L, hintCharge.nextRecharge - NowSeconds());
            string timer = $"NEXT HINT IN {seconds / 60:00}:{seconds % 60:00}";
            float timerY = compact ? bar.y + 24f : bar.y + 149f;
            Caption(new Rect(bar.x + 8, timerY, bar.width - 16, compact ? 15 : 26), timer, 11, Gold);
        }

        Rect nextRect = compact ? new Rect(center - 75, bar.yMax + 4, 150, 41)
            : new Rect(bar.x + 12, bar.y + 193, bar.width - 24, 44);
        if (won && Button(nextRect, level == 20 ? "FINISH" : "NEXT LEVEL", true, true))
        {
            if (level < 20) OpenLevel(level + 1);
            else SetScreen(ScreenMode.Finale);
        }
    }

    private static long NowSeconds() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private void LoadHintCharge()
    {
        if (TestMode)
        {
            if (!testHints.TryGetValue(level, out hintCharge))
                hintCharge = new HintCharge { remaining = MaxHintCharges };
        }
        else
        {
            string key = HintKey + level;
            string[] saved = PlayerPrefs.GetString(key, "").Split('|');
            if (saved.Length == 2 && int.TryParse(saved[0], out int remaining)
                && long.TryParse(saved[1], out long nextRecharge)
                && remaining >= 0 && remaining <= MaxHintCharges && nextRecharge >= 0
                && (remaining > 0 || nextRecharge > 0))
            {
                hintCharge = new HintCharge { remaining = remaining, nextRecharge = nextRecharge };
            }
            else
            {
                remaining = MaxHintCharges - Mathf.Clamp(PlayerPrefs.GetInt(LegacyHintKey + level, 0), 0, MaxHintCharges);
                nextRecharge = 0L;
                string[] previous = PlayerPrefs.GetString(PreviousHintKey + level, "").Split('|');
                if (previous.Length == 2 && int.TryParse(previous[0], out int oldRemaining)
                    && oldRemaining >= 0 && oldRemaining <= MaxHintCharges)
                {
                    remaining = oldRemaining;
                    if (remaining == 0) long.TryParse(previous[1], out nextRecharge);
                }

                hintCharge = new HintCharge
                {
                    remaining = remaining,
                    nextRecharge = remaining == 0
                        ? (nextRecharge > 0 ? nextRecharge : NowSeconds() + HintRechargeSeconds)
                        : 0L
                };
                SaveHintCharge();
            }
        }

        RefreshHintCharge();
    }

    private void RefreshHintCharge()
    {
        if (hintCharge.remaining >= MaxHintCharges || hintCharge.nextRecharge == 0) return;
        long now = NowSeconds();
        if (now < hintCharge.nextRecharge) return;

        int restored = (int)Math.Min(MaxHintCharges - hintCharge.remaining,
            1 + (now - hintCharge.nextRecharge) / HintRechargeSeconds);
        hintCharge.remaining += restored;
        hintCharge.nextRecharge = hintCharge.remaining == MaxHintCharges
            ? 0L : hintCharge.nextRecharge + restored * HintRechargeSeconds;
        SaveHintCharge();
    }

    private void SaveHintCharge()
    {
        if (TestMode)
        {
            testHints[level] = hintCharge;
            return;
        }
        PlayerPrefs.SetString(HintKey + level, $"{hintCharge.remaining}|{hintCharge.nextRecharge}");
        PlayerPrefs.Save();
    }

    private void RevealHint()
    {
        foreach (int cell in hintRoute)
        {
            if (layout.cells[cell].locked || TurnsForHint(cell) == 0) continue;
            hint = cell;
            hintCharge.remaining--;
            if (hintCharge.remaining == 0)
                hintCharge.nextRecharge = NowSeconds() + HintRechargeSeconds;
            SaveHintCharge();
            return;
        }
    }

    private static void DrawGameplayFrame(Rect rect, Color inside, float border)
    {
        Paint(rect, new Color32(54, 90, 120, 255));
        Paint(new Rect(rect.x + border, rect.y + border, rect.width - border * 2f, rect.height - border * 2f), inside);
    }

    private static void DrawFrame(Rect rect, Color inside)
    {
        Rounded(rect, new Color32(54, 90, 120, 255), 10f);
        Rounded(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width - 3f, rect.height - 3f), inside, 9f);
    }

    private void DrawMenu()
    {
        DrawFrame(new Rect(204, 36, 552, 528), Panel);
        Caption(new Rect(66, 54, 828, 28), "STATION CONTROL", 14, Idle);
        if (!string.IsNullOrEmpty(levelError))
            Caption(new Rect(212, 514, 536, 28), levelError, 13, Gold);

        switch (screen)
        {
            case ScreenMode.Home: DrawHome(); break;
            case ScreenMode.Pause: DrawPause(); break;
            case ScreenMode.Levels: DrawLevelSelect(); break;
            case ScreenMode.Settings: DrawSettings(); break;
            case ScreenMode.ConfirmQuit: DrawQuit(); break;
            case ScreenMode.Help: DrawHelp(); break;
            case ScreenMode.Finale: DrawFinale(); break;
        }
    }

    private void DrawHome()
    {
        Caption(new Rect(240, 104, 480, 70), "CIRCUIT RESCUE", 42, Bright);
        Caption(new Rect(240, 178, 480, 27), "Restore power to the station.", 17, Idle);
        Paint(new Rect(406, 220, 148, 2), Cyan);

        if (Button(new Rect(321, 249, 318, 44), "PLAY", true, true)) OpenLevel(1);
        int unlocked = Mathf.Clamp(PlayerPrefs.GetInt(SaveKey, 1), 1, 20);
        int last = Mathf.Clamp(PlayerPrefs.GetInt(LastLevelKey, unlocked), 1, unlocked);
        if (Button(new Rect(321, 303, 318, 40), "CONTINUE   /   " + last.ToString("00"))) OpenLevel(last);
        if (Button(new Rect(321, 353, 318, 40), "SELECT LEVEL")) OpenPanel(ScreenMode.Levels);
        if (Button(new Rect(321, 403, 153, 40), "OPTIONS")) OpenPanel(ScreenMode.Settings);
        if (Button(new Rect(485, 403, 154, 40), "QUIT")) OpenPanel(ScreenMode.ConfirmQuit);
        if (Button(new Rect(321, 451, 318, 36), "HOW TO PLAY")) OpenPanel(ScreenMode.Help);
        DrawProgress(513f);
    }

    private void DrawPause()
    {
        Caption(new Rect(260, 116, 440, 63), "PAUSED", 32, Bright);
        Caption(new Rect(260, 176, 440, 25), $"LEVEL {level:00} / 20", 15, Idle);
        if (Button(new Rect(321, 224, 318, 36), "RESUME")) SetScreen(ScreenMode.Play);
        if (Button(new Rect(321, 268, 318, 36), "SELECT LEVEL")) OpenPanel(ScreenMode.Levels);
        if (Button(new Rect(321, 312, 318, 36), "OPTIONS")) OpenPanel(ScreenMode.Settings);
        if (Button(new Rect(321, 356, 318, 36), "MAIN MENU")) SetScreen(ScreenMode.Home);
        if (Button(new Rect(321, 400, 318, 36), "QUIT GAME")) OpenPanel(ScreenMode.ConfirmQuit);
        if (Button(new Rect(321, 444, 318, 36), "HOW TO PLAY")) OpenPanel(ScreenMode.Help);
    }

    private void DrawLevelSelect()
    {
        Caption(new Rect(216, 99, 528, 58), TestMode ? "SELECT LEVEL / TEST MODE" : "SELECT LEVEL", 29, Bright);
        int unlocked = TestMode ? 20 : PlayerPrefs.GetInt(SaveKey, 1);
        int completed = PlayerPrefs.GetInt(CompletedKey, 0);
        for (int i = 0; i < 20; i++)
        {
            Rect cell = new Rect(230 + i % 5 * 102, 171 + i / 5 * 64, 92, 54);
            bool solved = (completed & (1 << i)) != 0;
            string state = solved ? "DONE" : i < unlocked ? "READY" : "LOCKED";
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && i < unlocked;
            bool selected = Button(cell, "");
            GUI.enabled = enabled;
            Caption(new Rect(cell.x, cell.y + 3, cell.width, 26), (i + 1).ToString("00"), 19,
                solved ? Cyan : i < unlocked ? Bright : Idle);
            Caption(new Rect(cell.x, cell.y + 30, cell.width, 17), state, 10, Idle);
            if (selected) { OpenLevel(i + 1); return; }
        }

        if (Button(new Rect(397, 448, 166, 35), "BACK")) SetScreen(returnScreen);
    }

    private void DrawSettings()
    {
        Caption(new Rect(216, 109, 528, 58), "OPTIONS", 29, Bright);
        WriteVolume("MUSIC", MusicKey, ref musicVolume, 206);
        float effects = EffectsVolume;
        WriteVolume("EFFECTS", EffectsKey, ref effects, 282);
        if (Button(new Rect(306, 354, 348, 36), reducedMotion ? "REDUCED MOTION: ON" : "REDUCED MOTION: OFF"))
        {
            reducedMotion = !reducedMotion;
            PlayerPrefs.SetInt(FlashKey, reducedMotion ? 1 : 0);
            PlayerPrefs.Save();
        }

        if (Button(new Rect(397, 416, 166, 35), "BACK")) SetScreen(returnScreen);
    }

    private void DrawHelp()
    {
        Caption(new Rect(216, 109, 528, 58), "HOW TO PLAY", 29, Bright);
        Caption(new Rect(224, 187, 512, 32), "Tap or click a tile to turn it clockwise.", 17, Bright);
        Caption(new Rect(224, 228, 512, 32), "Join the open ends to route power from the battery.", 16, Bright);
        Caption(new Rect(224, 270, 512, 32), "On two-target boards, power both outputs.", 16, Idle);
        Caption(new Rect(224, 302, 512, 26), "From level 4, each puzzle holds two hints.", 16, Idle);
        Caption(new Rect(224, 331, 512, 26), "Recharge starts after the last hint is used.", 16, Idle);
        if (Button(new Rect(397, 391, 166, 40), "BACK")) SetScreen(returnScreen);
    }

    private int CompletedCount()
    {
        int bits = PlayerPrefs.GetInt(CompletedKey, 0);
        // Earlier versions stored only the number of the furthest unlocked level.
        int inferred = Mathf.Clamp(PlayerPrefs.GetInt(SaveKey, 1) - 1, 0, 19);
        bits |= (1 << inferred) - 1;
        int count = 0;
        for (int i = 0; i < 20; i++)
            count += (bits >> i) & 1;
        return count;
    }

    private void DrawProgress(float y)
    {
        int completed = CompletedCount();
        Caption(new Rect(320, y - 19, 320, 21), $"{completed} / 20 LEVELS COMPLETE", 12, Idle);
        const float width = 250f;
        Rounded(new Rect(355, y + 6, width, 5), Edge, 2f);
        if (completed > 0) Rounded(new Rect(355, y + 6, width * completed / 20f, 5), Cyan, 2f);
    }

    private void DrawFinale()
    {
        if (TestMode)
            Caption(new Rect(220, 92, 520, 20), "TEST MODE", 12, Idle);

        Caption(new Rect(218, 112, 524, 30), "CHAPTER 01 COMPLETE", 17, Idle);
        Caption(new Rect(218, 146, 524, 56), "STATION ONLINE", 37, Cyan);
        DrawProgress(234f);

        DrawFrame(new Rect(266, 271, 428, 111), ScreenInk);
        Caption(new Rect(276, 280, 408, 23), "INCOMING SIGNAL", 12, Gold);
        Caption(new Rect(276, 307, 408, 28), "CHAPTER 02 / THE SILENT DECK", 20, Bright);
        Caption(new Rect(276, 342, 408, 24), "A signal is coming from beneath the station.", 14, Idle);
        Caption(new Rect(250, 393, 460, 23), "Chapter 02 is in development.", 13, Idle);

        if (Button(new Rect(321, 428, 318, 39), "REVISIT CHAPTER 01"))
            OpenPanel(ScreenMode.Levels);
        if (Button(new Rect(321, 475, 318, 39), "MAIN MENU", true, true))
            SetScreen(ScreenMode.Home);
    }

    private void DrawQuit()
    {
        Caption(new Rect(216, 143, 528, 58), "QUIT GAME?", 29, Bright);
        Caption(new Rect(216, 207, 528, 40), "Your campaign progress is saved.", 17, Idle);
        if (Button(new Rect(318, 285, 155, 40), "CANCEL")) SetScreen(returnScreen);
        if (Button(new Rect(487, 285, 155, 40), "QUIT"))
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }

    private void OpenPanel(ScreenMode panel)
    {
        returnScreen = screen;
        SetScreen(panel);
    }

    private void WriteVolume(string title, string key, ref float value, float y)
    {
        Caption(new Rect(306, y, 348, 24), title, 13, Idle, TextAnchor.MiddleLeft);
        float newValue = GUI.HorizontalSlider(new Rect(306, y + 28, 348, 20), value, 0f, 1f);
        if (Mathf.Approximately(value, newValue)) return;
        value = newValue;
        PlayerPrefs.SetFloat(key, value);
        PlayerPrefs.Save();
    }

    private static void DrawWire(Rect tile, int mask, Color color, float thickness = 1f)
    {
        Vector2 c = tile.center;
        float half = tile.width * 0.09f * thickness;
        if ((mask & 1) != 0) Paint(new Rect(c.x - half, tile.y, 2 * half, c.y - tile.y), color);
        if ((mask & 2) != 0) Paint(new Rect(c.x, c.y - half, tile.xMax - c.x, 2 * half), color);
        if ((mask & 4) != 0) Paint(new Rect(c.x - half, c.y, 2 * half, tile.yMax - c.y), color);
        if ((mask & 8) != 0) Paint(new Rect(tile.x, c.y - half, c.x - tile.x, 2 * half), color);
        float radius = tile.width * 0.15f * thickness;
        CircuitRescuePresentation.DrawNode(new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2), GuiDrawColor(color));
    }

    private void EnsureStyles()
    {
        if (labelStyle != null) return;
        labelStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        buttonStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
        hitStyle = GUIStyle.none;
    }

    private static void StyleSceneControls(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Transform toolbar = root.transform.Find("Game Controls");
            if (!toolbar) continue;

            foreach (Button button in toolbar.GetComponentsInChildren<Button>(true))
            {
                if (!button.image) continue;
                button.image.sprite = GetRoundedButton();
                button.image.type = Image.Type.Sliced;
                ColorBlock colors = button.colors;
                colors.normalColor = new Color32(30, 60, 82, 255);
                colors.highlightedColor = new Color32(48, 101, 125, 255);
                colors.pressedColor = new Color32(22, 104, 100, 255);
                colors.selectedColor = colors.highlightedColor;
                colors.disabledColor = new Color32(23, 39, 54, 255);
                button.colors = colors;
            }
        }
    }

    private static Sprite GetRoundedButton()
    {
        if (roundedButton) return roundedButton;
        const int size = 40;
        const float radius = 8f;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius));
            float dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius));
            byte alpha = (byte)(255f * Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy)));
            pixels[y * size + x] = new Color32(255, 255, 255, alpha);
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        roundedButton = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        return roundedButton;
    }

    private static void Rounded(Rect rect, Color color, float radius)
    {
        GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, GuiDrawColor(color), 0f, radius);
    }

    private bool Button(Rect rect, string text, bool available = true, bool primary = false)
    {
        bool previous = GUI.enabled;
        GUI.enabled = previous && available;
        bool pressed = GUI.Button(rect, GUIContent.none, hitStyle);
        bool enabled = GUI.enabled;
        GUI.enabled = previous;

        bool hover = enabled && rect.Contains(Event.current.mousePosition);
        Color fill = primary ? new Color32(22, 103, 105, 255) : new Color32(30, 60, 82, 255);
        if (hover) fill = Color.Lerp(fill, Cyan, 0.2f);
        Rounded(rect, enabled ? (primary ? Cyan : Edge) : Panel, 8f);
        Rounded(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
            enabled ? fill : ScreenInk, 7f);

        buttonStyle.normal.textColor = enabled ? Bright : Idle;
        GUI.Label(rect, text, buttonStyle);
        return pressed;
    }

    private void Caption(Rect rect, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter)
    {
        labelStyle.fontSize = size;
        labelStyle.alignment = align;
        labelStyle.normal.textColor = color;
        GUI.Label(rect, text, labelStyle);
    }

    // IMGUI's white-texture tint must be in the framebuffer's working color space.
    private static Color GuiDrawColor(Color authoredColor)
    {
        return QualitySettings.activeColorSpace == ColorSpace.Linear ? authoredColor.linear : authoredColor;
    }

    private static void Paint(Rect rect, Color color)
    {
        Color old = GUI.color;
        GUI.color = GuiDrawColor(color);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = old;
    }
}
