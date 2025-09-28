using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;


/// GameController: runtime demo controller for grid editing, unit placement, path preview and actions.
/// - Edit mode: paint tiles, place units, resize grid with sliders, orange frame overlay.
/// - Play mode: hover/path preview, move, attack, minimal move-to-attack behavior.
/// - All world overlays drawn with GL to be visible in Game view.

public class GameController : MonoBehaviour
{
    public GridMap Map;

    [Header("Raycasting Camera")]
    public Camera RaycastCamera; // camera used to raycast from mouse (assign or auto-detect)

    [Header("Units")]
    public UnitController PlayerPrefab;
    public UnitController EnemyPrefab;

    [Header("Input")]
    public KeyCode ToggleEditModeKey = KeyCode.Tab;

    [Header("State")]
    public bool EditMode = true;

    [Header("Hover Render (Game View)")]
    public bool DrawHoverInGame = true;
    public Color HoverFillColor = new Color(1f, 1f, 0f, 0.12f);
    public Color HoverOutlineColor = new Color(1f, 1f, 0f, 0.9f);
    public float HoverYOffset = 0.02f; // raise a bit to avoid z-fighting

    [Header("Path Render (Game View)")]
    public bool DrawPathInGame = true;
    public Color PathInColor = new Color(0.2f, 0.6f, 1f, 0.35f);
    public Color PathOutColor = new Color(1f, 0.5f, 0.2f, 0.35f);
    public float PathYOffset = 0.015f;

    [Header("Edit Mode Frame")]
    public bool DrawEditFrame = true;
    public Color EditFrameColor = new Color(1f, 0.55f, 0f, 0.9f);
    public float EditFrameThicknessPx = 4f;

    [Header("Runtime UI (Grid Size)")]
    public Slider WidthSlider;
    public Slider HeightSlider;
    public int MinWidth = 4;
    public int MaxWidth = 128;
    public int MinHeight = 4;
    public int MaxHeight = 128;

    UnitController _player;
    UnitController _enemy;

    readonly List<int> _tmpPath = new List<int>(256);

    // runtime hover cache
    bool _hasHover;
    int _hoverX, _hoverY;

    // runtime path preview cache (does NOT mutate unit path)
    readonly List<int> _previewPath = new List<int>(256);
    bool _hasPreviewPath;
    int _previewSplit; // steps within range

    // GL material for runtime hover/path drawing
    Material _lineMat;

    CameraController _camCtrl;
    bool _appliedCursorOnce;

    // UI root we create if sliders are null
    GameObject _uiRoot;
    bool _uiListenersAdded;

    void Awake()
    {
        if (Map == null) Map = FindFirstObjectByType<GridMap>();

        if (RaycastCamera == null) RaycastCamera = Camera.main;
        if (RaycastCamera == null) RaycastCamera = FindFirstObjectByType<Camera>();

        _camCtrl = FindFirstObjectByType<CameraController>();
        if (_camCtrl != null) { _camCtrl.LockCursor = false; _camCtrl.RequireRightMouse = true; }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;

        EnsureUnits();
        EnsureRuntimeUI();
        AttachUISliderListeners();
        SyncUISlidersFromMap();
        UpdateUISlidersVisibility();
    }

    void AttachUISliderListeners()
    {
        if (_uiListenersAdded) return;
        if (WidthSlider != null) WidthSlider.onValueChanged.AddListener(OnWidthSliderChanged);
        if (HeightSlider != null) HeightSlider.onValueChanged.AddListener(OnHeightSliderChanged);
        _uiListenersAdded = true;
    }

    void OnEnable() => SetupLineMaterial();

    void OnDisable()
    {
        if (_lineMat != null) { DestroyImmediate(_lineMat); _lineMat = null; }
    }

    void OnDestroy()
    {
        if (WidthSlider != null) WidthSlider.onValueChanged.RemoveListener(OnWidthSliderChanged);
        if (HeightSlider != null) HeightSlider.onValueChanged.RemoveListener(OnHeightSliderChanged);
    }

    /// <summary>
    /// Prepare material for GL overlays (transparent, no ZWrite, no culling).
    /// </summary>
    void SetupLineMaterial()
    {
        if (_lineMat != null) return;
        var shader = Shader.Find("Hidden/Internal-Colored");
        if (shader == null) return;
        _lineMat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        _lineMat.SetInt("_ZWrite", 0);
        _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
    }

