using System.Collections;
using System.Collections.Generic;
using UnityEngine;


/// Simple grid-based unit: computes/executes paths, rotates while moving, toggles walking animation.
/// Movement is 4-neighbour, no diagonals.

public class UnitController : MonoBehaviour
{
    public GridMap Map;

    [Header("Ranges")]
    public int MoveRange = 6;
    public int AttackRange = 4;

    [Header("Visuals")]
    public Color MovePathColor = new Color(0.2f, 0.7f, 1f, 1f);
    public Color OutOfRangeColor = new Color(1f, 0.5f, 0.2f, 1f);
    public Color AttackPathColor = new Color(1f, 0.2f, 0.2f, 1f);
    public float PathY = 0.05f;
    public float MoveSpeed = 3f;

    [Header("Unit Tagging")]
    public bool IsEnemy = false;

    [Header("Animation (optional)")]
    public Animator Animator;           // assign if model has animator
    public string WalkParam = "Walking";// bool or float param to toggle walking
    public float TurnSpeed = 720f;      // deg/sec rotating toward movement

    public int CellX { get; private set; }
    public int CellY { get; private set; }

    public bool IsMoving { get; private set; }

    readonly List<int> _path = new List<int>(256);

    void Awake()
    {
        if (Map == null) Map = FindFirstObjectByType<GridMap>();
        SnapToGrid();
        if (Animator == null) Animator = GetComponentInChildren<Animator>();
    }

    public void SetCell(int x, int y)
    {
        CellX = x; CellY = y;
        transform.position = Map.CellToWorldCenter(x, y);
    }

    public void SnapToGrid()
    {
        if (Map != null && Map.WorldToCell(transform.position, out int x, out int y))
            SetCell(x, y);
    }

    public int GetIndex() => Map.ToIndex(CellX, CellY);

    // Build path for preview without mutating internal path
    public bool TryBuildMovePath(int targetIndex, List<int> pathOut)
        => TryBuildMovePath(targetIndex, pathOut, null);

    public bool TryBuildMovePath(int targetIndex, List<int> pathOut, System.Func<int, bool> extraCanEnter)
    {
        if (pathOut == null) return false;
        pathOut.Clear();
        int start = GetIndex();
        return Pathfinder.FindPath(Map, start, targetIndex, i =>
        {
            int x = i % Map.Width, y = i / Map.Width;
            if (!Map.IsPassableForMove(x, y)) return false;
            return extraCanEnter == null || extraCanEnter(i);
        }, pathOut);
    }

    public bool TryBuildAttackPath(int targetIndex, List<int> pathOut)
    {
        if (pathOut == null) return false;
        pathOut.Clear();
        int start = GetIndex();
        return Pathfinder.FindPath(Map, start, targetIndex, i => Map.IsPassableForAttack(i % Map.Width, i / Map.Width), pathOut);
    }

    // Legacy helpers (internal path)
    public bool ComputeMovePathTo(int targetIndex, out int inRangeSteps)
    {
        _path.Clear();
        int start = GetIndex();
        bool ok = Pathfinder.FindPath(Map, start, targetIndex, i => Map.IsPassableForMove(i % Map.Width, i / Map.Width), _path);
        inRangeSteps = ok ? Mathf.Max(0, _path.Count - 1) : int.MaxValue;
        return ok;
    }

    public bool ComputeAttackPathTo(int targetIndex, out int steps)
    {
        _path.Clear();
        int start = GetIndex();
        bool ok = Pathfinder.FindPath(Map, start, targetIndex, i => Map.IsPassableForAttack(i % Map.Width, i / Map.Width), _path);
        steps = ok ? Mathf.Max(0, _path.Count - 1) : int.MaxValue;
        return ok;
    }

    public IEnumerable<int> CurrentPath => _path;

    // Replace current internal path with provided indices (ignored while moving)
    public void SetPath(List<int> indices)
    {
        if (IsMoving) return; // don't change while moving
        _path.Clear();
        if (indices != null) _path.AddRange(indices);
    }

    public Coroutine MoveAlongCurrentPath(MonoBehaviour runner)
    {
        if (_path.Count <= 1 || IsMoving) return null;
        IsMoving = true;
        return runner.StartCoroutine(Co_Move());
    }

    IEnumerator Co_Move()
    {
        SetWalking(true);
        for (int i = 0; i < _path.Count - 1; i++)
        {
            int a = _path[i];
            int b = _path[i + 1];
            Map.FromIndex(b, out int bx, out int by);
            Vector3 target = Map.CellToWorldCenter(bx, by);

            // Rotate toward direction smoothly
            Vector3 to = (target - transform.position); to.y = 0f;
            if (to.sqrMagnitude > 0.0001f)
            {
                Quaternion want = Quaternion.LookRotation(to.normalized, Vector3.up);
                while (Quaternion.Angle(transform.rotation, want) > 0.1f)
                {
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, want, TurnSpeed * Time.deltaTime);
                    yield return null;
                }
                transform.rotation = want;
            }

            while ((transform.position - target).sqrMagnitude > 0.0001f)
            {
                transform.position = Vector3.MoveTowards(transform.position, target, MoveSpeed * Time.deltaTime);
                yield return null;
            }
            SetCell(bx, by);
        }
        SetWalking(false);
        IsMoving = false;
    }

    void SetWalking(bool walking)
    {
        if (Animator == null) return;
        if (Animator.HasParameterOfType(WalkParam))
        {
            var p = Animator.GetParameterType(WalkParam);
            if (p == AnimatorControllerParameterType.Bool) Animator.SetBool(WalkParam, walking);
            else if (p == AnimatorControllerParameterType.Float) Animator.SetFloat(WalkParam, walking ? 1f : 0f);
            else Animator.SetBool(WalkParam, walking);
        }
        else
        {
            if (Animator.HasParameterOfType("IsWalking")) Animator.SetBool("IsWalking", walking);
            else if (Animator.HasParameterOfType("Speed")) Animator.SetFloat("Speed", walking ? 1f : 0f);
        }
    }
}

public static class AnimatorExt
{
    public static bool HasParameterOfType(this Animator animator, string name)
    {
        if (animator == null) return false;
        foreach (var p in animator.parameters)
            if (p.name == name) return true;
        return false;
    }

    public static AnimatorControllerParameterType GetParameterType(this Animator animator, string name)
    {
        if (animator == null) return AnimatorControllerParameterType.Trigger;
        foreach (var p in animator.parameters)
            if (p.name == name) return p.type;
        return AnimatorControllerParameterType.Trigger;
    }
}
