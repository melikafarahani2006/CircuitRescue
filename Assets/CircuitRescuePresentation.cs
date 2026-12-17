using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

internal sealed class CircuitRescuePresentation
{
    private static Texture2D circle;
    private Camera sceneCamera;
    private Vector3 landscapeCameraPosition, landscapeBackdropScale;
    private float landscapeCameraSize;
    private Transform backdropTransform;
    private HeadingLayout title, subtitle;

    private struct HeadingLayout
    {
        private RectTransform rect;
        private Vector2 anchorMin, anchorMax, offsetMin, offsetMax;

        public HeadingLayout(Transform item)
        {
            rect = item as RectTransform;
            anchorMin = rect ? rect.anchorMin : Vector2.zero;
            anchorMax = rect ? rect.anchorMax : Vector2.one;
            offsetMin = rect ? rect.offsetMin : Vector2.zero;
            offsetMax = rect ? rect.offsetMax : Vector2.zero;
        }

        public void Apply(bool portrait, float bottom, float top)
        {
            if (!rect) return;
            rect.anchorMin = portrait ? new Vector2(0.06f, bottom) : anchorMin;
            rect.anchorMax = portrait ? new Vector2(0.94f, top) : anchorMax;
            rect.offsetMin = portrait ? Vector2.zero : offsetMin;
            rect.offsetMax = portrait ? Vector2.zero : offsetMax;
        }
    }
    private RectTransform content;
    private CanvasScaler scaler;
    private int lastWidth, lastHeight;
    private Rect lastSafe;
    private RectTransform toolbar;
    private Button undoButton, resetButton, menuButton, nextButton;
    private SpriteRenderer boardFrame;
    private TMP_Text idleMessage;
    private GameObject successMessage;
    private CircuitBoard board;
    private Rect GameRect { get; set; }

    private Texture2D backdrop, battery, lamp, door;
    public Texture2D Battery => Load(ref battery, "PowerBattery");
    public Texture2D Lamp => Load(ref lamp, "StationLamp");
    public Texture2D Door => Load(ref door, "AirlockFrame");

    public void BindScene(Scene scene, UnityAction openMenu)
    {
        sceneCamera = null;
        backdropTransform = null;
        title = default;
        subtitle = default;
        content = null;
        scaler = null;
        toolbar = null;
        undoButton = null;
        resetButton = null;
        menuButton = null;
        nextButton = null;
        boardFrame = null;
        idleMessage = null;
        successMessage = null;
        board = null;
        lastWidth = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.CompareTag("MainCamera")) sceneCamera = root.GetComponent<Camera>();
            if (root.name == "BoardFrame") boardFrame = root.GetComponent<SpriteRenderer>();
            if (!board) board = root.GetComponentInChildren<CircuitBoard>(true);
            if (!root.TryGetComponent(out Canvas canvas) || canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                continue;

            scaler = root.GetComponent<CanvasScaler>();
            if (!scaler) scaler = root.AddComponent<CanvasScaler>();
            var area = new GameObject("Responsive Game Area", typeof(RectTransform));
            content = (RectTransform)area.transform;
            content.SetParent(root.transform, false);
            for (int i = root.transform.childCount - 2; i >= 0; i--)
            {
                Transform child = root.transform.GetChild(i);
                child.SetParent(content, false);
                child.SetAsFirstSibling();
            }
        }

        if (content)
        {
            title = new HeadingLayout(content.Find("GameTitle"));
            subtitle = new HeadingLayout(content.Find("LevelTitle"));
            if (board) CreateToolbar(openMenu);
        }

