using UnityEngine;

// Simple, low-overhead first-person camera controller
// - Mouse look (yaw/pitch)
// - WASD movement with Shift sprint
// - Optional collision via CharacterController (auto-add/configure)
// - Middle mouse drag pan and mouse wheel zoom
// Designed to be minimal and friendly to low-end hardware
public class CameraController : MonoBehaviour
{
    [Header("Look")]
    public float MouseSensitivity = 1f;      // mouse sensitivity multiplier
    public bool InvertY = false;             // invert vertical mouse
    public bool RequireRightMouse = false;   // rotate only while RMB is held (useful in editor/UI)

    [Header("Pitch Limits")]
    public float MinPitch = -89f;            // min pitch (down)
    public float MaxPitch = 89f;             // max pitch (up)

    [Header("Movement")]
    public float MoveSpeed = 5f;             // base WASD speed
    public float SprintMultiplier = 2f;      // speed multiplier while holding Shift
    public bool HorizontalOnly = true;       // move only on horizontal plane

    [Header("Collision (CharacterController)")]
    public bool UseCollision = true;                 // enable collision handling
    public bool AutoAddCharacterController = true;   // add CharacterController automatically if missing
    public float ControllerRadius = 0.3f;
    public float ControllerHeight = 0.7f;            // height centered on camera
    public float ControllerStepOffset = 0.1f;
    public float ControllerSkinWidth = 0.03f;

    [Header("Pan & Zoom")]
    public bool EnableMiddleMousePan = true; // hold MMB to pan like WASD using mouse delta
    public float PanSpeed = 0.5f;            // world units per mouse delta unit
    public bool UseWheelZoom = true;         // mouse wheel moves camera along forward
    public float WheelZoomSpeed = 2f;        // world units per scroll tick
    public bool InvertWheel = false;         // invert wheel direction

    [Header("UX")]
    public bool LockCursor = true;            // lock & hide cursor on play

    // internal state
    Transform _tr;
    CharacterController _cc;
    float _yaw;    // Y rotation in degrees [-inf..inf]
    float _pitch;  // X rotation in degrees clamped to [MinPitch..MaxPitch]

    void Awake()
    {
        _tr = transform;

        // Initialize angles from current rotation
        var e = _tr.eulerAngles;
        _yaw = Normalize180(e.y);
        _pitch = Mathf.Clamp(Normalize180(e.x), MinPitch, MaxPitch);

        // Setup CharacterController if collisions are enabled
        if (UseCollision)
        {
            _cc = GetComponent<CharacterController>();
            if (_cc == null && AutoAddCharacterController)
            {
                _cc = gameObject.AddComponent<CharacterController>();
            }
            ConfigureCharacterController();
        }

        if (LockCursor)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void OnDestroy()
    {
        if (LockCursor)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    void ConfigureCharacterController()
    {
        if (_cc == null) return;
        float radius = Mathf.Max(0.01f, ControllerRadius);
        float height = Mathf.Max(radius * 2f + 0.02f, ControllerHeight);
        _cc.radius = radius;
        _cc.height = height;
        _cc.center = Vector3.zero; // centered at camera position
        _cc.stepOffset = Mathf.Clamp(ControllerStepOffset, 0f, height * 0.5f);
        _cc.skinWidth = Mathf.Max(0.005f, ControllerSkinWidth);
        _cc.detectCollisions = true;
#if UNITY_2020_1_OR_NEWER
        _cc.enableOverlapRecovery = true;
#endif
        _cc.slopeLimit = 89f;
        _cc.minMoveDistance = 0f;
    }

    void Update()
    {
        // Mouse look
        HandleLook();

        // Middle mouse pan and wheel zoom
        HandleMiddleMousePan();
        HandleWheelZoom();

        // WASD movement
        HandleMove();
    }

    void HandleLook()
    {
        if (RequireRightMouse && !Input.GetMouseButton(1)) return;

        float dx = Input.GetAxisRaw("Mouse X") * MouseSensitivity;
        float dy = Input.GetAxisRaw("Mouse Y") * MouseSensitivity * (InvertY ? 1f : -1f);

        if (dx != 0f) _yaw += dx;
        if (dy != 0f) _pitch = Mathf.Clamp(_pitch + dy, MinPitch, MaxPitch);

        _tr.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
    }

    void HandleMove()
    {
        float h = Input.GetAxisRaw("Horizontal");   // A/D
        float v = Input.GetAxisRaw("Vertical");     // W/S
        if (h == 0f && v == 0f) return;

        Vector3 right = _tr.right;
        Vector3 fwd = _tr.forward;
        if (HorizontalOnly)
        {
            right.y = 0f; fwd.y = 0f;
            right.Normalize(); fwd.Normalize();
        }

        Vector3 dir = right * h + fwd * v;
        if (dir.sqrMagnitude > 1f) dir.Normalize();

        float speed = MoveSpeed;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            speed *= SprintMultiplier;

        ApplyMove(dir * speed * Time.deltaTime);
    }

    void HandleMiddleMousePan()
    {
        if (!EnableMiddleMousePan || !Input.GetMouseButton(2)) return;

        // Use raw mouse deltas so it works both with locked and unlocked cursor
        float dx = Input.GetAxisRaw("Mouse X");
        float dy = Input.GetAxisRaw("Mouse Y");
        if (dx == 0f && dy == 0f) return;

        Vector3 right = _tr.right;
        Vector3 fwd = _tr.forward;
        if (HorizontalOnly)
        {
            right.y = 0f; fwd.y = 0f; right.Normalize(); fwd.Normalize();
        }

        // Drag scene under the cursor (invert direction)
        Vector3 move = (-right * dx - fwd * dy) * PanSpeed;
        ApplyMove(move);
    }

    void HandleWheelZoom()
    {
        if (!UseWheelZoom) return;
        float scroll = Input.mouseScrollDelta.y;
        if (scroll == 0f) return;
        float dir = InvertWheel ? -1f : 1f;
        Vector3 move = _tr.forward * (scroll * dir * WheelZoomSpeed);
        ApplyMove(move);
    }

    void ApplyMove(Vector3 move)
    {
        if (move.sqrMagnitude == 0f) return;
        if (UseCollision && _cc != null) _cc.Move(move); else _tr.position += move;
    }

    static float Normalize180(float angle)
    {
        return Mathf.DeltaAngle(0f, angle);
    }
}