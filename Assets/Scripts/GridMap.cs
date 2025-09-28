using UnityEngine;
using System;

public enum TileType : byte
{
    Traversable = 0,
    Obstacle = 1,
    Cover = 2
}


/// Integer grid map with tile types, world↔grid conversions, runtime and gizmo rendering.
/// Grid lies on XZ-plane (Y = transform.position.y). Uses 4-neighbour connectivity.

public class GridMap : MonoBehaviour
{
    [Header("Grid Size")]
    public int Width = 16;
    public int Height = 10;
    public float CellSize = 1f;

    [Header("Colors (Gizmos)")]
    public Color TraversableColor = new Color(0.1f, 0.6f, 0.1f, 0.4f);
    public Color ObstacleColor = new Color(0.6f, 0.1f, 0.1f, 0.7f);
    public Color CoverColor = new Color(0.1f, 0.3f, 0.6f, 0.6f);
    public Color GridLineColor = new Color(0f, 0f, 0f, 0.2f);

    [Header("Runtime Rendering")]
    public bool DrawTilesInGame = true;      // draw colored tiles in Game view
    public bool DrawGridInGame = true;       // draw grid lines in Game view during play
    public float GridYOffset = 0.0f;         // vertical offset for runtime to avoid z-fighting

    [SerializeField] TileType[] _tiles; // row-major: index = y*Width + x

    Material _lineMat; // for GL rendering in play

    public int Size => Width * Height;

    public void EnsureInitialized()
    {
        Width = Mathf.Max(1, Width);
        Height = Mathf.Max(1, Height);
        CellSize = Mathf.Max(0.1f, CellSize);
        if (_tiles == null || _tiles.Length != Size)
        {
            _tiles = new TileType[Size]; // default 0 == Traversable
        }
    }

    void Awake() => EnsureInitialized();

    void OnEnable()
    {
        EnsureInitialized();
        SetupLineMaterial();
    }

    void OnDisable()
    {
        if (_lineMat != null)
        {
            DestroyImmediate(_lineMat);
            _lineMat = null;
        }
    }

    void SetupLineMaterial()
    {
        if (_lineMat != null) return;
        var shader = Shader.Find("Hidden/Internal-Colored");
        if (shader == null) return;
        _lineMat = new Material(shader)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        _lineMat.SetInt("_ZWrite", 0);
        _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
    }

    void OnValidate()
    {
        if (Width < 1) Width = 1;
        if (Height < 1) Height = 1;
        if (CellSize < 0.1f) CellSize = 0.1f;
        if (_tiles == null || _tiles.Length != Size)
        {
            _tiles = new TileType[Size];
        }
    }

    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

    public int ToIndex(int x, int y) => y * Width + x;

    public void FromIndex(int index, out int x, out int y)
    {
        y = index / Width;
        x = index - y * Width;
    }

    public TileType GetTile(int x, int y)
    {
        if (!InBounds(x, y)) return TileType.Obstacle;
        return _tiles[ToIndex(x, y)];
    }

    public void SetTile(int x, int y, TileType type)
    {
        if (!InBounds(x, y)) return;
        _tiles[ToIndex(x, y)] = type;
    }

    public bool IsPassableForMove(int x, int y) => InBounds(x, y) && GetTile(x, y) == TileType.Traversable;

    public bool IsPassableForAttack(int x, int y)
    {
        if (!InBounds(x, y)) return false;
        var t = GetTile(x, y);
        return t == TileType.Traversable || t == TileType.Cover;
    }

    public Vector3 CellToWorldCenter(int x, int y)
    {
        var origin = transform.position;
        return new Vector3(origin.x + (x + 0.5f) * CellSize, origin.y, origin.z + (y + 0.5f) * CellSize);
    }

    public bool WorldToCell(Vector3 world, out int x, out int y)
    {
        var local = world - transform.position;
        x = Mathf.FloorToInt(local.x / CellSize);
        y = Mathf.FloorToInt(local.z / CellSize);
        return InBounds(x, y);
    }