    /// <summary>
    /// Spawn missing units on first/last traversable tiles.
    /// </summary>
    void EnsureUnits()
    {
        if (Map == null) return;
        if (_player == null && PlayerPrefab != null)
        {
            _player = Instantiate(PlayerPrefab); _player.IsEnemy = false; _player.Map = Map; PlaceOnFirstAvailable(_player, 0);
        }
        if (_enemy == null && EnemyPrefab != null)
        {
            _enemy = Instantiate(EnemyPrefab); _enemy.IsEnemy = true; _enemy.Map = Map; PlaceOnFirstAvailable(_enemy, Map.Size - 1, true);
        }
    }

    /// <summary>
    /// Create runtime Canvas and sliders if none assigned in inspector.
    /// </summary>
    void EnsureRuntimeUI()
    {
        if (WidthSlider != null && HeightSlider != null) return;

        // Create Canvas
        _uiRoot = new GameObject("RuntimeUI");
        var canvas = _uiRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _uiRoot.AddComponent<CanvasScaler>();
        _uiRoot.AddComponent<GraphicRaycaster>();

        // Ensure EventSystem exists
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
        }

        // Panel for sliders
        var panelGO = new GameObject("GridSizePanel");
        panelGO.transform.SetParent(_uiRoot.transform, false);
        var panelRT = panelGO.AddComponent<RectTransform>();
        panelRT.anchorMin = new Vector2(0, 1);
        panelRT.anchorMax = new Vector2(0, 1);
        panelRT.pivot = new Vector2(0, 1);
        panelRT.anchoredPosition = new Vector2(12, -12);
        panelRT.sizeDelta = new Vector2(260, 90);
        var vlg = panelGO.AddComponent<VerticalLayoutGroup>();
        vlg.childControlHeight = true; vlg.childControlWidth = true; vlg.childForceExpandHeight = false; vlg.childForceExpandWidth = true; vlg.spacing = 6;
        var cg = panelGO.AddComponent<ContentSizeFitter>();
        cg.horizontalFit = ContentSizeFitter.FitMode.PreferredSize; cg.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Create two labeled sliders
        WidthSlider = CreateLabeledSlider(panelGO.transform, "Width", MinWidth, MaxWidth, Map != null ? Map.Width : 16);
        HeightSlider = CreateLabeledSlider(panelGO.transform, "Height", MinHeight, MaxHeight, Map != null ? Map.Height : 10);
    }

    /// <summary>
    /// Helper: labeled slider row (TMP label + UI slider with basic visuals).
    /// </summary>
    Slider CreateLabeledSlider(Transform parent, string label, int min, int max, int value)
    {
        // Container
        var row = new GameObject(label + "Row");
        row.transform.SetParent(parent, false);
        var hlg = row.AddComponent<HorizontalLayoutGroup>();
        hlg.childControlHeight = true; hlg.childControlWidth = true; hlg.childForceExpandHeight = false; hlg.childForceExpandWidth = true; hlg.spacing = 6;
        var rowRT = row.GetComponent<RectTransform>();
        rowRT.sizeDelta = new Vector2(240, 24);

        // Label (TMP)
        var lblGO = new GameObject(label + "Label");
        lblGO.transform.SetParent(row.transform, false);
        var tmp = lblGO.AddComponent<TextMeshProUGUI>();
        tmp.text = label; tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.enableAutoSizing = true; tmp.fontSizeMin = 10; tmp.fontSizeMax = 24;
        if (TMP_Settings.defaultFontAsset != null) tmp.font = TMP_Settings.defaultFontAsset;
        var lblLayout = lblGO.AddComponent<LayoutElement>(); lblLayout.preferredWidth = 70;

        // Slider
        var sGO = new GameObject(label + "Slider");
        sGO.transform.SetParent(row.transform, false);
        var slider = sGO.AddComponent<Slider>();
        slider.minValue = min; slider.maxValue = max; slider.wholeNumbers = true; slider.value = value;
        // Background + Fill + Handle for visibility
        var bg = sGO.AddComponent<Image>(); bg.color = new Color(0f, 0f, 0f, 0.35f);
        var fillArea = new GameObject("FillArea"); fillArea.transform.SetParent(sGO.transform, false);
        var faRT = fillArea.AddComponent<RectTransform>(); faRT.anchorMin = new Vector2(0.05f, 0.25f); faRT.anchorMax = new Vector2(0.95f, 0.75f); faRT.offsetMin = faRT.offsetMax = Vector2.zero;
        var fill = new GameObject("Fill"); fill.transform.SetParent(fillArea.transform, false); var fillImg = fill.AddComponent<Image>(); fillImg.color = new Color(0.2f, 0.6f, 1f, 0.8f);
        var fillRT = fill.GetComponent<RectTransform>(); fillRT.anchorMin = new Vector2(0, 0); fillRT.anchorMax = new Vector2(1, 1); fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        var handle = new GameObject("Handle"); handle.transform.SetParent(sGO.transform, false); var handleImg = handle.AddComponent<Image>(); handleImg.color = Color.white; var handleRT = handle.GetComponent<RectTransform>(); handleRT.sizeDelta = new Vector2(12, 20); handleRT.anchorMin = handleRT.anchorMax = new Vector2(0.5f, 0.5f);
        slider.fillRect = fillImg.rectTransform; slider.handleRect = handleImg.rectTransform;

        return slider;
    }

    void SyncUISlidersFromMap()
    {
        if (Map == null) return;
        if (WidthSlider != null) WidthSlider.SetValueWithoutNotify(Mathf.Clamp(Map.Width, MinWidth, MaxWidth));
        if (HeightSlider != null) HeightSlider.SetValueWithoutNotify(Mathf.Clamp(Map.Height, MinHeight, MaxHeight));
    }

    void UpdateUISlidersVisibility()
    {
        if (_uiRoot != null) _uiRoot.SetActive(EditMode);
        if (WidthSlider != null) WidthSlider.gameObject.SetActive(EditMode);
        if (HeightSlider != null) HeightSlider.gameObject.SetActive(EditMode);
    }

    void OnWidthSliderChanged(float v)
    {
        if (Map == null) return;
        int newW = Mathf.Clamp(Mathf.RoundToInt(v), MinWidth, MaxWidth);
        Map.Resize(newW, Map.Height);
        TeleportUnitsIfOutOfBounds();
    }

    void OnHeightSliderChanged(float v)
    {
        if (Map == null) return;
        int newH = Mathf.Clamp(Mathf.RoundToInt(v), MinHeight, MaxHeight);
        Map.Resize(Map.Width, newH);
        TeleportUnitsIfOutOfBounds();
    }

    /// <summary>
    /// Keep units inside grid after resize; snap to world cell if valid, else teleport to nearest traversable cell.
    /// </summary>
    void TeleportUnitsIfOutOfBounds()
    {
        TeleportOrSnapIfNeeded(_player);
        TeleportOrSnapIfNeeded(_enemy);
    }

    void TeleportOrSnapIfNeeded(UnitController u)
    {
        if (u == null || Map == null) return;

        // First, snap logical cell to the unit's current world position (most reliable after resize)
        if (Map.WorldToCell(u.transform.position, out int wx, out int wy))
        {
            if (Map.IsPassableForMove(wx, wy))
            {
                u.SetCell(wx, wy);
                return;
            }
        }

        // If world position is out of bounds or not passable, find nearest traversable cell by world distance
        float best = float.MaxValue; int bx = 0, by = 0; bool found = false;
        Vector3 pos = u.transform.position;
        for (int y = 0; y < Map.Height; y++)
        {
            for (int x = 0; x < Map.Width; x++)
            {
                if (!Map.IsPassableForMove(x, y)) continue;
                float d = (Map.CellToWorldCenter(x, y) - pos).sqrMagnitude;
                if (d < best) { best = d; bx = x; by = y; found = true; }
            }
        }
        if (found) u.SetCell(bx, by);
    }

    /// <summary>
    /// Place the unit on the first/last traversable tile.
    /// </summary>
    void PlaceOnFirstAvailable(UnitController unit, int preferIndex, bool reverse = false)
    {
        int w = Map.Width; int start = Mathf.Clamp(preferIndex, 0, Map.Size - 1);
        if (Map.GetTile(start % w, start / w) == TileType.Traversable) { Map.FromIndex(start, out int sx, out int sy); unit.SetCell(sx, sy); return; }
        if (!reverse) { for (int i = 0; i < Map.Size; i++) { if (Map.GetTile(i % w, i / w) == TileType.Traversable) { Map.FromIndex(i, out int x, out int y); unit.SetCell(x, y); return; } } }
        else { for (int i = Map.Size - 1; i >= 0; i--) { if (Map.GetTile(i % w, i / w) == TileType.Traversable) { Map.FromIndex(i, out int x, out int y); unit.SetCell(x, y); return; } } }
    }

    void Update()
    {
        if (Map == null || _player == null) return;

        if (Input.GetKeyDown(ToggleEditModeKey)) { EditMode = !EditMode; UpdateUISlidersVisibility(); }

        if (!_appliedCursorOnce) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; _appliedCursorOnce = true; }

        if (RaycastCamera == null || !RaycastCamera.isActiveAndEnabled) { RaycastCamera = Camera.main; if (RaycastCamera == null) RaycastCamera = FindFirstObjectByType<Camera>(); }

        Ray ray = RaycastCamera != null ? RaycastCamera.ScreenPointToRay(Input.mousePosition) : new Ray(Vector3.zero, Vector3.forward);

        if (EditMode) { HandleEditMode(ray); _hasPreviewPath = false; }
        else { HandlePlayMode(ray); }

        if (Map.RayToCell(ray, out int hx, out int hy)) { _hasHover = true; _hoverX = hx; _hoverY = hy; }
        else { _hasHover = false; if (!EditMode) _hasPreviewPath = false; }
    }

    /// <summary>
    /// Edit mode: LMB cycles tile, Shift+LMB/RMB places player/enemy.
    /// </summary>
    void HandleEditMode(Ray ray)
    {
        if (!Map.RayToCell(ray, out int x, out int y)) return;
        bool placeUnits = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (placeUnits) { if (Input.GetMouseButton(0)) TryPlaceUnit(_player, x, y); if (Input.GetMouseButton(1)) TryPlaceUnit(_enemy, x, y); return; }
        if (Input.GetMouseButtonDown(0)) CycleTile(x, y);
    }

    void CycleTile(int x, int y)
    {
        var cur = Map.GetTile(x, y);
        Map.SetTile(x, y, cur == TileType.Traversable ? TileType.Obstacle : (cur == TileType.Obstacle ? TileType.Cover : TileType.Traversable));
    }

    void TryPlaceUnit(UnitController unit, int x, int y)
    { if (unit == null) return; if (Map.IsPassableForMove(x, y)) unit.SetCell(x, y); }

    /// <summary>
    /// Play mode: build previews, process move/attack input. Never step on occupied/non-traversable tiles.
    /// </summary>
    void HandlePlayMode(Ray ray)
    {
        _hasPreviewPath = false; // recompute each frame
        if (!Map.RayToCell(ray, out int tx, out int ty)) return;

        bool playerBusy = _player.IsMoving;
        int targetIndex = Map.ToIndex(tx, ty);

        // If clicked cell currently contains enemy, always treat as attack context
        if (_enemy != null && _enemy.CellX == tx && _enemy.CellY == ty)
        {
            HandleAttackContext(targetIndex, tx, ty, playerBusy);
            return;
        }

        // Build move preview but forbid entering non-traversable and occupied cells
        if (_player.TryBuildMovePath(targetIndex, _previewPath, i =>
        {
            // disallow stepping onto enemy tile
            if (_enemy != null && i == _enemy.GetIndex()) return false;
            // disallow stepping onto player tile (no self-overlap)
            if (i == _player.GetIndex()) return false;
            return true;
        }))
        {
            _previewSplit = Mathf.Min(_previewPath.Count - 1, _player.MoveRange);
            _hasPreviewPath = true;
        }

        if (!playerBusy && Input.GetMouseButtonDown(0))
        {
            // Final guard: tile must be unoccupied and traversable now
            if ((_enemy != null && _enemy.CellX == tx && _enemy.CellY == ty) || !Map.IsPassableForMove(tx, ty))
            {
                // If enemy – go to attack; if non-traversable – ignore click
                if (_enemy != null && _enemy.CellX == tx && _enemy.CellY == ty)
                {
                    HandleAttackContext(targetIndex, tx, ty, playerBusy);
                }
                return;
            }

            int steps = _previewPath.Count > 0 ? _previewPath.Count - 1 : int.MaxValue;
            if (steps <= _player.MoveRange)
            {
                var frozen = new List<int>(_previewPath);
                _player.SetPath(frozen);
                _player.MoveAlongCurrentPath(this);
            }
        }

        // NPC movement (RMB), blocked while NPC moving
        if (_enemy != null && !_enemy.IsMoving && _enemy.TryBuildMovePath(targetIndex, _tmpPath, i =>
        {
            // disallow stepping onto player tile and non-traversable
            if (i == _player.GetIndex()) return false;
            int x = i % Map.Width, y = i / Map.Width;
            return Map.IsPassableForMove(x, y);
        }))
        {
            if (Input.GetMouseButtonDown(1) && _tmpPath.Count - 1 <= _enemy.MoveRange)
            {
                // Target tile must be traversable and unoccupied by player
                if (!(_player.CellX == tx && _player.CellY == ty) && Map.IsPassableForMove(tx, ty))
                {
                    _enemy.SetPath(new List<int>(_tmpPath));
                    _enemy.MoveAlongCurrentPath(this);
                }
            }
        }
    }

    /// <summary>
    /// Attack flow: if in range -> kill. Else move minimal distance to get in range, then auto-attack.
    /// </summary>
    void HandleAttackContext(int targetIndex, int tx, int ty, bool playerBusy)
    {
        if (_player.TryBuildAttackPath(targetIndex, _previewPath))
        {
            _previewSplit = Mathf.Min(_previewPath.Count - 1, _player.AttackRange);
            _hasPreviewPath = true;
        }
        if (!playerBusy && Input.GetMouseButtonDown(0))
        {
            int steps = _previewPath.Count > 0 ? _previewPath.Count - 1 : int.MaxValue;
            if (steps <= _player.AttackRange)
            {
                if (_enemy != null && _enemy.CellX == tx && _enemy.CellY == ty)
                    Destroy(_enemy.gameObject);
            }
            else
            {
                // Move just enough to reach attack range, then attack automatically
                MoveToBestAttackPositionAndAttack(tx, ty);
            }
        }
    }

    /// <summary>
    /// Find earliest step along path-to-enemy from which enemy is within AttackRange and within MoveRange.
    /// Move there and auto-attack (if enemy still present).
    /// </summary>
    void MoveToBestAttackPositionAndAttack(int enemyX, int enemyY)
    {
        int ex = enemyX, ey = enemyY;
        int enemyIndex = Map.ToIndex(ex, ey);
        int playerStart = _player.GetIndex();

        // 1) Build a move path to the enemy tile, allowing the enemy tile only as the final node
        _tmpPath.Clear();
        bool havePathToEnemy = Pathfinder.FindPath(
            Map,
            playerStart,
            enemyIndex,
            idx =>
            {
                // allow moving through normal move-passable tiles; allow enemy tile only as goal (will be truncated)
                int x = idx % Map.Width, y = idx / Map.Width;
                return Map.IsPassableForMove(x, y) || idx == enemyIndex;
            },
            _tmpPath);

        if (!havePathToEnemy || _tmpPath.Count <= 1)
            return;

        // 2) Find the earliest step along that path (minimal movement) from which enemy is within attack range
        int stopStep = -1; // index into _tmpPath list
        int maxStep = Mathf.Min(_player.MoveRange, _tmpPath.Count - 2); // -2 to never pick the enemy tile (last index)
        for (int i = 0; i <= maxStep; i++)
        {
            int here = _tmpPath[i];
            if (here == enemyIndex) break; // safety
            int attackSteps = Pathfinder.GetPathLength(Map, here, enemyIndex, idx => Map.IsPassableForAttack(idx % Map.Width, idx / Map.Width));
            if (attackSteps != int.MaxValue && attackSteps <= _player.AttackRange)
            {
                stopStep = i; break;
            }
        }

        if (stopStep < 0)
        {
            // No reachable tile within move range that can attack this turn
            return;
        }

        // 3) Build the truncated move path [0..stopStep]
        var movePath = new List<int>(stopStep + 1);
        for (int i = 0; i <= stopStep; i++) movePath.Add(_tmpPath[i]);

        // 4) Execute: move then attack automatically (if enemy still there)
        StartCoroutine(Co_MoveThenAttack(movePath, ex, ey));

        // Optional: show preview while moving
        _previewPath.Clear(); _previewPath.AddRange(movePath);
        _previewSplit = Mathf.Min(movePath.Count - 1, _player.MoveRange);
        _hasPreviewPath = true;
    }

    IEnumerator Co_MoveThenAttack(List<int> movePath, int enemyX, int enemyY)
    {
        _player.SetPath(movePath);
        yield return _player.MoveAlongCurrentPath(this);
        // Attack if enemy still present in that cell
        if (_enemy != null && _enemy.CellX == enemyX && _enemy.CellY == enemyY)
        {
            Destroy(_enemy.gameObject);
        }
    }

    /// <summary>
    /// World overlays (hover + path) + screen-space edit frame.
    /// </summary>
    void OnRenderObject()
    {
        if (!Application.isPlaying) return; if (_lineMat == null || Map == null) return;
        _lineMat.SetPass(0);

        // World overlays (hover + path)
        GL.PushMatrix(); GL.MultMatrix(Matrix4x4.identity);
        var origin = Map.transform.position;

        if (DrawHoverInGame && _hasHover)
        {
            float hy = origin.y + HoverYOffset; float hx0 = origin.x + _hoverX * Map.CellSize + 0.01f; float hz0 = origin.z + _hoverY * Map.CellSize + 0.01f; float hx1 = origin.x + (_hoverX + 1) * Map.CellSize - 0.01f; float hz1 = origin.z + (_hoverY + 1) * Map.CellSize - 0.01f;
            GL.Begin(GL.TRIANGLES); GL.Color(HoverFillColor); GL.Vertex3(hx0, hy, hz0); GL.Vertex3(hx1, hy, hz0); GL.Vertex3(hx1, hy, hz1); GL.Vertex3(hx0, hy, hz0); GL.Vertex3(hx1, hy, hz1); GL.Vertex3(hx0, hy, hz1); GL.End();
            GL.Begin(GL.LINES); GL.Color(HoverOutlineColor); GL.Vertex3(hx0, hy, hz0); GL.Vertex3(hx1, hy, hz0); GL.Vertex3(hx1, hy, hz0); GL.Vertex3(hx1, hy, hz1); GL.Vertex3(hx1, hy, hz1); GL.Vertex3(hx0, hy, hz1); GL.Vertex3(hx0, hy, hz1); GL.Vertex3(hx0, hy, hz0); GL.End();
        }
        if (DrawPathInGame && _hasPreviewPath && _previewPath.Count > 0)
        {
            float py = origin.y + PathYOffset; int inNodes = Mathf.Min(_previewSplit + 1, _previewPath.Count);
            GL.Begin(GL.TRIANGLES);
            for (int i = 0; i < _previewPath.Count; i++)
            {
                var col = (i < inNodes) ? PathInColor : PathOutColor; GL.Color(col);
                Map.FromIndex(_previewPath[i], out int px, out int pyc);
                float x0 = origin.x + px * Map.CellSize + 0.02f; float z0 = origin.z + pyc * Map.CellSize + 0.02f; float x1 = origin.x + (px + 1) * Map.CellSize - 0.02f; float z1 = origin.z + (pyc + 1) * Map.CellSize - 0.02f;
                GL.Vertex3(x0, py, z0); GL.Vertex3(x1, py, z0); GL.Vertex3(x1, py, z1); GL.Vertex3(x0, py, z0); GL.Vertex3(x1, py, z1); GL.Vertex3(x0, py, z1);
            }
            GL.End();
        }
        GL.PopMatrix();

        // Screen-space edit frame
        if (EditMode && DrawEditFrame)
        {
            GL.PushMatrix();
            GL.LoadOrtho();
            float tV = Mathf.Max(1f, EditFrameThicknessPx) / Screen.height; // vertical thickness in normalized space
            float tH = Mathf.Max(1f, EditFrameThicknessPx) / Screen.width;  // horizontal thickness in normalized space
            GL.Begin(GL.TRIANGLES);
            GL.Color(EditFrameColor);
            // Top
            Quad(0f, 1f - tV, 1f, 1f);
            // Bottom
            Quad(0f, 0f, 1f, tV);
            // Left
            Quad(0f, 0f, tH, 1f);
            // Right
            Quad(1f - tH, 0f, 1f, 1f);
            GL.End();
            GL.PopMatrix();
        }

        void Quad(float x0, float y0, float x1, float y1)
        {
            GL.Vertex3(x0, y0, 0);
            GL.Vertex3(x1, y0, 0);
            GL.Vertex3(x1, y1, 0);
            GL.Vertex3(x0, y0, 0);
            GL.Vertex3(x1, y1, 0);
            GL.Vertex3(x0, y1, 0);
        }
    }
}