        if (sceneCamera)
        {
            landscapeCameraPosition = sceneCamera.transform.position;
            landscapeCameraSize = sceneCamera.orthographicSize;
            backdropTransform = sceneCamera.transform.Find("StationBackdrop");
            if (backdropTransform) landscapeBackdropScale = backdropTransform.localScale;
            CreateBackgroundCamera();
        }
        UpdateSceneLayout();
    }

    private void CreateBackgroundCamera()
    {
        if (sceneCamera.transform.Find("Viewport Background")) return;

        var background = new GameObject("Viewport Background", typeof(Camera));
        background.transform.SetParent(sceneCamera.transform, false);
        Camera clear = background.GetComponent<Camera>();
        clear.depth = sceneCamera.depth - 1f;
        clear.cullingMask = 0;
        clear.clearFlags = CameraClearFlags.SolidColor;
        clear.backgroundColor = new Color32(9, 20, 32, 255);
    }

    private void CreateToolbar(UnityAction openMenu)
    {
        foreach (Button button in content.GetComponentsInChildren<Button>(true))
            if (button.name == "ResetButton") { resetButton = button; break; }
        if (!resetButton) return;

        Transform success = content.Find("SuccessMessage");
        successMessage = success ? success.gameObject : null;
        Button originalNext = success ? success.GetComponentInChildren<Button>(true) : null;

        var strip = new GameObject("Game Controls", typeof(RectTransform), typeof(Image));
        toolbar = (RectTransform)strip.transform;
        toolbar.SetParent(content.parent, false);
        Image frame = strip.GetComponent<Image>();
        frame.color = new Color32(54, 90, 120, 255);
        frame.raycastTarget = false;

        var fill = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        RectTransform fillRect = (RectTransform)fill.transform;
        fillRect.SetParent(toolbar, false);
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.one;
        fillRect.offsetMax = -Vector2.one;
        Image fillImage = fill.GetComponent<Image>();
        fillImage.color = new Color32(16, 31, 48, 255);
        fillImage.raycastTarget = false;

        undoButton = CopyButton(resetButton, "Undo", board.UndoRotation);
        menuButton = CopyButton(resetButton, "Menu", openMenu);
        if (originalNext)
        {
            nextButton = CopyButton(originalNext, "Next Level", null);
            originalNext.gameObject.SetActive(false);
            nextButton.gameObject.SetActive(false);
        }

        resetButton.transform.SetParent(toolbar, false);
        Transform oldBar = content.Find("ControlBar");
        if (oldBar) oldBar.gameObject.SetActive(false);

        if (success)
        {
            success.SetParent(toolbar, false);
            PlaceStatus((RectTransform)success);
            TMP_Text existingLabel = success.GetComponent<TMP_Text>();
            if (existingLabel)
            {
                var idle = new GameObject("Idle Status", typeof(RectTransform), typeof(TextMeshProUGUI));
                idle.transform.SetParent(toolbar, false);
                idleMessage = idle.GetComponent<TMP_Text>();
                idleMessage.font = existingLabel.font;
                idleMessage.text = "AWAITING POWER";
                idleMessage.color = new Color32(171, 197, 216, 255);
                PlaceStatus(idleMessage.rectTransform);
            }
        }

        LayoutButtons(false);
    }

    private static void PlaceStatus(RectTransform rect)
    {
        rect.anchorMin = new Vector2(0.03f, 0.70f);
        rect.anchorMax = new Vector2(0.97f, 0.98f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        TMP_Text label = rect.GetComponent<TMP_Text>();
        if (label)
        {
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
        }
    }

    private void LayoutButtons(bool showNext)
    {
        int count = showNext ? 4 : 3;
        PlaceButton(undoButton, 0, count);
        PlaceButton(resetButton, 1, count);
        PlaceButton(menuButton, 2, count);
        if (showNext) PlaceButton(nextButton, 3, count);
    }

    private Button CopyButton(Button original, string caption, UnityAction action)
    {
        Button copy = UnityEngine.Object.Instantiate(original, toolbar, false);
        copy.name = caption;
        copy.gameObject.SetActive(true);
        if (action != null)
        {
            copy.onClick = new Button.ButtonClickedEvent();
            copy.onClick.AddListener(action);
        }

        TMP_Text label = copy.GetComponentInChildren<TMP_Text>(true);
        if (label)
        {
            label.text = caption.ToUpperInvariant();
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10;
            label.fontSizeMax = 23;
            label.raycastTarget = false;
        }
        return copy;
    }

    private static void PlaceButton(Button button, int column, int count)
    {
        if (button.image)
        {
            button.image.sprite = null;
            button.image.type = Image.Type.Simple;
            button.image.color = Color.white;
        }

        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color32(33, 61, 83, 255);
        colors.highlightedColor = new Color32(51, 96, 123, 255);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color32(20, 45, 64, 255);
        colors.disabledColor = new Color32(25, 43, 61, 255);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        float slot = 1f / count;
        RectTransform rect = (RectTransform)button.transform;
        rect.anchorMin = new Vector2(column * slot + 0.009f, 0.08f);
        rect.anchorMax = new Vector2((column + 1) * slot - 0.009f, 0.69f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    public void UpdateSceneLayout()
    {
        int width = Screen.width, height = Screen.height;
        Rect safe = SafeGuiRect();
        if (undoButton) undoButton.interactable = board && board.CanUndo;
        bool solved = successMessage && successMessage.activeSelf;
        if (idleMessage && idleMessage.gameObject.activeSelf == solved)
            idleMessage.gameObject.SetActive(!solved);
        if (nextButton && nextButton.gameObject.activeSelf != solved)
        {
            nextButton.gameObject.SetActive(solved);
            LayoutButtons(solved);
        }
        if (width <= 0 || height <= 0 || (lastWidth == width && lastHeight == height && lastSafe == safe)) return;
        lastWidth = width;
        lastHeight = height;
        lastSafe = safe;
        bool portrait = safe.height > safe.width;
        float toolbarHeight = !toolbar ? 0f : portrait
            ? Mathf.Clamp(safe.width * 0.21f, 64f, safe.height * 0.22f)
            : Mathf.Min(70f, safe.height * 0.25f);
        Rect viewportArea = safe;
        viewportArea.height -= toolbarHeight;
        GameRect = portrait ? safe : Fit(viewportArea, 16, 10);

        Rect viewport = NormalizedRect(GameRect, width, height);
        if (sceneCamera)
        {
            sceneCamera.rect = viewport;
            ConfigureCamera(portrait);
        }

        if (toolbar)
        {
            Rect boardArea = ProjectBoard();
            float barHeight = toolbarHeight - 4f;
            float top = boardArea.yMax + (portrait ? safe.width * 0.055f : 6f);
            if (portrait) top = Mathf.Max(top, safe.y + safe.height * 0.76f);
            top = Mathf.Min(top, safe.yMax - barHeight - (portrait ? safe.height * 0.035f : 0f));
            var bar = new Rect(boardArea.x, top, boardArea.width, barHeight);
            Rect anchors = NormalizedRect(bar, width, height);
            toolbar.anchorMin = anchors.min;
            toolbar.anchorMax = anchors.max;
            toolbar.offsetMin = Vector2.zero;
            toolbar.offsetMax = Vector2.zero;
        }

        if (content)
        {
            content.anchorMin = viewport.min;
            content.anchorMax = viewport.max;
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = Mathf.Max(0.1f, GameRect.width / (portrait ? 420f : 760f));
            title.Apply(portrait, 0.89f, 0.96f);
            subtitle.Apply(portrait, 0.83f, 0.89f);
            if (toolbar)
            {
                foreach (TMP_Text label in toolbar.GetComponentsInChildren<TMP_Text>(true))
                {
                    label.enableAutoSizing = true;
                    label.fontSizeMin = portrait ? 10f : 9f / scaler.scaleFactor;
                    label.fontSizeMax = portrait ? 16f : 15f / scaler.scaleFactor;
                }
            }
        }
    }

    private void ConfigureCamera(bool portrait)
    {
        sceneCamera.aspect = GameRect.width / GameRect.height;
        sceneCamera.orthographicSize = landscapeCameraSize;
        sceneCamera.transform.position = landscapeCameraPosition;
        if (portrait && boardFrame)
        {
            Bounds bounds = boardFrame.bounds;
            float sizeForWidth = bounds.size.x / (2f * sceneCamera.aspect * 0.90f);
            float sizeForHeight = bounds.size.y / (2f * 0.54f);
            sceneCamera.orthographicSize = Mathf.Max(sizeForWidth, sizeForHeight);
            sceneCamera.transform.position = new Vector3(bounds.center.x,
                bounds.center.y - sceneCamera.orthographicSize * 0.08f, landscapeCameraPosition.z);
        }

        if (backdropTransform)
        {
            float vertical = sceneCamera.orthographicSize / landscapeCameraSize;
            float horizontal = vertical * sceneCamera.aspect / 1.6f;
            backdropTransform.localScale = landscapeBackdropScale * Mathf.Max(horizontal, vertical);
        }
    }

    private Rect ProjectBoard()
    {
        if (!sceneCamera || !boardFrame) return GameRect;
        Bounds bounds = boardFrame.bounds;
        Vector3 left = sceneCamera.WorldToViewportPoint(bounds.min);
        Vector3 right = sceneCamera.WorldToViewportPoint(bounds.max);
        return Rect.MinMaxRect(GameRect.x + left.x * GameRect.width, GameRect.yMax - right.y * GameRect.height,
            GameRect.x + right.x * GameRect.width, GameRect.yMax - left.y * GameRect.height);
    }

    private static Rect NormalizedRect(Rect area, int width, int height)
    {
        return new Rect(area.x / width, 1f - area.yMax / height, area.width / width, area.height / height);
    }

    public void DrawBackdrop(Rect rect)
    {
        Texture2D texture = Load(ref backdrop, "StationBackdrop");
        if (texture) GUI.DrawTexture(rect, texture, ScaleMode.ScaleAndCrop, false);
    }

    public void DrawIcon(Rect rect, Texture2D texture, Color tint)
    {
        if (texture) DrawTinted(rect, texture, tint);
    }

    public static void DrawNode(Rect rect, Color color)
    {
        if (!circle)
        {
            const int size = 32;
            circle = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float radius = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(15.5f - radius)));
            }
            circle.SetPixels32(pixels);
            circle.Apply(false, true);
        }
        DrawTinted(rect, circle, color);
    }

    private static void DrawTinted(Rect rect, Texture2D texture, Color tint)
    {
        Color old = GUI.color;
        GUI.color = tint;
        GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit, true);
        GUI.color = old;
    }

    private static Texture2D Load(ref Texture2D texture, string name)
    {
        if (!texture) texture = Resources.Load<Texture2D>("CircuitRescuePresentation/" + name);
        return texture;
    }

    public static Rect SafeGuiRect()
    {
        Rect safe = Screen.safeArea;
        if (safe.width <= 0 || safe.height <= 0)
            return new Rect(0, 0, Screen.width, Screen.height);
        return new Rect(safe.x, Screen.height - safe.yMax, safe.width, safe.height);
    }

    public static Rect Fit(Rect area, float width, float height)
    {
        float scale = Mathf.Min(area.width / width, area.height / height);
        Vector2 size = new Vector2(width * scale, height * scale);
        return new Rect(area.center - size * 0.5f, size);
    }

    public static Matrix4x4 Matrix(Rect frame, float width, float horizontalOffset)
    {
        float scale = frame.width / width;
        return Matrix4x4.TRS(new Vector3(frame.x + horizontalOffset * scale, frame.y, 0),
            Quaternion.identity, new Vector3(scale, scale, 1));
    }
}