    public bool RayToCell(Ray ray, out int x, out int y)
    {
        var plane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));
        if (plane.Raycast(ray, out float enter))
        {
            var hit = ray.origin + ray.direction * enter;
            return WorldToCell(hit, out x, out y);
        }
        x = y = -1; return false;
    }

    public void Resize(int newW, int newH)
    {
        newW = Mathf.Max(1, newW);
        newH = Mathf.Max(1, newH);
        if (newW == Width && newH == Height && _tiles != null) return;
        var newTiles = new TileType[newW * newH];
        if (_tiles != null)
        {
            int copyW = Mathf.Min(Width, newW);
            int copyH = Mathf.Min(Height, newH);
            for (int y = 0; y < copyH; y++)
            {
                Array.Copy(_tiles, y * Width, newTiles, y * newW, copyW);
            }
        }
        Width = newW; Height = newH; _tiles = newTiles;
    }

    void OnDrawGizmos()
    {
        EnsureInitialized();
        var origin = transform.position;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                var t = GetTile(x, y);
                Gizmos.color = t == TileType.Traversable ? TraversableColor : (t == TileType.Obstacle ? ObstacleColor : CoverColor);
                var c = CellToWorldCenter(x, y);
                var size = new Vector3(CellSize * 0.98f, 0.01f, CellSize * 0.98f);
                Gizmos.DrawCube(new Vector3(c.x, origin.y - 0.001f, c.z), size);
            }
        }
        Gizmos.color = GridLineColor;
        for (int x = 0; x <= Width; x++)
        {
            var a = new Vector3(origin.x + x * CellSize, origin.y, origin.z);
            var b = new Vector3(origin.x + x * CellSize, origin.y, origin.z + Height * CellSize);
            Gizmos.DrawLine(a, b);
        }
        for (int y = 0; y <= Height; y++)
        {
            var a = new Vector3(origin.x, origin.y, origin.z + y * CellSize);
            var b = new Vector3(origin.x + Width * CellSize, origin.y, origin.z + y * CellSize);
            Gizmos.DrawLine(a, b);
        }
    }

    void OnRenderObject()
    {
        if (!Application.isPlaying) return;
        if (_lineMat == null) return;

        _lineMat.SetPass(0);
        GL.PushMatrix();
        GL.MultMatrix(Matrix4x4.identity);

        var origin = transform.position;
        float y = origin.y + GridYOffset;

        if (DrawTilesInGame)
        {
            GL.Begin(GL.TRIANGLES);
            for (int gy = 0; gy < Height; gy++)
            {
                for (int gx = 0; gx < Width; gx++)
                {
                    var t = GetTile(gx, gy);
                    Color col = t == TileType.Traversable ? TraversableColor : (t == TileType.Obstacle ? ObstacleColor : CoverColor);
                    GL.Color(col);
                    float x0 = origin.x + gx * CellSize + 0.01f;
                    float z0 = origin.z + gy * CellSize + 0.01f;
                    float x1 = origin.x + (gx + 1) * CellSize - 0.01f;
                    float z1 = origin.z + (gy + 1) * CellSize - 0.01f;
                    GL.Vertex3(x0, y, z0);
                    GL.Vertex3(x1, y, z0);
                    GL.Vertex3(x1, y, z1);
                    GL.Vertex3(x0, y, z0);
                    GL.Vertex3(x1, y, z1);
                    GL.Vertex3(x0, y, z1);
                }
            }
            GL.End();
        }

        if (DrawGridInGame)
        {
            GL.Begin(GL.LINES);
            GL.Color(GridLineColor);
            float w = Width * CellSize;
            float h = Height * CellSize;
            for (int x = 0; x <= Width; x++)
            {
                float px = origin.x + x * CellSize;
                GL.Vertex3(px, y, origin.z);
                GL.Vertex3(px, y, origin.z + h);
            }
            for (int yy = 0; yy <= Height; yy++)
            {
                float pz = origin.z + yy * CellSize;
                GL.Vertex3(origin.x, y, pz);
                GL.Vertex3(origin.x + w, y, pz);
            }
            GL.End();
        }

        GL.PopMatrix();
    }
}
