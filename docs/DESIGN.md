# Segmentoroid: design notes

Segmentoroid is an original territory-carving arcade game for Unity 7 (URP, C# 14).
You move a cursor along claimed edges and cut lines across open space; closing a line
claims the side without an enemy. Claim 75% of the field to clear the stage.

- **Wisp**: a bouncing, colour-cycling ribbon that roams open space and kills you if it touches an unfinished line.
- **Crawlers**: wall-followers that patrol the claimed edges; from stage 3 Hunter Crawlers chase you along your line.
- **Fuse**: burns along your line towards you if you stop mid-cut.

What follows is the working conversation the code was drafted in, with every class and
asset renamed to Segmentoroid's own names.

---

recreate the Wisp effect in code

Unity 7 (7000.0 Beta) C# implementation of the Wisp bouncing-line ribbon effect, written for CoreCLR / .NET 10 / C# 14 and the Universal Render Pipeline (URP).
Because Unity 7 replaces full domain reloads with fast code reloads (so static state persists across Play Mode runs unless reset) and deprecates the Built-in Render Pipeline in favor of URP, this script keeps everything instance-scoped on a MonoBehaviour and procedurally generates a dynamic quad-strip Mesh with per-vertex HSV color cycling—giving you the crisp, multi-colored arcade fan in a single draw call without needing extra LineRenderer objects or custom shaders.

SegmentoroidRibbon.cs (Unity 7 / C# 14)

csharp
#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class SegmentoroidRibbon : MonoBehaviour
{
    [Header("Playfield Bounds (Local XY)")]
    [SerializeField] private Vector2 boundsSize = new(16f, 10f);

    [Header("Ribbon Visuals")]
    [SerializeField, Range(2, 32)] private int trailLength = 10;
    [SerializeField] private float lineThickness = 0.08f;
    [SerializeField] private float hueScrollSpeed = 0.5f;

    [Header("Endpoint Motion")]
    [SerializeField] private float minSpeed = 3.5f;
    [SerializeField] private float maxSpeed = 8.5f;
    [SerializeField, Range(0f, 1f)] private float jitterChancePerSecond = 0.75f;
    [SerializeField, Range(0f, 1f)] private float reverseChancePerSecond = 0.25f;

    private struct Endpoint
    {
        public Vector2 Position;
        public Vector2 Velocity;

        public void Step(float dt, Vector2 halfExtents, float minSpd, float maxSpd, float jitterRate, float reverseRate)
        {
            // Random velocity jitter (frame-rate independent)
            if (Random.value < jitterRate * dt)
            {
                Velocity += Random.insideUnitCircle * 1.5f;
                float speed = Mathf.Clamp(Velocity.magnitude, minSpd, maxSpd);
                Velocity = Velocity.sqrMagnitude > 0.0001f
                    ? Velocity.normalized * speed
                    : Random.insideUnitCircle.normalized * minSpd;
            }

            // Occasional mid-flight axis reversal
            if (Random.value < reverseRate * dt) Velocity.x = -Velocity.x;
            if (Random.value < reverseRate * dt) Velocity.y = -Velocity.y;

            Position += Velocity * dt;

            // Boundary reflection
            if (Position.x <= -halfExtents.x)
            {
                Position.x = -halfExtents.x;
                Velocity.x = Mathf.Abs(Velocity.x);
            }
            else if (Position.x >= halfExtents.x)
            {
                Position.x = halfExtents.x;
                Velocity.x = -Mathf.Abs(Velocity.x);
            }

            if (Position.y <= -halfExtents.y)
            {
                Position.y = -halfExtents.y;
                Velocity.y = Mathf.Abs(Velocity.y);
            }
            else if (Position.y >= halfExtents.y)
            {
                Position.y = halfExtents.y;
                Velocity.y = -Mathf.Abs(Velocity.y);
            }
        }
    }

    private readonly Queue<(Vector2 A, Vector2 B)> _history = new();
    private Mesh _mesh = null!;
    private Material _material = null!;
    private Endpoint _p1;
    private Endpoint _p2;

    private Vector3[] _vertices = [];
    private Color32[] _colors = [];
    private int[] _triangles = [];

    /// <summary>Current active Wisp segment in local space for gameplay collision checks.</summary>
    public (Vector2 A, Vector2 B) CurrentSegment => (_p1.Position, _p2.Position);

    private void Awake()
    {
        _mesh = new Mesh { name = "SegmentoroidRibbonMesh" };
        _mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = _mesh;

        // URP unlit particle shader reads vertex colors out of the box
        Shader? shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Sprites/Default");
        }

        _material = new Material(shader) { name = "SegmentoroidRibbonMat" };
        // Disable backface culling so flipped quad normals never disappear
        _material.SetInt("_Cull", (int)CullMode.Off);
        GetComponent<MeshRenderer>().sharedMaterial = _material;

        ResetEndpoints();
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
    }

    public void ResetEndpoints()
    {
        _history.Clear();
        Vector2 half = boundsSize * 0.4f;

        _p1 = new Endpoint
        {
            Position = new Vector2(-half.x * 0.5f, half.y * 0.5f),
            Velocity = new Vector2(5.2f, 4.1f)
        };

        _p2 = new Endpoint
        {
            Position = new Vector2(half.x * 0.5f, -half.y * 0.5f),
            Velocity = new Vector2(-4.6f, 5.8f)
        };
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector2 halfExtents = boundsSize * 0.5f;
        _p1.Step(dt, halfExtents, minSpeed, maxSpeed, jitterChancePerSecond, reverseChancePerSecond);
        _p2.Step(dt, halfExtents, minSpeed, maxSpeed, jitterChancePerSecond, reverseChancePerSecond);

        while (_history.Count >= trailLength)
        {
            _history.Dequeue();
        }
        _history.Enqueue((_p1.Position, _p2.Position));

        RebuildMesh();
    }

    private void RebuildMesh()
    {
        int count = _history.Count;
        if (count == 0) return;

        int vertCount = count * 4;
        int triCount = count * 6;

        if (_vertices.Length != vertCount)
        {
            _vertices = new Vector3[vertCount];
            _colors = new Color32[vertCount];
            _triangles = new int[triCount];

            for (int i = 0; i < count; i++)
            {
                int v = i * 4;
                int t = i * 6;
                _triangles[t] = v;
                _triangles[t + 1] = v + 1;
                _triangles[t + 2] = v + 2;
                _triangles[t + 3] = v;
                _triangles[t + 4] = v + 2;
                _triangles[t + 5] = v + 3;
            }
        }

        float halfWidth = lineThickness * 0.5f;
        float baseHue = Mathf.Repeat(Time.time * hueScrollSpeed, 1f);
        int index = 0;

        foreach ((Vector2 a, Vector2 b) in _history)
        {
            Vector2 dir = b - a;
            Vector2 normal = dir.sqrMagnitude > 0.000001f
                ? new Vector2(-dir.y, dir.x).normalized * halfWidth
                : Vector2.up * halfWidth;

            int v = index * 4;
            _vertices[v] = a - normal;
            _vertices[v + 1] = a + normal;
            _vertices[v + 2] = b + normal;
            _vertices[v + 3] = b - normal;

            float t = (index + 1f) / count;
            float hue = Mathf.Repeat(baseHue + (float)index / trailLength, 1f);
            float brightness = Mathf.Lerp(0.35f, 1f, t);
            Color32 col = Color.HSVToRGB(hue, 0.9f, brightness);

            _colors[v] = col;
            _colors[v + 1] = col;
            _colors[v + 2] = col;
            _colors[v + 3] = col;

            index++;
        }

        _mesh.Clear();
        _mesh.vertices = _vertices;
        _mesh.colors32 = _colors;
        _mesh.triangles = _triangles;
        _mesh.RecalculateBounds();
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.35f, 0.65f, 1f, 0.8f);
        Gizmos.DrawWireCube(transform.position, new Vector3(boundsSize.x, boundsSize.y, 0f));
    }
}
Use code with caution.

Quick Scene Setup in Unity 7

1. Create an empty GameObject (GameObject > Create Empty) and name it Wisp.
2. Attach SegmentoroidRibbon.cs (MeshFilter and MeshRenderer are added automatically).
3. Point your Main Camera at (0, 0, -10) (Orthographic size 6) and press Play—the yellow wireframe gizmo in the Scene view shows the exact bounce bounds.

Why This Fits Unity 7

• No static state leaks: Unity 7's CoreCLR editor uses fast code reloads instead of full domain reloads; keeping the ring buffer (Queue<(Vector2, Vector2)>) and runtime Material/Mesh scoped to the instance with OnDestroy cleanup prevents memory or state leaks between Play Mode runs.
• URP-native: Uses Universal Render Pipeline/Particles/Unlit with vertex coloring so it renders cleanly in Unity 7's unified URP pipeline.
Would you like to add 2D territory-carving and flood-fill (via a Texture2D / RenderTexture playfield mask or PolygonCollider2D clipping) so the Wisp bounces off carved walls in Unity 7?
23s

2D territory-carving and flood-fill

Here is a complete Unity 7 (7000.0 Beta) / C# 14 / URP implementation of 2D territory carving and flood-fill that integrates directly with SegmentoroidRibbon.
Instead of expensive polygon boolean math or PolygonCollider2D triangulation, it uses a coarse integer grid (160 × 100) backed by a Texture2D (FilterMode.Point)—like a classic arcade bitmap, giving you instant flood-fills, pixel-crisp retro territory borders, and fast axis-separated bouncing.

1. SegmentoroidBoard.cs (Territory Grid, Player Carving & Flood Fill)

Attach this to a Board GameObject. It creates its own URP-compatible quad, renders claimed territory vs. active trails, handles player movement, and exposes IsClaimedWorld(Vector2) so the Wisp bounces off carved walls.
csharp
#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class SegmentoroidBoard : MonoBehaviour
{
    [Header("Grid & World Size")]
    [SerializeField] private int cols = 160;
    [SerializeField] private int rows = 100;
    [SerializeField] private Vector2 worldSize = new(16f, 10f);

    [Header("Player Settings")]
    [SerializeField] private float cellsPerSecond = 45f;
    [SerializeField] private SegmentoroidRibbon? wispRibbon;

    [Header("Colors")]
    [SerializeField] private Color32 emptyColor = new(10, 12, 22, 255);
    [SerializeField] private Color32 claimedFillColor = new(24, 46, 82, 255);
    [SerializeField] private Color32 claimedBorderColor = new(90, 165, 245, 255);
    [SerializeField] private Color32 drawingTrailColor = new(255, 80, 90, 255);
    [SerializeField] private Color32 playerColor = new(255, 245, 90, 255);

    private const byte Empty = 0;
    private const byte Claimed = 1;
    private const byte Drawing = 2;

    private byte[] _grid = [];
    private bool[] _visited = [];
    private Color32[] _pixels = [];
    private readonly List<Vector2Int> _trail = [];
    private readonly Queue<Vector2Int> _bfsQueue = new();

    private Texture2D _texture = null!;
    private Material _material = null!;
    private Mesh _quadMesh = null!;

    private Vector2Int _playerCell;
    private bool _isDrawing;
    private float _moveAccumulator;
    private bool _textureDirty;

    public float ClaimedPercentage { get; private set; }
    public Vector2 WorldSize => worldSize;

    private void Awake()
    {
        int total = cols * rows;
        _grid = new byte[total];
        _visited = new bool[total];
        _pixels = new Color32[total];

        _texture = new Texture2D(cols, rows, TextureFormat.RGBA32, mipChain: false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "SegmentoroidBoardTex"
        };

        Shader? shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        _material = new Material(shader) { name = "SegmentoroidBoardMat" };
        _material.SetTexture("_BaseMap", _texture);
        _material.mainTexture = _texture;
        GetComponent<MeshRenderer>().sharedMaterial = _material;

        BuildBoardQuad();
        ResetBoard();
    }

    private void OnDestroy()
    {
        if (_texture != null) Destroy(_texture);
        if (_material != null) Destroy(_material);
        if (_quadMesh != null) Destroy(_quadMesh);
    }

    public void ResetBoard()
    {
        System.Array.Clear(_grid, 0, _grid.Length);
        _trail.Clear();
        _isDrawing = false;

        // Seal outer 1-cell perimeter
        for (int x = 0; x < cols; x++)
        {
            _grid[x] = Claimed;
            _grid[(rows - 1) * cols + x] = Claimed;
        }
        for (int y = 0; y < rows; y++)
        {
            _grid[y * cols] = Claimed;
            _grid[y * cols + (cols - 1)] = Claimed;
        }

        _playerCell = new Vector2Int(cols / 2, 0);
        RecalculateClaimedPercentage();
        _textureDirty = true;
    }

    /// <summary>Returns true if a world-space point is inside claimed territory or out of bounds.</summary>
    public bool IsClaimedWorld(Vector2 worldPos)
    {
        Vector2Int cell = WorldToCell(worldPos);
        if (cell.x < 0 || cell.x >= cols || cell.y < 0 || cell.y >= rows)
            return true;

        return _grid[cell.y * cols + cell.x] == Claimed;
    }

    public Vector2Int WorldToCell(Vector2 worldPos)
    {
        Vector2 local = (Vector2)transform.InverseTransformPoint(worldPos) + worldSize * 0.5f;
        int gx = Mathf.FloorToInt((local.x / worldSize.x) * cols);
        int gy = Mathf.FloorToInt((local.y / worldSize.y) * rows);
        return new Vector2Int(gx, gy);
    }

    private void Update()
    {
        HandlePlayerMovement(Time.deltaTime);
        CheckWispTrailCollision();

        if (_textureDirty)
        {
            RefreshTexture();
            _textureDirty = false;
        }
    }

    private void HandlePlayerMovement(float dt)
    {
        Keyboard? kb = Keyboard.current;
        if (kb == null) return;

        int dx = (kb.rightArrowKey.isPressed || kb.dKey.isPressed ? 1 : 0)
               - (kb.leftArrowKey.isPressed || kb.aKey.isPressed ? 1 : 0);
        int dy = (kb.upArrowKey.isPressed || kb.wKey.isPressed ? 1 : 0)
               - (kb.downArrowKey.isPressed || kb.sKey.isPressed ? 1 : 0);

        // Arcade Wisp restricts movement to cardinal directions
        if (dx != 0) dy = 0;
        if (dx == 0 && dy == 0)
        {
            _moveAccumulator = 0f;
            return;
        }

        bool holdDraw = kb.spaceKey.isPressed;
        _moveAccumulator += cellsPerSecond * dt;

        while (_moveAccumulator >= 1f)
        {
            _moveAccumulator -= 1f;
            StepPlayer(dx, dy, holdDraw);
        }
    }

    private void StepPlayer(int dx, int dy, bool holdDraw)
    {
        int nx = _playerCell.x + dx;
        int ny = _playerCell.y + dy;
        if (nx < 0 || nx >= cols || ny < 0 || ny >= rows) return;

        int nextIdx = ny * cols + nx;
        byte target = _grid[nextIdx];

        if (!_isDrawing)
        {
            if (target == Claimed && IsBorderCell(nx, ny))
            {
                _playerCell = new Vector2Int(nx, ny);
                _textureDirty = true;
            }
            else if (target == Empty && holdDraw)
            {
                _isDrawing = true;
                _playerCell = new Vector2Int(nx, ny);
                _grid[nextIdx] = Drawing;
                _trail.Add(_playerCell);
                _textureDirty = true;
            }
        }
        else
        {
            if (target == Empty)
            {
                _playerCell = new Vector2Int(nx, ny);
                _grid[nextIdx] = Drawing;
                _trail.Add(_playerCell);
                _textureDirty = true;
            }
            else if (target == Claimed)
            {
                // Reconnected to safe border -> seal trail and flood-fill!
                _playerCell = new Vector2Int(nx, ny);
                CompleteCapture();
                _textureDirty = true;
            }
        }
    }

    private void CompleteCapture()
    {
        foreach (Vector2Int cell in _trail)
        {
            _grid[cell.y * cols + cell.x] = Claimed;
        }
        _trail.Clear();
        _isDrawing = false;

        // Flood-fill from the Wisp's current position to mark all cells on the Wisp's side
        System.Array.Clear(_visited, 0, _visited.Length);
        _bfsQueue.Clear();

        if (wispRibbon != null)
        {
            (Vector2 a, Vector2 b) = wispRibbon.CurrentSegment;
            SeedFloodFill(WorldToCell(a));
            SeedFloodFill(WorldToCell(b));
        }

        while (_bfsQueue.Count > 0)
        {
            Vector2Int c = _bfsQueue.Dequeue();
            TryVisit(c.x + 1, c.y);
            TryVisit(c.x - 1, c.y);
            TryVisit(c.x, c.y + 1);
            TryVisit(c.x, c.y - 1);
        }

        // Every unvisited Empty cell was sealed off by the player -> convert to Claimed
        for (int i = 0; i < _grid.Length; i++)
        {
            if (_grid[i] == Empty && !_visited[i])
            {
                _grid[i] = Claimed;
            }
        }

        RecalculateClaimedPercentage();
    }

    private void SeedFloodFill(Vector2Int start)
    {
        if (start.x < 0 || start.x >= cols || start.y < 0 || start.y >= rows) return;
        int idx = start.y * cols + start.x;
        if (_grid[idx] == Empty && !_visited[idx])
        {
            _visited[idx] = true;
            _bfsQueue.Enqueue(start);
        }
    }

    private void TryVisit(int x, int y)
    {
        if (x < 0 || x >= cols || y < 0 || y >= rows) return;
        int idx = y * cols + x;
        if (_grid[idx] == Empty && !_visited[idx])
        {
            _visited[idx] = true;
            _bfsQueue.Enqueue(new Vector2Int(x, y));
        }
    }

    private void CheckWispTrailCollision()
    {
        if (!_isDrawing || wispRibbon == null) return;

        (Vector2 a, Vector2 b) = wispRibbon.CurrentSegment;
        Vector2Int ca = WorldToCell(a);
        Vector2Int cb = WorldToCell(b);

        // Bresenham walk along the Wisp segment to check if any grid cell under the blade is Drawing
        int x0 = ca.x, y0 = ca.y;
        int x1 = cb.x, y1 = cb.y;
        int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;

        while (true)
        {
            if (x0 >= 0 && x0 < cols && y0 >= 0 && y0 < rows && _grid[y0 * cols + x0] == Drawing)
            {
                AbortTrail();
                return;
            }
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private void AbortTrail()
    {
        foreach (Vector2Int cell in _trail)
        {
            _grid[cell.y * cols + cell.x] = Empty;
        }
        _trail.Clear();
        _isDrawing = false;
        _playerCell = new Vector2Int(cols / 2, 0);
        _textureDirty = true;
    }

    private bool IsBorderCell(int x, int y)
    {
        if (_grid[y * cols + x] != Claimed) return false;

        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                int nx = x + ox;
                int ny = y + oy;
                if (nx >= 0 && nx < cols && ny >= 0 && ny < rows && _grid[ny * cols + nx] == Empty)
                    return true;
            }
        }
        return false;
    }

    private void RecalculateClaimedPercentage()
    {
Use code with caution.
int claimedCount = 0;
for (int i = 0; i < _grid.Length; i++)
{
if (_grid[i] == Claimed) claimedCount++;
}
ClaimedPercentage = (claimedCount / (float)_grid.Length) * 100f;
}
private void RefreshTexture()
{
for (int y = 0; y < rows; y++)
{
for (int x = 0; x < cols; x++)
{
int idx = y * cols + x;
byte state = _grid[idx];
_pixels[idx] = state switch
{
Claimed => IsBorderCell(x, y) ? claimedBorderColor : claimedFillColor,
Drawing => drawingTrailColor,
_ => emptyColor
};
}
}
// Draw player marker (3x3 highlight)
for (int oy = -1; oy <= 1; oy++)
{
for (int ox = -1; ox <= 1; ox++)
{
int px = _playerCell.x + ox;
int py = _playerCell.y + oy;
if (px >= 0 && px < cols && py >= 0 && py < rows)
{
_pixels[py * cols + px] = playerColor;
}
}
}
_texture.SetPixels32(_pixels);
_texture.Apply(updateMipmaps: false);
}
private void BuildBoardQuad()
{
_quadMesh = new Mesh { name = "SegmentoroidBoardQuad" };
Vector2 half = worldSize * 0.5f;
_quadMesh.vertices =
[
new Vector3(-half.x, -half.y, 0f),
new Vector3(-half.x,  half.y, 0f),
new Vector3( half.x,  half.y, 0f),
new Vector3( half.x, -half.y, 0f)
];
_quadMesh.uv =
[
new Vector2(0f, 0f),
new Vector2(0f, 1f),
new Vector2(1f, 1f),
new Vector2(1f, 0f)
];
_quadMesh.triangles =;
GetComponent().sharedMesh = _quadMesh;
}
}

---

### 2. Updating `SegmentoroidRibbon.cs` to Bounce Off Carved Walls
Add a `[SerializeField] private SegmentoroidBoard? board;` reference to `SegmentoroidRibbon` and replace the boundary check inside `Endpoint.Step(...)` with axis-separated grid queries against `board.IsClaimedWorld(...)`:

```csharp
[SerializeField] private SegmentoroidBoard? board;
In Endpoint.Step(...), check X and Y movement independently:
csharp
// Test X step against carved territory
Vector2 nextX = new(Position.x + Velocity.x * dt, Position.y);
if (board != null ? board.IsClaimedWorld(nextX) : Mathf.Abs(nextX.x) >= halfExtents.x)
{
    Velocity.x = -Velocity.x;
}
else
{
    Position.x = nextX.x;
}

// Test Y step against carved territory
Vector2 nextY = new(Position.x, Position.y + Velocity.y * dt);
if (board != null ? board.IsClaimedWorld(nextY) : Mathf.Abs(nextY.y) >= halfExtents.y)
{
    Velocity.y = -Velocity.y;
}
else
{
    Position.y = nextY.y;
}
Use code with caution.

Unity 7 Scene Wiring

1. Create two GameObjects at (0, 0, 0): Board (with SegmentoroidBoard.cs) and Wisp (with SegmentoroidRibbon.cs).
2. Set Wisp's Z position to -0.1 so the ribbon renders cleanly in front of the board quad.
3. Drag Wisp into SegmentoroidBoard's Wisp Ribbon slot, and drag Board into SegmentoroidRibbon's Board slot.
4. Press Play: move with WASD / Arrow Keys, and hold Space to carve across open space. Note that SegmentoroidBoard uses UnityEngine.InputSystem (Keyboard.current), which is the default active input backend in Unity 7.
Would you like to add patrolling Crawler enemies that trace along the IsBorderCell perimeter, or multi-Wisp region splitting (detecting when a cut isolates two Wisp into separate rooms)?

patrolling Crawler enemies

To add patrolling Crawler in Unity 7, the cleanest approach is a right-hand (or left-hand) wall-following state machine on your existing SegmentoroidBoard grid—with a buried-cell recovery jump so Crawler smoothly snap to the newly carved perimeter whenever you swallow their old wall inside a captured territory.

How Wall-Following Crawler Work on a Grid

• Left-hand / Right-hand rule: Each Crawler tracks a current heading (Up, Right, Down, Left). At every grid step, a clockwise Crawler tries directions in order: Turn Left → Go Straight → Turn Right → Reverse (and counter-clockwise mirrors that). Because it always hugs the Empty side of Claimed border cells, it naturally traces any 90-degree staircase, cove, or peninsula without needing a graph rebuild.
• Surviving territory captures: When you enclose an area that traps a Crawler inside solid Claimed cells, IsBorderCell becomes false for its position. In that case, SnapToNearestBorder finds the closest valid perimeter cell so it immediately resumes patrolling the new edge.
• Hunter Crawler behavior (optional toggle): When chaseActiveTrail is enabled, a Crawler can step onto Drawing cells to pursue you along your unfinished line—the Hunter Crawler escalation.

1. Helper Methods to Add to SegmentoroidBoard.cs

Expose these four lightweight methods on SegmentoroidBoard so any number of SegmentoroidCrawler components can query and snap to the border without touching private grid arrays:
csharp
public int Cols => cols;
public int Rows => rows;
public Vector2Int PlayerCell => _playerCell;
public bool IsPlayerDrawing => _isDrawing;

public bool IsValidCrawlerCell(int x, int y, bool canChaseTrail)
{
    if (x < 0 || x >= cols || y < 0 || y >= rows) return false;
    byte state = _grid[y * cols + x];

    if (state == Claimed) return IsBorderCell(x, y);
    return canChaseTrail && state == Drawing;
}

public Vector2Int FindNearestBorderCell(Vector2Int origin)
{
    if (IsBorderCell(origin.x, origin.y)) return origin;

    int maxRadius = Mathf.Max(cols, rows);
    for (int r = 1; r < maxRadius; r++)
    {
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                int nx = origin.x + dx;
                int ny = origin.y + dy;
                if (nx >= 0 && nx < cols && ny >= 0 && ny < rows && IsBorderCell(nx, ny))
                {
                    return new Vector2Int(nx, ny);
                }
            }
        }
    }
    return new Vector2Int(cols / 2, rows - 1);
}

public Vector3 CellToWorld(Vector2Int cell, float z = -0.05f)
{
    float u = (cell.x + 0.5f) / cols;
    float v = (cell.y + 0.5f) / rows;
    Vector2 local = new((u - 0.5f) * worldSize.x, (v - 0.5f) * worldSize.y);
    Vector3 world = transform.TransformPoint(local);
    world.z = z;
    return world;
}

public void KillPlayerFromHazard()
{
    if (_isDrawing)
    {
        AbortTrail();
    }
    else
    {
        _playerCell = new Vector2Int(cols / 2, 0);
        _textureDirty = true;
    }
}
Use code with caution.

2. SegmentoroidCrawler.cs (Unity 7 / C# 14 / URP)

Attach this to a Crawler GameObject (or spawn two of them at the top corners with clockwise = true and clockwise = false). It procedurally builds an animated spinning star/diamond mesh in URP and moves smoothly between grid cells.
csharp
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class SegmentoroidCrawler : MonoBehaviour
{
    [Header("Board Reference")]
    [SerializeField] private SegmentoroidBoard board = null!;

    [Header("Patrol Behavior")]
    [SerializeField] private Vector2Int startCell = new(0, 99);
    [SerializeField] private bool clockwise = true;
    [SerializeField] private float cellsPerSecond = 32f;
    [SerializeField] private bool isHunter Crawler;

    [Header("Visuals")]
    [SerializeField] private float radius = 0.22f;
    [SerializeField] private float spinSpeed = 360f;
    [SerializeField] private Color normalColor = new(0.25f, 0.95f, 1f, 1f);
    [SerializeField] private Color superColor = new(1f, 0.35f, 0.85f, 1f);

    // 0 = Up, 1 = Right, 2 = Down, 3 = Left
    private static readonly Vector2Int[] CardinalDirs =
    [
        new(0, 1),
        new(1, 0),
        new(0, -1),
        new(-1, 0)
    ];

    private Vector2Int _currentCell;
    private Vector2Int _previousCell;
    private int _dirIndex;
    private float _stepProgress;

    private Mesh _mesh = null!;
    private Material _material = null!;

    public bool IsHunter Crawler
    {
        get => isHunter Crawler;
        set
        {
            isHunter Crawler = value;
            UpdateVisualColor();
        }
    }

    private void Awake()
    {
        BuildSparkMesh();

        Shader? shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        _material = new Material(shader) { name = "SegmentoroidCrawlerMat" };
        _material.SetInt("_Cull", (int)CullMode.Off);
        GetComponent<MeshRenderer>().sharedMaterial = _material;
        UpdateVisualColor();
    }

    private void Start()
    {
        if (board == null) return;

        _currentCell = board.FindNearestBorderCell(startCell);
        _previousCell = _currentCell;
        _dirIndex = clockwise ? 1 : 3;
        transform.position = board.CellToWorld(_currentCell);
    }

    private void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
    }

    private void Update()
    {
        if (board == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Rotate the spark visual
        transform.Rotate(0f, 0f, (clockwise ? -spinSpeed : spinSpeed) * dt);

        // If player territory capture swallowed our wall cell, snap to the nearest valid edge
        if (!board.IsValidCrawlerCell(_currentCell.x, _currentCell.y, isHunter Crawler))
        {
            _currentCell = board.FindNearestBorderCell(_currentCell);
            _previousCell = _currentCell;
            _stepProgress = 0f;
        }

        _stepProgress += cellsPerSecond * dt;

        while (_stepProgress >= 1f)
        {
            _stepProgress -= 1f;
            _previousCell = _currentCell;
            _currentCell = ChooseNextBorderCell();

            // Check player collision (on the border or while chasing an active trail)
            if (Vector2Int.Distance(_currentCell, board.PlayerCell) <= 1.2f)
            {
                board.KillPlayerFromHazard();
            }
        }

        // Smooth sub-cell interpolation between previous and current grid cell
        Vector3 from = board.CellToWorld(_previousCell);
        Vector3 to = board.CellToWorld(_currentCell);
        transform.position = Vector3.Lerp(from, to, _stepProgress);
    }

    private Vector2Int ChooseNextBorderCell()
    {
        // Wall-following priority:
        // Clockwise hugs the inner left wall -> check Left (-1), Straight (0), Right (+1), Reverse (+2)
        // Counter-clockwise hugs the inner right wall -> check Right (+1), Straight (0), Left (-1), Reverse (+2)
        ReadOnlySpan<int> turnOffsets = clockwise ? [-1, 0, 1, 2] : [1, 0, -1, 2];

        foreach (int offset in turnOffsets)
        {
            int candidateDir = (_dirIndex + offset + 4) % 4;
            Vector2Int next = _currentCell + CardinalDirs[candidateDir];

            if (board.IsValidCrawlerCell(next.x, next.y, isHunter Crawler))
            {
                _dirIndex = candidateDir;
                return next;
            }
        }

        return _currentCell;
    }

    private void UpdateVisualColor()
    {
        if (_material == null) return;
        Color c = isHunter Crawler ? superColor : normalColor;
        _material.SetColor("_BaseColor", c);
        _material.color = c;
    }

    private void BuildSparkMesh()
    {
        _mesh = new Mesh { name = "SegmentoroidCrawlerMesh" };

        // 8-point star (alternating outer spikes and inner valley vertices)
        const int points = 8;
        Vector3[] verts = new Vector3[points + 1];
        int[] tris = new int[points * 3];

        verts[0] = Vector3.zero;
        for (int i = 0; i < points; i++)
        {
            float angle = (i / (float)points) * Mathf.PI * 2f;
            float r = (i % 2 == 0) ? radius : radius * 0.38f;
            verts[i + 1] = new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, 0f);

            int t = i * 3;
            tris[t] = 0;
            tris[t + 1] = ((i + 1) % points) + 1;
            tris[t + 2] = i + 1;
        }

        _mesh.vertices = verts;
        _mesh.triangles = tris;
        _mesh.RecalculateBounds();
        GetComponent<MeshFilter>().sharedMesh = _mesh;
    }
}
Use code with caution.

Unity 7 Scene Setup

1. Create two empty GameObjects: Crawler_CW and Crawler_CCW, and attach SegmentoroidCrawler.cs to both.
2. Assign Board to the Board slot on each.
3. Configure them so they split up along the top border right away:
	• Crawler_CW: Start Cell = (79, 99), Clockwise = true
	• Crawler_CCW: Start Cell = (80, 99), Clockwise = false
4. Press Play—the two Crawler will patrol outward in opposite directions, trace around every notch you carve out of the playfield, and snap to the new perimeter whenever a flood-fill swallows their path.
Would you like to add the burning Fuse timer (that chases along your Drawing trail when you stop moving mid-cut) or multi-Wisp region splitting (detecting when a cut isolates two Wisp into separate rooms)?

multi-Wisp region splitting

To support multi-Wisp region splitting in Unity 7, replace the single SegmentoroidRibbon reference on SegmentoroidBoard with a List<SegmentoroidRibbon> and run a connected-components flood fill on every capture.

How Multi-Wisp Region Splitting Works

Completing a line across open space splits the unclaimed playfield into two (or more) isolated regions:
1. Union of Wisp Regions: We seed the BFS from every active SegmentoroidRibbon. Any Empty region containing at least one Wisp stays open (Empty), while any pocket with zero Wisp gets filled in as Claimed.
2. Detecting a Split: By tagging each connected Empty pocket with a region ID (1, 2, ...) during that same BFS pass, we can check which region ID each SegmentoroidRibbon landed in:
	• If two Wisp now have different region IDs, the player successfully split them into separate rooms (triggering an OnSegmentoroidSplit event for your score multiplier/stage-clear logic).
	• Because SegmentoroidRibbon already bounces off Claimed cells, each Wisp automatically remains trapped inside its own newly carved room.

1. Updates to SegmentoroidBoard.cs (Multi-Wisp & Split Detection)

Swap the single wispRibbon field for a List<SegmentoroidRibbon>, add a regionIds array (int[]), and replace CompleteCapture() and CheckWispTrailCollision() with the multi-Wisp versions below:
csharp
[Header("Enemies")]
[SerializeField] private List<SegmentoroidRibbon> wispRibbons = [];

/// <summary>Invoked when a territory cut isolates two or more Wisp into separate rooms. Passes the number of distinct Wisp rooms.</summary>
public event System.Action<int>? OnSegmentoroidSplit;

private int[] _regionIds = [];
private int _previousDistinctWispRooms = 1;

Use code with caution.
Initialize _regionIds = new int[total]; inside Awake(), and reset _previousDistinctWispRooms = 1; inside ResetBoard(). Then use these updated capture and collision methods:
csharp
private void CompleteCapture()
{
    foreach (Vector2Int cell in _trail)
    {
        _grid[cell.y * cols + cell.x] = Claimed;
    }
    _trail.Clear();
    _isDrawing = false;

    System.Array.Clear(_regionIds, 0, _regionIds.Length);
    _bfsQueue.Clear();

    int nextRegionId = 1;
    HashSet<int> occupiedRegions = [];

    // Flood-fill from every active Wisp so any pocket containing a Wisp stays open
    foreach (SegmentoroidRibbon wisp in wispRibbons)
    {
        if (wisp == null || !wisp.isActiveAndEnabled) continue;

        (Vector2 a, Vector2 b) = wisp.CurrentSegment;
        Vector2Int seed = FindNearestEmptyCell(WorldToCell((a + b) * 0.5f));
        if (seed.x < 0) continue;

        int seedIdx = seed.y * cols + seed.x;

        // If this cell wasn't visited yet, start a new connected component ID
        if (_regionIds[seedIdx] == 0)
        {
            int assignedId = nextRegionId++;
            _regionIds[seedIdx] = assignedId;
            _bfsQueue.Enqueue(seed);

            while (_bfsQueue.Count > 0)
            {
                Vector2Int c = _bfsQueue.Dequeue();
                TryAssignRegion(c.x + 1, c.y, assignedId);
                TryAssignRegion(c.x - 1, c.y, assignedId);
                TryAssignRegion(c.x, c.y + 1, assignedId);
                TryAssignRegion(c.x, c.y - 1, assignedId);
            }
        }

        occupiedRegions.Add(_regionIds[seedIdx]);
    }

    // Any Empty cell with regionId == 0 has no Wisp inside -> convert to Claimed
    for (int i = 0; i < _grid.Length; i++)
    {
        if (_grid[i] == Empty && _regionIds[i] == 0)
        {
            _grid[i] = Claimed;
        }
    }

    RecalculateClaimedPercentage();

    // Fire split event whenever the Wisp are newly divided into more separate rooms than before
    if (occupiedRegions.Count > _previousDistinctWispRooms)
    {
        OnSegmentoroidSplit?.Invoke(occupiedRegions.Count);
    }
    _previousDistinctWispRooms = Mathf.Max(1, occupiedRegions.Count);
}

private void TryAssignRegion(int x, int y, int regionId)
{
    if (x < 0 || x >= cols || y < 0 || y >= rows) return;
    int idx = y * cols + x;
    if (_grid[idx] == Empty && _regionIds[idx] == 0)
    {
        _regionIds[idx] = regionId;
        _bfsQueue.Enqueue(new Vector2Int(x, y));
    }
}

private Vector2Int FindNearestEmptyCell(Vector2Int origin)
{
    if (origin.x >= 0 && origin.x < cols && origin.y >= 0 && origin.y < rows &&
        _grid[origin.y * cols + origin.x] == Empty)
    {
        return origin;
    }

    // Fallback in case the Wisp center briefly grazed a wall cell on the exact capture frame
    for (int r = 1; r <= 6; r++)
    {
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int nx = origin.x + dx;
                int ny = origin.y + dy;
                if (nx >= 0 && nx < cols && ny >= 0 && ny < rows && _grid[ny * cols + nx] == Empty)
                    return new Vector2Int(nx, ny);
            }
        }
    }
    return new Vector2Int(-1, -1);
}

private void CheckWispTrailCollision()
{
    if (!_isDrawing) return;

    foreach (SegmentoroidRibbon wisp in wispRibbons)
    {
        if (wisp == null || !wisp.isActiveAndEnabled) continue;

        (Vector2 a, Vector2 b) = wisp.CurrentSegment;
        if (SegmentHitsDrawingCell(WorldToCell(a), WorldToCell(b)))
        {
            AbortTrail();
            return;
        }
    }
}

private bool SegmentHitsDrawingCell(Vector2Int ca, Vector2Int cb)
{
    int x0 = ca.x, y0 = ca.y;
    int x1 = cb.x, y1 = cb.y;
    int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
    int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
    int err = dx + dy;

    while (true)
    {
        if (x0 >= 0 && x0 < cols && y0 >= 0 && y0 < rows && _grid[y0 * cols + x0] == Drawing)
            return true;

        if (x0 == x1 && y0 == y1) break;
        int e2 = 2 * err;
        if (e2 >= dy) { err += dy; x0 += sx; }
        if (e2 <= dx) { err += dx; y0 += sy; }
    }
    return false;
}

Use code with caution.

2. Optional Hue Offset on SegmentoroidRibbon.cs

When running two Wisp at once, adding a hueOffset field to SegmentoroidRibbon keeps them visually distinct:
csharp
[SerializeField, Range(0f, 1f)] private float hueOffset;
Use code with caution.
Then inside SegmentoroidRibbon.RebuildMesh(), add hueOffset to baseHue:
csharp
float baseHue = Mathf.Repeat(Time.time * hueScrollSpeed + hueOffset, 1f);
Use code with caution.

Unity 7 Scene Setup

1. Duplicate your Wisp GameObject (Ctrl+D / Cmd+D) so you have Wisp_A and Wisp_B.
2. On Wisp_B, set Hue Offset to 0.5 and offset its starting position slightly (e.g., (3, 1, -0.1)) so the two Wisp don't start stacked on top of each other.
3. On Board, add both Wisp_A and Wisp_B to the Wisp Ribbons list in the Inspector.
4. Press Play: if you draw a dividing wall between the two Wisp, neither room gets filled—both stay active with one Wisp trapped on each side, and OnSegmentoroidSplit fires.
Would you like to add Fast Draw vs. Slow Draw (two distinct speeds and fill colors with separate point multipliers) or the burning Fuse timer when you pause mid-cut?

Fast Draw vs. Slow Draw

To implement Fast Draw vs. Slow Draw in Unity 7, track the active draw mode when a cut begins, adjust the player's movement speed during the cut, and tint the newly enclosed cells using two distinct fill colors (typically blue/cyan for Fast Draw and orange/red for Slow Draw—which awards 2× points in arcade Wisp).

How Fast Draw vs. Slow Draw Works

• Two separate draw keys: Holding Space / Left Shift starts a Fast Draw (fastCellsPerSecond, e.g. 48), while holding Right Shift / Left Ctrl / Z starts a Slow Draw (slowCellsPerSecond, e.g. 22).
• Locked per cut: Once you step out into open space (_isDrawing = true), the cut stays locked in whichever mode started it until you reconnect to a border—so you can't sprint across 90% of the gap with Fast Draw and tap Slow Draw on the final cell for double points.
• Per-cell visual memory: Instead of a single Claimed fill color, store a parallel _fillTypes array (0 = None, 1 = Fast, 2 = Slow) so your previously carved Slow Draw territories stay visibly distinct on the board alongside Fast Draw areas.

Updates to SegmentoroidBoard.cs

Add these speed, color, and scoring fields to SegmentoroidBoard:
csharp
[Header("Draw Speeds & Scoring")]
[SerializeField] private float borderCellsPerSecond = 48f;
[SerializeField] private float fastDrawCellsPerSecond = 48f;
[SerializeField] private float slowDrawCellsPerSecond = 22f;
[SerializeField] private int pointsPerCellFast = 10;
[SerializeField] private int pointsPerCellSlow = 20;

[Header("Territory Fill Colors")]
[SerializeField] private Color32 fastFillColor = new(24, 54, 108, 255);
[SerializeField] private Color32 slowFillColor = new(135, 52, 24, 255);
[SerializeField] private Color32 fastTrailColor = new(90, 200, 255, 255);
[SerializeField] private Color32 slowTrailColor = new(255, 110, 50, 255);

public enum DrawMode : byte { None = 0, Fast = 1, Slow = 2 }

public int Score { get; private set; }
public DrawMode CurrentDrawMode => _activeDrawMode;
public event System.Action<int, DrawMode, int>? OnTerritoryClaimed; // (cellsClaimed, mode, pointsAwarded)

private DrawMode[] _fillTypes = [];
private DrawMode _activeDrawMode = DrawMode.None;
Use code with caution.
Initialize _fillTypes = new DrawMode[total]; inside Awake(), and clear it inside ResetBoard():
csharp
System.Array.Clear(_fillTypes, 0, _fillTypes.Length);
_activeDrawMode = DrawMode.None;
Score = 0;
Use code with caution.
Replace HandlePlayerMovement and StepPlayer with the dual-speed versions below:
csharp
private void HandlePlayerMovement(float dt)
{
    Keyboard? kb = Keyboard.current;
    if (kb == null) return;

    int dx = (kb.rightArrowKey.isPressed || kb.dKey.isPressed ? 1 : 0)
           - (kb.leftArrowKey.isPressed || kb.aKey.isPressed ? 1 : 0);
    int dy = (kb.upArrowKey.isPressed || kb.wKey.isPressed ? 1 : 0)
           - (kb.downArrowKey.isPressed || kb.sKey.isPressed ? 1 : 0);

    if (dx != 0) dy = 0;
    if (dx == 0 && dy == 0)
    {
        _moveAccumulator = 0f;
        return;
    }

    // Space / Left Shift = Fast Draw; Left Ctrl / Right Shift = Slow Draw
    DrawMode requestedMode = DrawMode.None;
    if (kb.leftCtrlKey.isPressed || kb.rightShiftKey.isPressed)
        requestedMode = DrawMode.Slow;
    else if (kb.spaceKey.isPressed || kb.leftShiftKey.isPressed)
        requestedMode = DrawMode.Fast;

    float activeSpeed = !_isDrawing
        ? borderCellsPerSecond
        : (_activeDrawMode == DrawMode.Slow ? slowDrawCellsPerSecond : fastDrawCellsPerSecond);

    _moveAccumulator += activeSpeed * dt;

    while (_moveAccumulator >= 1f)
    {
        _moveAccumulator -= 1f;
        StepPlayer(dx, dy, requestedMode);
    }
}

private void StepPlayer(int dx, int dy, DrawMode requestedMode)
{
    int nx = _playerCell.x + dx;
    int ny = _playerCell.y + dy;
    if (nx < 0 || nx >= cols || ny < 0 || ny >= rows) return;

    int nextIdx = ny * cols + nx;
    byte target = _grid[nextIdx];

    if (!_isDrawing)
    {
        if (target == Claimed && IsBorderCell(nx, ny))
        {
            _playerCell = new Vector2Int(nx, ny);
            _textureDirty = true;
        }
        else if (target == Empty && requestedMode != DrawMode.None)
        {
            _isDrawing = true;
            _activeDrawMode = requestedMode;
            _playerCell = new Vector2Int(nx, ny);
            _grid[nextIdx] = Drawing;
            _trail.Add(_playerCell);
            _textureDirty = true;
        }
    }
    else
    {
        if (target == Empty)
        {
            _playerCell = new Vector2Int(nx, ny);
            _grid[nextIdx] = Drawing;
            _trail.Add(_playerCell);
            _textureDirty = true;
        }
        else if (target == Claimed)
        {
            _playerCell = new Vector2Int(nx, ny);
            CompleteCapture();
            _textureDirty = true;
        }
    }
}
Use code with caution.
Finally, update CompleteCapture(), AbortTrail(), and RefreshTexture() so newly claimed cells record _activeDrawMode and award Fast vs. Slow points:
csharp
// Inside CompleteCapture(), right before clearing _trail:
DrawMode completedMode = _activeDrawMode;
foreach (Vector2Int cell in _trail)
{
    int idx = cell.y * cols + cell.x;
    _grid[idx] = Claimed;
    _fillTypes[idx] = completedMode;
}
_trail.Clear();
_isDrawing = false;
_activeDrawMode = DrawMode.None;

// ... (after the multi-Wisp BFS loop) ...
int newlyClaimed = 0;
for (int i = 0; i < _grid.Length; i++)
{
    if (_grid[i] == Empty && _regionIds[i] == 0)
    {
        _grid[i] = Claimed;
        _fillTypes[i] = completedMode;
        newlyClaimed++;
    }
}

int rate = completedMode == DrawMode.Slow ? pointsPerCellSlow : pointsPerCellFast;
int awarded = newlyClaimed * rate;
Score += awarded;
OnTerritoryClaimed?.Invoke(newlyClaimed, completedMode, awarded);
Use code with caution.
Inside AbortTrail(), reset _activeDrawMode = DrawMode.None;, and update RefreshTexture()'s switch expression:
csharp
_pixels[idx] = state switch
{
    Claimed when IsBorderCell(x, y) => claimedBorderColor,
    Claimed => _fillTypes[idx] == DrawMode.Slow ? slowFillColor : fastFillColor,
    Drawing => _activeDrawMode == DrawMode.Slow ? slowTrailColor : fastTrailColor,
    _ => emptyColor
};
Use code with caution.

Controls Summary

• Arrow Keys / WASD: Patrol along claimed borders.
• Hold Space or Left Shift + Move: Fast Draw (full speed, blue fill, 10 pts/cell).
• Hold Left Ctrl or Right Shift + Move: Slow Draw (~45% speed, orange-red fill, 20 pts/cell).
Would you like to add the burning Fuse timer (which spawns on your trail if you stop moving mid-cut) or a UI Toolkit HUD in Unity 7 to display live claimed percentage, score, and Fast/Slow draw alerts?

UI Toolkit HUD

Here is a complete UI Toolkit HUD for Unity 7 that builds its visual tree and styling procedurally in C# (so you don't have to wire up external .uxml or .uss files—just attach it to a UIDocument GameObject).
It displays your Score, Claimed % vs. Target % (with a live progress bar), Active Draw Mode (FAST DRAW, SLOW DRAW, or BORDER), and animated floating callouts whenever you complete a Slow Draw capture or Split multiple Wisp.

SegmentoroidHud.cs (Unity 7 / UI Toolkit / C# 14)

csharp
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

[RequireComponent(typeof(UIDocument))]
public sealed class SegmentoroidHud : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private SegmentoroidBoard board = null!;

    [Header("Stage Goal")]
    [SerializeField, Range(50f, 95f)] private float targetClaimPercentage = 75f;

    private UIDocument _uiDocument = null!;
    private Label _scoreLabel = null!;
    private Label _claimedLabel = null!;
    private Label _modeBadge = null!;
    private Label _calloutLabel = null!;
    private VisualElement _progressFill = null!;

    private float _calloutTimer;
    private bool _stageClearedFired;

    private void Awake()
    {
        _uiDocument = GetComponent<UIDocument>();

        // Ensure a PanelSettings asset exists if the user added UIDocument via script/menu
        if (_uiDocument.panelSettings == null)
        {
            PanelSettings panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            _uiDocument.panelSettings = panel;
        }
    }

    private void OnEnable()
    {
        BuildUi();

        if (board != null)
        {
            board.OnTerritoryClaimed += HandleTerritoryClaimed;
            board.OnSegmentoroidSplit += HandleSegmentoroidSplit;
        }
    }

    private void OnDisable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed -= HandleTerritoryClaimed;
            board.OnSegmentoroidSplit -= HandleSegmentoroidSplit;
        }
    }

    private void BuildUi()
    {
        VisualElement root = _uiDocument.rootVisualElement;
        root.Clear();
        root.pickingMode = PickingMode.Ignore;

        // Top HUD bar container
        VisualElement topBar = new()
        {
            style =
            {
                flexDirection = FlexDirection.Row,
                justifyContent = Justify.SpaceBetween,
                alignItems = Align.Center,
                paddingLeft = 32,
                paddingRight = 32,
                paddingTop = 18,
                paddingBottom = 14,
                backgroundColor = new Color(0.04f, 0.05f, 0.09f, 0.85f),
                borderBottomWidth = 2,
                borderBottomColor = new Color(0.25f, 0.52f, 0.85f, 0.6f)
            }
        };

        // Left: Score
        _scoreLabel = CreateHudText("SCORE  000000", 26, new Color(0.92f, 0.96f, 1f));
        topBar.Add(_scoreLabel);

        // Center: Claimed Percentage + Progress Bar
        VisualElement progressGroup = new()
        {
            style =
            {
                flexDirection = FlexDirection.Column,
                alignItems = Align.Center,
                width = 420
            }
        };

        _claimedLabel = CreateHudText($"CLAIMED  0.0% / {targetClaimPercentage:0}%", 22, new Color(0.45f, 0.82f, 1f));
        _claimedLabel.style.marginBottom = 6;
        progressGroup.Add(_claimedLabel);

        VisualElement progressTrack = new()
        {
            style =
            {
                width = Length.Percent(100),
                height = 12,
                backgroundColor = new Color(0.1f, 0.14f, 0.24f, 1f),
                borderTopLeftRadius = 4,
                borderTopRightRadius = 4,
                borderBottomLeftRadius = 4,
                borderBottomRightRadius = 4,
                overflow = Overflow.Hidden
            }
        };

        _progressFill = new VisualElement
        {
            style =
            {
                width = Length.Percent(0),
                height = Length.Percent(100),
                backgroundColor = new Color(0.35f, 0.65f, 0.96f, 1f)
            }
        };
        progressTrack.Add(_progressFill);
        progressGroup.Add(progressTrack);
        topBar.Add(progressGroup);

        // Right: Active Draw Mode Badge
        _modeBadge = CreateHudText("BORDER", 20, new Color(0.75f, 0.82f, 0.92f));
        _modeBadge.style.paddingLeft = 14;
        _modeBadge.style.paddingRight = 14;
        _modeBadge.style.paddingTop = 6;
        _modeBadge.style.paddingBottom = 6;
        _modeBadge.style.borderTopLeftRadius = 6;
        _modeBadge.style.borderTopRightRadius = 6;
        _modeBadge.style.borderBottomLeftRadius = 6;
        _modeBadge.style.borderBottomRightRadius = 6;
        _modeBadge.style.backgroundColor = new Color(0.14f, 0.18f, 0.28f, 0.9f);
        topBar.Add(_modeBadge);

        root.Add(topBar);

        // Center Floating Callout (for Slow Draw bonuses, Splits, Stage Clear)
        _calloutLabel = CreateHudText(string.Empty, 32, new Color(1f, 0.85f, 0.3f));
        _calloutLabel.style.position = Position.Absolute;
        _calloutLabel.style.top = 96;
        _calloutLabel.style.alignSelf = Align.Center;
        _calloutLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _calloutLabel.style.display = DisplayStyle.None;
        root.Add(_calloutLabel);
    }

    private void Update()
    {
        if (board == null) return;

        // Update Score & Claimed %
        _scoreLabel.text = $"SCORE  {board.Score:000000}";

        float pct = board.ClaimedPercentage;
        _claimedLabel.text = $"CLAIMED  {pct:0.0}% / {targetClaimPercentage:0}%";

        float normalized = Mathf.Clamp01(pct / targetClaimPercentage) * 100f;
        _progressFill.style.width = Length.Percent(normalized);
        _progressFill.style.backgroundColor = pct >= targetClaimPercentage
            ? new Color(0.3f, 0.95f, 0.55f, 1f)
            : new Color(0.35f, 0.65f, 0.96f, 1f);

        if (pct >= targetClaimPercentage && !_stageClearedFired)
        {
            _stageClearedFired = true;
            ShowCallout("STAGE CLEARED!", new Color(0.35f, 1f, 0.6f), 3f);
        }
        else if (pct < targetClaimPercentage)
        {
            _stageClearedFired = false;
        }

        // Update Draw Mode Badge
        switch (board.CurrentDrawMode)
        {
            case SegmentoroidBoard.DrawMode.Fast:
                _modeBadge.text = "FAST DRAW (1X)";
                _modeBadge.style.color = new Color(0.35f, 0.82f, 1f);
                _modeBadge.style.backgroundColor = new Color(0.09f, 0.22f, 0.42f, 0.95f);
                break;

            case SegmentoroidBoard.DrawMode.Slow:
                _modeBadge.text = "SLOW DRAW (2X)";
                _modeBadge.style.color = new Color(1f, 0.55f, 0.28f);
                _modeBadge.style.backgroundColor = new Color(0.42f, 0.16f, 0.08f, 0.95f);
                break;

            default:
                _modeBadge.text = "BORDER";
                _modeBadge.style.color = new Color(0.75f, 0.82f, 0.92f);
                _modeBadge.style.backgroundColor = new Color(0.14f, 0.18f, 0.28f, 0.9f);
                break;
        }

        // Fade out callouts
        if (_calloutTimer > 0f)
        {
            _calloutTimer -= Time.deltaTime;
            if (_calloutTimer <= 0f)
            {
                _calloutLabel.style.display = DisplayStyle.None;
            }
        }
    }

    private void HandleTerritoryClaimed(int cellsClaimed, SegmentoroidBoard.DrawMode mode, int pointsAwarded)
    {
        if (pointsAwarded <= 0) return;

        if (mode == SegmentoroidBoard.DrawMode.Slow)
            ShowCallout($"SLOW CAPTURE  +{pointsAwarded:N0} (2X)", new Color(1f, 0.55f, 0.28f), 1.6f);
        else
            ShowCallout($"+{pointsAwarded:N0}", new Color(0.45f, 0.85f, 1f), 1.1f);
    }

    private void HandleSegmentoroidSplit(int roomCount)
    {
        ShowCallout($"WISP SPLIT! ({roomCount} ROOMS)", new Color(1f, 0.9f, 0.25f), 2.5f);
    }

    private void ShowCallout(string message, Color color, float duration)
    {
        _calloutLabel.text = message;
        _calloutLabel.style.color = color;
        _calloutLabel.style.display = DisplayStyle.Flex;
        _calloutTimer = duration;
    }

    private static Label CreateHudText(string text, int fontSize, Color color)
    {
        return new Label(text)
        {
            style =
            {
                fontSize = fontSize,
                color = color,
                unityFontStyleAndWeight = FontStyle.Bold,
                letterSpacing = 1.5f
            }
        };
    }
}
Use code with caution.

Unity 7 Setup

1. Create an empty GameObject named HUD (GameObject > Create Empty).
2. Attach SegmentoroidHud.cs (Unity automatically adds the required UIDocument component).
3. Drag your Board GameObject into the Board slot on SegmentoroidHud.
4. Slightly shift your Main Camera's Y position upward by ~0.4 units (e.g., (0, 0.4, -10)) so the playfield sits neatly beneath the top HUD bar.
Would you like to add the burning Fuse timer (that chases along your active trail if you stop moving mid-cut) or a stage-clear / lives game loop wired directly into this HUD?

stage-clear / lives game loop

Here is a complete stage-clear / lives game loop for Unity 7 (SegmentoroidGameManager.cs), along with the small hooks needed in SegmentoroidBoard.cs, SegmentoroidCrawler.cs, and SegmentoroidHud.cs.

How the Arcade Game Loop Works

• Lives & Death Recovery: You start with 3 lives. Taking a hit from a Wisp or Crawler decrements Lives, freezes input briefly for feedback, clears any unfinished trail, and resets your player marker and Crawler to safe starting corners—without wiping your already claimed territory.
• Stage Clear & Escalation: Reaching the target percentage (default 75%) awards a threshold bonus (1,000 pts per percentage point above 75%), advances the stage counter, resets the board, and scales difficulty (enabling a second Wisp on Stage 2+, speeding up Crawler, and activating Hunter Crawler mode on Stage 3+).
• Game Over & Instant Restart: Losing all lives displays a GAME OVER banner on your UI Toolkit HUD and lets you press R or Enter to start a fresh run.

1. Small Additions to SegmentoroidBoard.cs

Add an OnPlayerDied event, a ControlsLocked flag (so the player can't move during stage transitions or game over), and update ResetBoard so it preserves your cumulative score across stages:
csharp
public bool ControlsLocked { get; set; }
public event System.Action? OnPlayerDied;

public void ResetBoard(bool resetScore = false)
{
    System.Array.Clear(_grid, 0, _grid.Length);
    System.Array.Clear(_fillTypes, 0, _fillTypes.Length);
    _trail.Clear();
    _isDrawing = false;
    _activeDrawMode = DrawMode.None;
    _previousDistinctWispRooms = 1;

    if (resetScore) Score = 0;

    for (int x = 0; x < cols; x++)
    {
        _grid[x] = Claimed;
        _grid[(rows - 1) * cols + x] = Claimed;
    }
    for (int y = 0; y < rows; y++)
    {
        _grid[y * cols] = Claimed;
        _grid[y * cols + (cols - 1)] = Claimed;
    }

    _playerCell = new Vector2Int(cols / 2, 0);
    RecalculateClaimedPercentage();
    _textureDirty = true;
}

public void AddBonusScore(int points)
{
    if (points > 0) Score += points;
}

Use code with caution.
Update HandlePlayerMovement, AbortTrail, and KillPlayerFromHazard in SegmentoroidBoard.cs:
csharp
// At the top of HandlePlayerMovement(float dt):
if (ControlsLocked) return;

// Inside AbortTrail(), at the end:
OnPlayerDied?.Invoke();

// Replace KillPlayerFromHazard():
public void KillPlayerFromHazard()
{
    if (ControlsLocked) return;

    if (_isDrawing)
    {
        AbortTrail();
    }
    else
    {
        _playerCell = new Vector2Int(cols / 2, 0);
        _textureDirty = true;
        OnPlayerDied?.Invoke();
    }
}

Use code with caution.

2. Add ResetPosition() to SegmentoroidCrawler.cs

Add this public method to SegmentoroidCrawler so SegmentoroidGameManager can send patrolling Crawler back to their starting corners on death or stage start, plus a SetSpeed(float) helper:
csharp
public void ResetPosition()
{
    if (board == null) return;
    _currentCell = board.FindNearestBorderCell(startCell);
    _previousCell = _currentCell;
    _dirIndex = clockwise ? 1 : 3;
    _stepProgress = 0f;
    transform.position = board.CellToWorld(_currentCell);
}

public void SetSpeed(float speed) => cellsPerSecond = speed;

Use code with caution.

3. SegmentoroidGameManager.cs (Unity 7 / C# 14)

Attach this to a GameManager GameObject. It coordinates lives, stage progression, difficulty scaling, and game-over restarts.
csharp
#nullable enable
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class SegmentoroidGameManager : MonoBehaviour
{
    [Header("Core References")]
    [SerializeField] private SegmentoroidBoard board = null!;
    [SerializeField] private List<SegmentoroidRibbon> wispRibbons = [];
    [SerializeField] private List<SegmentoroidCrawler> crawlerEnemies = [];

    [Header("Rules & Progression")]
    [SerializeField] private int startingLives = 3;
    [SerializeField, Range(50f, 95f)] private float targetClaimPercentage = 75f;
    [SerializeField] private int bonusPerPercentOverTarget = 1000;
    [SerializeField] private int splitBonusPerRoom = 2500;
    [SerializeField] private float baseCrawlerSpeed = 32f;
    [SerializeField] private float crawlerSpeedGainPerStage = 4f;

    public int Stage { get; private set; } = 1;
    public int Lives { get; private set; }
    public float TargetClaimPercentage => targetClaimPercentage;
    public bool IsGameOver { get; private set; }

    public event System.Action<int, int>? OnStageCleared; // (clearedStage, bonusPoints)
    public event System.Action<int>? OnLifeLost;          // (remainingLives)
    public event System.Action? OnGameOver;
    public event System.Action? OnGameRestarted;

    private bool _transitioning;

    private void OnEnable()
    {
        if (board != null)
        {
            board.OnPlayerDied += HandlePlayerDied;
            board.OnTerritoryClaimed += HandleTerritoryClaimed;
            board.OnSegmentoroidSplit += HandleSegmentoroidSplit;
        }
    }

    private void OnDisable()
    {
        if (board != null)
        {
            board.OnPlayerDied -= HandlePlayerDied;
            board.OnTerritoryClaimed -= HandleTerritoryClaimed;
            board.OnSegmentoroidSplit -= HandleSegmentoroidSplit;
        }
    }

    private void Start()
    {
        StartNewGame();
    }

    private void Update()
    {
        if (!IsGameOver) return;

        Keyboard? kb = Keyboard.current;
        if (kb != null && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
        {
            StartNewGame();
        }
    }

    public void StartNewGame()
    {
        StopAllCoroutines();
        _transitioning = false;
        IsGameOver = false;
        Stage = 1;
        Lives = startingLives;

        board.ControlsLocked = false;
        board.ResetBoard(resetScore: true);
        ConfigureEntitiesForStage(Stage);
        OnGameRestarted?.Invoke();
    }

    private void HandleTerritoryClaimed(int cellsClaimed, SegmentoroidBoard.DrawMode mode, int pointsAwarded)
    {
        if (_transitioning || IsGameOver) return;

        if (board.ClaimedPercentage >= targetClaimPercentage)
        {
            StartCoroutine(StageClearSequence());
        }
    }

    private void HandleSegmentoroidSplit(int roomCount)
    {
        if (_transitioning || IsGameOver) return;
        board.AddBonusScore(roomCount * splitBonusPerRoom);
    }

    private void HandlePlayerDied()
    {
        if (_transitioning || IsGameOver) return;

        Lives = Mathf.Max(0, Lives - 1);
        OnLifeLost?.Invoke(Lives);

        if (Lives <= 0)
        {
            IsGameOver = true;
            board.ControlsLocked = true;
            OnGameOver?.Invoke();
        }
        else
        {
            StartCoroutine(RespawnRecoverySequence());
        }
    }

    private IEnumerator RespawnRecoverySequence()
    {
        _transitioning = true;
        board.ControlsLocked = true;

        yield return new WaitForSeconds(1.1f);

        foreach (SegmentoroidCrawler crawler in crawlerEnemies)
        {
            if (crawler != null) crawler.ResetPosition();
        }

        board.ControlsLocked = false;
        _transitioning = false;
    }

    private IEnumerator StageClearSequence()
    {
        _transitioning = true;
        board.ControlsLocked = true;

        int overPct = Mathf.Max(0, Mathf.FloorToInt(board.ClaimedPercentage - targetClaimPercentage));
        int bonus = overPct * bonusPerPercentOverTarget;
        board.AddBonusScore(bonus);

        OnStageCleared?.Invoke(Stage, bonus);

        yield return new WaitForSeconds(2.2f);

        Stage++;
        board.ResetBoard(resetScore: false);
        ConfigureEntitiesForStage(Stage);

        board.ControlsLocked = false;
        _transitioning = false;
    }

    private void ConfigureEntitiesForStage(int stageNumber)
    {
        // Stage 1: 1 Wisp; Stage 2+: 2 Wisp
        int activeWispCount = stageNumber >= 2 ? 2 : 1;
        for (int i = 0; i < wispRibbons.Count; i++)
        {
            if (wispRibbons[i] == null) continue;
            bool shouldBeActive = i < activeWispCount;
            wispRibbons[i].gameObject.SetActive(shouldBeActive);
            if (shouldBeActive) wispRibbons[i].ResetEndpoints();
        }

        // Escalate Crawler speed each stage and activate Hunter Crawler from Stage 3 onward
        float speed = baseCrawlerSpeed + (stageNumber - 1) * crawlerSpeedGainPerStage;
        bool superMode = stageNumber >= 3;

        foreach (SegmentoroidCrawler crawler in crawlerEnemies)
        {
            if (crawler == null) continue;
            crawler.SetSpeed(speed);
            crawler.IsHunter Crawler = superMode;
            crawler.ResetPosition();
        }
    }
}

Use code with caution.

4. Wiring Stage, Lives & Game Over into SegmentoroidHud.cs

Add [SerializeField] private SegmentoroidGameManager gameManager = null!; to SegmentoroidHud, add two labels (_stageLabel and _livesLabel) to topBar, and subscribe to the manager's lifecycle events:
csharp
[SerializeField] private SegmentoroidGameManager gameManager = null!;

private Label _stageLabel = null!;
private Label _livesLabel = null!;

Use code with caution.
Inside OnEnable() / OnDisable(), subscribe/unsubscribe gameManager.OnStageCleared, gameManager.OnLifeLost, gameManager.OnGameOver, and gameManager.OnGameRestarted:
csharp
private void HandleStageCleared(int clearedStage, int bonus) =>
    ShowCallout($"STAGE {clearedStage} CLEAR!  +{bonus:N0} BONUS", new Color(0.35f, 1f, 0.6f), 2.1f);

private void HandleLifeLost(int remainingLives)
{
    if (remainingLives > 0)
        ShowCallout($"HIT!  {remainingLives} {(remainingLives == 1 ? "LIFE" : "LIVES")} LEFT", new Color(1f, 0.35f, 0.35f), 1.1f);
}

private void HandleGameOver() =>
    ShowCallout("GAME OVER — PRESS [R] TO RESTART", new Color(1f, 0.3f, 0.35f), 999f);

private void HandleGameRestarted()
{
    _calloutTimer = 0f;
    _calloutLabel.style.display = DisplayStyle.None;
}

Use code with caution.
And inside SegmentoroidHud.Update(), update the stage and lives labels right alongside _scoreLabel:
csharp
if (gameManager != null)
{
    _stageLabel.text = $"STAGE  {gameManager.Stage}";
    _livesLabel.text = $"LIVES  {new string('▲', gameManager.Lives)}";
}

Use code with caution.

Unity 7 Scene Wiring

1. Create an empty GameObject named GameManager and attach SegmentoroidGameManager.cs.
2. Assign Board, your Wisp_A / Wisp_B list, and your Crawler_CW / Crawler_CCW list in the Inspector.
3. Drag GameManager into the Game Manager slot on SegmentoroidHud.
4. Press Play—clearing 75% advances to Stage 2 (activating the second Wisp), Stage 3 upgrades Crawler into trail-chasing Hunter Crawler, and losing all 3 lives triggers the Game Over prompt with [R] instant restart.
Would you like to add the burning Fuse timer (the final core arcade hazard that ignites on your trail if you stop moving mid-cut) or procedural retro WebAudio/AudioClip sound effects (draw buzz, capture chime, Wisp split, and death explosion) in Unity 7?

procedural retro WebAudio/AudioClip sound effects

To add procedural retro AudioClip sound effects in Unity 7 without external .wav files, synthesize mono PCM buffers at 44,100 Hz via AudioClip.Create and SetData on startup—generating classic 8-bit square, triangle, frequency-swept arpeggios, and LFSR/white-noise bursts.

SegmentoroidSynthAudio.cs (Unity 7 / C# 14)

Attach this to a SoundManager GameObject and wire up Board and GameManager. It automatically subscribes to your existing gameplay events and drives a continuous pitch-modulated buzz while carving (Fast Draw vs. Slow Draw).
csharp
#nullable enable
using UnityEngine;

public sealed class SegmentoroidSynthAudio : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private SegmentoroidBoard board = null!;
    [SerializeField] private SegmentoroidGameManager gameManager = null!;

    [Header("Master Volume")]
    [SerializeField, Range(0f, 1f)] private float masterVolume = 0.35f;

    private const int SampleRate = 44100;

    private AudioSource _sfxSource = null!;
    private AudioSource _drawLoopSource = null!;

    private AudioClip _drawBuzzClip = null!;
    private AudioClip _captureFastClip = null!;
    private AudioClip _captureSlowClip = null!;
    private AudioClip _splitFanfareClip = null!;
    private AudioClip _deathExplosionClip = null!;
    private AudioClip _stageClearClip = null!;
    private AudioClip _gameOverClip = null!;

    private enum WaveType { Square, Triangle, Sawtooth, Noise }

    private void Awake()
    {
        _sfxSource = gameObject.AddComponent<AudioSource>();
        _sfxSource.playOnAwake = false;

        _drawLoopSource = gameObject.AddComponent<AudioSource>();
        _drawLoopSource.playOnAwake = false;
        _drawLoopSource.loop = true;

        BuildAllClips();
        _drawLoopSource.clip = _drawBuzzClip;
    }

    private void OnEnable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed += HandleTerritoryClaimed;
            board.OnSegmentoroidSplit += HandleSegmentoroidSplit;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost += HandleLifeLost;
            gameManager.OnStageCleared += HandleStageCleared;
            gameManager.OnGameOver += HandleGameOver;
        }
    }

    private void OnDisable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed -= HandleTerritoryClaimed;
            board.OnSegmentoroidSplit -= HandleSegmentoroidSplit;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost -= HandleLifeLost;
            gameManager.OnStageCleared -= HandleStageCleared;
            gameManager.OnGameOver -= HandleGameOver;
        }
    }

    private void OnDestroy()
    {
        DestroyClip(_drawBuzzClip);
        DestroyClip(_captureFastClip);
        DestroyClip(_captureSlowClip);
        DestroyClip(_splitFanfareClip);
        DestroyClip(_deathExplosionClip);
        DestroyClip(_stageClearClip);
        DestroyClip(_gameOverClip);
    }

    private void Update()
    {
        if (board == null) return;

        bool isDrawing = board.IsPlayerDrawing && !board.ControlsLocked;
        if (isDrawing)
        {
            if (!_drawLoopSource.isPlaying)
            {
                _drawLoopSource.volume = masterVolume * 0.45f;
                _drawLoopSource.Play();
            }

            // Higher pitch warble for Fast Draw, lower tense hum for Slow Draw
            float basePitch = board.CurrentDrawMode == SegmentoroidBoard.DrawMode.Slow ? 0.72f : 1.15f;
            _drawLoopSource.pitch = basePitch + Mathf.Sin(Time.time * 28f) * 0.06f;
        }
        else if (_drawLoopSource.isPlaying)
        {
            _drawLoopSource.Stop();
        }
    }

    private void HandleTerritoryClaimed(int cells, SegmentoroidBoard.DrawMode mode, int points)
    {
        if (points <= 0) return;
        AudioClip clip = mode == SegmentoroidBoard.DrawMode.Slow ? _captureSlowClip : _captureFastClip;
        _sfxSource.PlayOneShot(clip, masterVolume);
    }

    private void HandleSegmentoroidSplit(int rooms) =>
        _sfxSource.PlayOneShot(_splitFanfareClip, masterVolume * 1.1f);

    private void HandleLifeLost(int remainingLives) =>
        _sfxSource.PlayOneShot(_deathExplosionClip, masterVolume * 1.15f);

    private void HandleStageCleared(int stage, int bonus) =>
        _sfxSource.PlayOneShot(_stageClearClip, masterVolume);

    private void HandleGameOver() =>
        _sfxSource.PlayOneShot(_gameOverClip, masterVolume);

    private void BuildAllClips()
    {
        // 1. Seamless 1-second loopable square/saw buzz for active trail drawing
        _drawBuzzClip = CreateSeamlessLoop("SegmentoroidDrawBuzz", 140f, 1.0f, WaveType.Sawtooth);

        // 2. Fast capture: quick rising 3-note arpeggio (C5 - E5 - G5)
        _captureFastClip = CreateArpeggio("SegmentoroidCaptureFast", [523.25f, 659.25f, 783.99f], 0.055f, WaveType.Square);

        // 3. Slow capture (2x): richer 4-note octave arpeggio (C5 - E5 - G5 - C6)
        _captureSlowClip = CreateArpeggio("SegmentoroidCaptureSlow", [523.25f, 659.25f, 783.99f, 1046.50f], 0.065f, WaveType.Square);

        // 4. Wisp split fanfare: rapid arcade power-up sweep
        _splitFanfareClip = CreateArpeggio("SegmentoroidSplit", [440f, 554.37f, 659.25f, 880f, 1108.73f, 1318.51f], 0.06f, WaveType.Triangle);

        // 5. Death explosion: pitched-down retro white-noise burst
        _deathExplosionClip = CreateNoiseExplosion("SegmentoroidDeath", 0.55f);

        // 6. Stage clear fanfare
        _stageClearClip = CreateArpeggio("SegmentoroidStageClear", [523.25f, 659.25f, 783.99f, 1046.50f, 783.99f, 1046.50f], 0.11f, WaveType.Square);

        // 7. Game over descending cadence
        _gameOverClip = CreateArpeggio("SegmentoroidGameOver", [392.00f, 369.99f, 349.23f, 329.63f, 261.63f], 0.16f, WaveType.Sawtooth);
    }

    private static AudioClip CreateSeamlessLoop(string clipName, float freq, float durationSeconds, WaveType wave)
    {
        // Snap frequency so an exact integer number of cycles fits in the buffer (zero click at loop seam)
        int totalSamples = Mathf.RoundToInt(SampleRate * durationSeconds);
        float cycles = Mathf.Max(1f, Mathf.Round(freq * durationSeconds));
        float exactFreq = cycles / durationSeconds;

        float[] data = new float[totalSamples];
        for (int i = 0; i < totalSamples; i++)
        {
            float t = i / (float)SampleRate;
            float phase = Mathf.Repeat(t * exactFreq, 1f);
            data[i] = SampleWave(wave, phase) * 0.35f;
        }

        AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, SampleRate, stream: false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateArpeggio(string clipName, float[] notesHz, float noteDuration, WaveType wave)
    {
        int samplesPerNote = Mathf.RoundToInt(SampleRate * noteDuration);
        int totalSamples = samplesPerNote * notesHz.Length;
        float[] data = new float[totalSamples];

        for (int n = 0; n < notesHz.Length; n++)
        {
            float freq = notesHz[n];
            int offset = n * samplesPerNote;

            for (int i = 0; i < samplesPerNote; i++)
            {
                float localT = i / (float)samplesPerNote;
                // Crisp attack + exponential decay envelope per note
                float env = Mathf.Min(1f, localT * 20f) * Mathf.Exp(-3.2f * localT);
                float phase = Mathf.Repeat((i / (float)SampleRate) * freq, 1f);
                data[offset + i] = SampleWave(wave, phase) * env * 0.5f;
            }
        }

        AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, SampleRate, stream: false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateNoiseExplosion(string clipName, float durationSeconds)
    {
        int totalSamples = Mathf.RoundToInt(SampleRate * durationSeconds);
        float[] data = new float[totalSamples];

        // Simple 15-bit LFSR shift register for authentic 8-bit arcade explosion grit
        uint lfsr = 0x7FFF;
        float heldSample = 0f;
        int holdCounter = 0;

        for (int i = 0; i < totalSamples; i++)
        {
            float progress = i / (float)totalSamples;
            // Lower sample-and-hold rate over time so the explosion sweeps downward in pitch
            int holdStep = 2 + Mathf.FloorToInt(progress * 28f);

            if (--holdCounter <= 0)
            {
                holdCounter = holdStep;
                uint bit = ((lfsr >> 0) ^ (lfsr >> 1)) & 1u;
                lfsr = (lfsr >> 1) | (bit << 14);
                heldSample = (lfsr & 1u) == 1u ? 1f : -1f;
            }

            float env = Mathf.Pow(1f - progress, 1.6f);
            data[i] = heldSample * env * 0.65f;
        }

        AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, SampleRate, stream: false);
        clip.SetData(data, 0);
        return clip;
    }

    private static float SampleWave(WaveType wave, float phase) => wave switch
    {
        WaveType.Square => phase < 0.5f ? 1f : -1f,
        WaveType.Triangle => 1f - 4f * Mathf.Abs(Mathf.Round(phase - 0.25f) - (phase - 0.25f)),
        WaveType.Sawtooth => 2f * phase - 1f,
        _ => 0f
    };

    private static void DestroyClip(AudioClip? clip)
    {
        if (clip != null) Destroy(clip);
    }
}
Use code with caution.

Unity 7 Setup

1. Create an empty GameObject named SoundManager and attach SegmentoroidSynthAudio.cs.
2. Drag Board and GameManager into its two Inspector slots (ensure your Main Camera has an AudioListener attached, which Unity adds by default).
3. Press Play—carving plays a warbling synth buzz (pitched higher for Fast Draw and lower for Slow Draw), captures trigger rising arpeggios, splitting Wisp plays a power-up fanfare, and collisions trigger a down-sweeping 8-bit LFSR explosion.
Would you like to add the burning Fuse timer (the final classic arcade hazard that ignites on your active line when you pause mid-cut, complete with a crackling fuse sound hook) or packaging & URP post-processing glow (Bloom) so the Wisp ribbon and Crawler pop like an arcade CRT?

packaging & URP post-processing glow

To make the Wisp ribbon, trails, and Crawler pop like an arcade CRT in Unity 7, add a URP Global Volume with HDR Bloom and drive HDR emission colors (intensity > 1.0) on your procedural meshes—then package it cleanly via Build Profiles.

1. Enabling HDR Glow (Bloom) in URP

Because your SegmentoroidBoard background sits near (10, 12, 22) (~0.04 linear brightness), setting a Bloom threshold around 1.0 ensures only HDR colors (> 1.0 intensity) glow while your board fill stays sharp.

A. Scene & Camera Setup

1. Main Camera: Select your Main Camera, expand Rendering in the Inspector, and check Post Processing.
2. Global Volume:
	• Create Volume > Global Volume in the Hierarchy (GameObject > Volume > Global Volume).
	• Click New next to Profile to create a VolumeProfile asset.
	• Click Add Override > Post-processing > Bloom:
		• Threshold: 1.0
		• Intensity: 0.45 (subtle arcade phosphor halo without washing out the board)
		• Scatter: 0.65
	• (Optional) Click Add Override > Post-processing > Vignette (Intensity: 0.25) for a subtle curved CRT corner shadow.

B. Feeding HDR Colors into SegmentoroidRibbon and SegmentoroidCrawler

Color32 clamps RGB channels to [0..255] (1.0), which won't trigger Bloom above a 1.0 threshold. Switching SegmentoroidRibbon to Mesh.SetColors(List<Color>) (or Color[]) and boosting the RGB multiplier lets the ribbon glow natively:
In SegmentoroidRibbon.cs:
Add a [SerializeField, Range(1f, 4f)] private float hdrGlowIntensity = 2.2f; field, swap _colors from Color32[] to Color[], and update the color assignment inside RebuildMesh():
csharp
Color col = Color.HSVToRGB(hue, 0.9f, brightness) * hdrGlowIntensity;
col.a = 1f;

_colors[v] = col;
_colors[v + 1] = col;
_colors[v + 2] = col;
_colors[v + 3] = col;
Use code with caution.
(Use _mesh.colors = _colors; instead of _mesh.colors32 = _colors;.)
In SegmentoroidCrawler.cs:
Multiply the color passed to _material by 2.4f inside UpdateVisualColor():
csharp
private void UpdateVisualColor()
{
    if (_material == null) return;
    Color c = (isHunter Crawler ? superColor : normalColor) * 2.4f;
    c.a = 1f;
    _material.SetColor("_BaseColor", c);
    _material.color = c;
}
Use code with caution.
(Ensure your URP Asset under Project Settings > Graphics has HDR enabled so Bloom reads values above 1.0.)

2. Packaging & Exporting in Unity 7

1. Verify Runtime Asset Survival:
	• All shaders referenced via Shader.Find(...) in our scripts (Universal Render Pipeline/Unlit and Universal Render Pipeline/Particles/Unlit) are included in URP builds automatically, provided a URP Asset is assigned in Edit > Project Settings > Graphics > Default Render Pipeline.
	• Because SegmentoroidHud.cs creates its PanelSettings at runtime when none is assigned, make sure you create a real PanelSettings asset (Assets > Create > UI Toolkit > Panel Settings Asset) and assign it to the UIDocument component on HUD—otherwise Unity's build stripper may strip unused UI Toolkit default shaders in a standalone player.
2. Configure Player Settings (Edit > Project Settings > Player):
	• Company Name & Product Name: Set your studio and game title (e.g., Segmentoroid).
	• Resolution and Presentation: Set Fullscreen Mode to Fullscreen Window (or Windowed at 1280 × 720 / 1920 × 1080 so the 16:10 board and top HUD bar keep crisp proportions).
3. Build via Build Profiles (File > Build Profiles):
	• Click Add Open Scenes to include your active game scene.
	• Select your target platform (Windows, macOS, Linux, or Web) and click Switch Platform if needed.
	• For Windows: leave Architecture at x86_64 and click Build into a clean output folder (keep the .exe together with _Data, GameAssembly.dll / CoreCLR runtime folder, and UnityPlayer.dll when zipping for distribution).
	• For Web (WebGL): under Player Settings > Publishing Settings, set Compression Format to Gzip (or Disabled if testing locally via a simple static file server that doesn't send Content-Encoding headers).
Would you like to add a persistent high-score table (saved via PlayerPrefs / JSON on the HUD) or a CRT scanline full-screen URP Renderer Feature to complete the arcade cabinet look?

CRT scanline full-screen URP Renderer Feature

To add a CRT scanline full-screen URP Renderer Feature in Unity 7, pair a URP Full Screen Shader (with subtle horizontal scanlines, RGB phosphor aperture grille, and barrel curvature) with Unity's built-in FullScreenPassRendererFeature—requiring zero custom Render Graph boilerplate.

1. Create the CRT Full-Screen Shader (CrtArcadeEffect.shader)

Create a new shader asset (Assets > Create > Shader > Unlit Shader), name it CrtArcadeEffect, and replace its contents with the URP Render Graph–compatible HLSL below:
hlsl
Shader "Hidden/Segmentoroid/CrtArcadeEffect"
{
    Properties
    {
        _ScanlineDensity ("Scanline Density", Float) = 320.0
        _ScanlineIntensity ("Scanline Intensity", Range(0, 1)) = 0.28
        _GrilleIntensity ("Phosphor Grille Intensity", Range(0, 1)) = 0.12
        _Curvature ("Barrel Curvature", Range(0, 0.25)) = 0.06
        _VignetteStrength ("Edge Vignette", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "CrtFullScreenPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _ScanlineDensity;
            float _ScanlineIntensity;
            float _GrilleIntensity;
            float _Curvature;
            float _VignetteStrength;

            float2 CurveUV(float2 uv)
            {
                float2 centered = uv * 2.0 - 1.0;
                float2 offset = abs(centered.yx) * _Curvature;
                centered += centered * offset * offset;
                return centered * 0.5 + 0.5;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 curvedUV = CurveUV(input.texcoord);

                // Mask outside curved tube bezel to black
                if (curvedUV.x < 0.0 || curvedUV.x > 1.0 || curvedUV.y < 0.0 || curvedUV.y > 1.0)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                // Sample the scene color buffer provided by FullScreenPassRendererFeature
                half3 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, curvedUV).rgb;

                // 1. Horizontal CRT scanlines
                float scanWave = sin(curvedUV.y * _ScanlineDensity * TWO_PI);
                float scanMask = 1.0 - _ScanlineIntensity * (0.5 - 0.5 * scanWave);
                color *= scanMask;

                // 2. Subtle vertical RGB aperture grille
                float pixelX = curvedUV.x * _ScreenParams.x;
                float3 grille = float3(
                    0.5 + 0.5 * sin(pixelX * 2.094),
                    0.5 + 0.5 * sin(pixelX * 2.094 + 2.094),
                    0.5 + 0.5 * sin(pixelX * 2.094 + 4.188)
                );
                color *= lerp(1.0, 0.8 + 0.4 * grille, _GrilleIntensity);

                // 3. Soft CRT tube corner vignette
                float2 vigUV = curvedUV * (1.0 - curvedUV.yx);
                float vig = pow(saturate(vigUV.x * vigUV.y * 16.0), _VignetteStrength);
                color *= vig;

                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
Use code with caution.

2. Wire It into Your URP Renderer

1. Create the Material: Right-click CrtArcadeEffect.shader in the Project window and select Create > Material (name it M_CrtArcadeEffect).
2. Locate Your URP Renderer Asset:
	• Open Edit > Project Settings > Graphics and double-click your active URP Asset to inspect it.
	• Under Renderer List, double-click your active Universal Renderer Data asset (usually PC_Renderer or UniversalRenderer).
3. Add the Full Screen Pass:
	• In the Universal Renderer Data Inspector, click Add Renderer Feature > Full Screen Pass Renderer Feature.
	• Configure the feature:
		• Injection Point: After Rendering Post Processing (so Bloom glows before scanlines slice across the image—just like a real CRT phosphor screen).
		• Fetch Color Buffer: Checked (supplies _BlitTexture to the shader).
		• Pass Material: Drag in M_CrtArcadeEffect.
4. Verify UI Toolkit Layering (Optional):
	• By default, FullScreenPassRendererFeature runs before Screen Space Overlay UI, so your SegmentoroidHud stays razor-sharp above the curved screen—or if you want the HUD inside the curved CRT glass too, switch your PanelSettings Render Mode to World Space or Render Texture.
Would you like to add a persistent high-score leaderboard (saved via JSON on the HUD) or a burning Fuse timer (that chases along your active trail if you stop moving mid-cut) to finish off the core arcade feature set?

persistent high-score leaderboard

To add a persistent high-score leaderboard in Unity 7, store the top 5 runs in a JSON file at Application.persistentDataPath (which works reliably across Windows, macOS, Linux, and WebGL without PlayerPrefs string-size limits) and display an arcade-style Top 5 Overlay on your existing UI Toolkit HUD whenever OnGameOver fires.

1. SegmentoroidLeaderboard.cs (JSON Persistence & Top-5 Sorting)

Attach this to your GameManager GameObject. When OnGameOver triggers, it records the player's score and stage reached, sorts the top 5 entries, saves them to segmentoroid_highscores.json, and exposes the ranked list to SegmentoroidHud.
csharp
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public sealed class SegmentoroidLeaderboard : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private SegmentoroidBoard board = null!;
    [SerializeField] private SegmentoroidGameManager gameManager = null!;

    [Header("Settings")]
    [SerializeField] private int maxEntries = 5;
    [SerializeField] private string playerTag = "YOU";

    [Serializable]
    public struct ScoreEntry
    {
        public string Initials;
        public int Score;
        public int Stage;
        public string Date;
    }

    [Serializable]
    private sealed class ScoreTable
    {
        public List<ScoreEntry> Entries = [];
    }

    private ScoreTable _table = new();
    private string SavePath => Path.Combine(Application.persistentDataPath, "segmentoroid_highscores.json");

    public IReadOnlyList<ScoreEntry> Entries => _table.Entries;
    public int HighScore => _table.Entries.Count > 0 ? _table.Entries[0].Score : 0;
    public int LastPlacedRank { get; private set; } = -1; // 0-based index if the latest run placed in Top 5

    public event Action? OnLeaderboardUpdated;

    private void Awake()
    {
        Load();
    }

    private void OnEnable()
    {
        if (gameManager != null)
        {
            gameManager.OnGameOver += HandleGameOver;
            gameManager.OnGameRestarted += HandleGameRestarted;
        }
    }

    private void OnDisable()
    {
        if (gameManager != null)
        {
            gameManager.OnGameOver -= HandleGameOver;
            gameManager.OnGameRestarted -= HandleGameRestarted;
        }
    }

    private void HandleGameRestarted()
    {
        LastPlacedRank = -1;
    }

    private void HandleGameOver()
    {
        if (board == null || gameManager == null) return;
        RecordRun(playerTag, board.Score, gameManager.Stage);
    }

    public void RecordRun(string initials, int score, int stage)
    {
        LastPlacedRank = -1;
        if (score <= 0)
        {
            OnLeaderboardUpdated?.Invoke();
            return;
        }

        ScoreEntry newEntry = new()
        {
            Initials = string.IsNullOrWhiteSpace(initials) ? "AAA" : initials.Trim().ToUpperInvariant(),
            Score = score,
            Stage = stage,
            Date = DateTime.Now.ToString("yyyy-MM-dd")
        };

        _table.Entries.Add(newEntry);
        _table.Entries = _table.Entries
            .OrderByDescending(e => e.Score)
            .ThenByDescending(e => e.Stage)
            .Take(maxEntries)
            .ToList();

        // Find where the newly submitted run landed so the HUD can highlight it
        for (int i = 0; i < _table.Entries.Count; i++)
        {
            if (_table.Entries[i].Score == newEntry.Score &&
                _table.Entries[i].Stage == newEntry.Stage &&
                _table.Entries[i].Date == newEntry.Date)
            {
                LastPlacedRank = i;
                break;
            }
        }

        Save();
        OnLeaderboardUpdated?.Invoke();
    }

    public void ClearAllScores()
    {
        _table = new ScoreTable();
        LastPlacedRank = -1;
        if (File.Exists(SavePath)) File.Delete(SavePath);
        OnLeaderboardUpdated?.Invoke();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(SavePath))
            {
                string json = File.ReadAllText(SavePath);
                ScoreTable? loaded = JsonUtility.FromJson<ScoreTable>(json);
                if (loaded != null) _table = loaded;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SegmentoroidLeaderboard] Failed to load scores: {ex.Message}");
            _table = new ScoreTable();
        }
    }

    private void Save()
    {
        try
        {
            string json = JsonUtility.ToJson(_table, prettyPrint: true);
            File.WriteAllText(SavePath, json);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SegmentoroidLeaderboard] Failed to save scores: {ex.Message}");
        }
    }
}
Use code with caution.

2. Displaying High Score & Game-Over Table in SegmentoroidHud.cs

Add a [SerializeField] private SegmentoroidLeaderboard leaderboard = null!; reference to SegmentoroidHud, along with a HI-SCORE label in the top bar and a centered Top 5 Leaderboard Panel that pops up automatically on Game Over.

A. Fields & Event Wiring

Add these fields and event subscriptions inside SegmentoroidHud:
csharp
[SerializeField] private SegmentoroidLeaderboard leaderboard = null!;

private Label _highScoreLabel = null!;
private VisualElement _leaderboardPanel = null!;
private VisualElement _leaderboardRows = null!;
Use code with caution.
Subscribe to leaderboard.OnLeaderboardUpdated += RefreshLeaderboardView; inside OnEnable() (and unsubscribe in OnDisable()).

B. Building the Overlay Panel (inside BuildUi())

Add _highScoreLabel = CreateHudText("HI-SCORE  000000", 24, new Color(1f, 0.85f, 0.35f)); to topBar next to _scoreLabel, and append this overlay panel to root:
csharp
_leaderboardPanel = new VisualElement
{
    style =
    {
        position = Position.Absolute,
        alignSelf = Align.Center,
        top = 175,
        width = 520,
        paddingTop = 22,
        paddingBottom = 22,
        paddingLeft = 28,
        paddingRight = 28,
        backgroundColor = new Color(0.04f, 0.06f, 0.11f, 0.94f),
        borderTopWidth = 2,
        borderBottomWidth = 2,
        borderLeftWidth = 2,
        borderRightWidth = 2,
        borderTopColor = new Color(0.35f, 0.65f, 0.96f, 0.85f),
        borderBottomColor = new Color(0.35f, 0.65f, 0.96f, 0.85f),
        borderLeftColor = new Color(0.35f, 0.65f, 0.96f, 0.85f),
        borderRightColor = new Color(0.35f, 0.65f, 0.96f, 0.85f),
        borderTopLeftRadius = 8,
        borderTopRightRadius = 8,
        borderBottomLeftRadius = 8,
        borderBottomRightRadius = 8,
        display = DisplayStyle.None
    }
};

Label header = CreateHudText("TOP 5 HIGH SCORES", 24, new Color(0.45f, 0.85f, 1f));
header.style.unityTextAlign = TextAnchor.MiddleCenter;
header.style.marginBottom = 14;
_leaderboardPanel.Add(header);

_leaderboardRows = new VisualElement
{
    style = { flexDirection = FlexDirection.Column }
};
_leaderboardPanel.Add(_leaderboardRows);

Label restartHint = CreateHudText("PRESS [R] TO PLAY AGAIN", 18, new Color(0.75f, 0.85f, 0.95f));
restartHint.style.unityTextAlign = TextAnchor.MiddleCenter;
restartHint.style.marginTop = 16;
_leaderboardPanel.Add(restartHint);

root.Add(_leaderboardPanel);
Use code with caution.

C. Updating the Top Bar & Rendering Rows

In SegmentoroidHud.Update(), keep the live HI-SCORE counter updated even mid-run if the player beats the standing record:
csharp
if (leaderboard != null)
{
    int liveBest = Mathf.Max(leaderboard.HighScore, board.Score);
    _highScoreLabel.text = $"HI-SCORE  {liveBest:000000}";
}
Use code with caution.
Then add RefreshLeaderboardView() and toggle _leaderboardPanel visibility on Game Over / Restart:
csharp
private void RefreshLeaderboardView()
{
    if (leaderboard == null || _leaderboardRows == null) return;

    _leaderboardRows.Clear();
    IReadOnlyList<SegmentoroidLeaderboard.ScoreEntry> entries = leaderboard.Entries;

    if (entries.Count == 0)
    {
        Label empty = CreateHudText("NO SCORES RECORDED YET", 18, new Color(0.6f, 0.68f, 0.8f));
        empty.style.unityTextAlign = TextAnchor.MiddleCenter;
        _leaderboardRows.Add(empty);
        return;
    }

    for (int i = 0; i < entries.Count; i++)
    {
        SegmentoroidLeaderboard.ScoreEntry entry = entries[i];
        bool isNewRecord = (i == leaderboard.LastPlacedRank);
        Color rowColor = isNewRecord ? new Color(1f, 0.88f, 0.28f) : new Color(0.88f, 0.94f, 1f);

        VisualElement row = new()
        {
            style =
            {
                flexDirection = FlexDirection.Row,
                justifyContent = Justify.SpaceBetween,
                paddingTop = 5,
                paddingBottom = 5,
                paddingLeft = 8,
                paddingRight = 8,
                backgroundColor = isNewRecord ? new Color(0.25f, 0.2f, 0.05f, 0.6f) : Color.clear
            }
        };

        row.Add(CreateHudText($"#{i + 1}  {entry.Initials}", 20, rowColor));
        row.Add(CreateHudText($"STG {entry.Stage}", 18, rowColor));
        row.Add(CreateHudText($"{entry.Score:000000}", 20, rowColor));
        _leaderboardRows.Add(row);
    }
}
Use code with caution.
(In HandleGameOver(), set _leaderboardPanel.style.display = DisplayStyle.Flex; and in HandleGameRestarted(), set _leaderboardPanel.style.display = DisplayStyle.None;.)

Unity 7 Setup

1. Add SegmentoroidLeaderboard.cs to your GameManager GameObject and assign Board and Game Manager.
2. Drag GameManager into the new Leaderboard slot on SegmentoroidHud.
3. Run a session and lose all 3 lives—your Top 5 table saves to segmentoroid_highscores.json and highlights your latest run in gold if it placed.
Would you like to add 3-letter arcade initial entry on the Game Over panel before saving, or implement the burning Fuse timer (that chases along your active line when you pause mid-cut)?

3-letter arcade initial entry

To add 3-letter arcade initial entry (A–Z, 0–9, -) on the Game Over panel before saving, have SegmentoroidLeaderboard check if a run qualifies for the Top 5 first (QualifiesForTop5), pause [R]/[Enter] instant restarts while initial entry is active, and let the player cycle characters with Up/Down and advance slots with Left/Right or Enter.

1. Updated SegmentoroidLeaderboard.cs (Qualifying Check & Pending Entry State)

Replace HandleGameOver and add QualifiesForTop5 + SubmitPendingScore so scores wait for initial confirmation before writing to segmentoroid_highscores.json:
csharp
public bool IsEnteringInitials { get; private set; }
public int PendingScore { get; private set; }
public int PendingStage { get; private set; }

public event Action? OnInitialEntryRequested;

private void HandleGameRestarted()
{
    LastPlacedRank = -1;
    IsEnteringInitials = false;
}

private void HandleGameOver()
{
    if (board == null || gameManager == null) return;

    int finalScore = board.Score;
    int finalStage = gameManager.Stage;

    if (QualifiesForTop5(finalScore))
    {
        PendingScore = finalScore;
        PendingStage = finalStage;
        IsEnteringInitials = true;
        OnInitialEntryRequested?.Invoke();
    }
    else
    {
        IsEnteringInitials = false;
        LastPlacedRank = -1;
        OnLeaderboardUpdated?.Invoke();
    }
}

public bool QualifiesForTop5(int score)
{
    if (score <= 0) return false;
    if (_table.Entries.Count < maxEntries) return true;
    return score > _table.Entries[^1].Score;
}

public void SubmitPendingScore(string initials)
{
    if (!IsEnteringInitials) return;

    IsEnteringInitials = false;
    RecordRun(initials, PendingScore, PendingStage);
}

Use code with caution.

2. Guard Restart Input in SegmentoroidGameManager.cs

Update SegmentoroidGameManager.Update() so pressing R or Enter doesn't accidentally wipe the screen while the player is typing or confirming their 3-letter initials:
csharp
[SerializeField] private SegmentoroidLeaderboard? leaderboard;

private void Update()
{
    if (!IsGameOver) return;
    if (leaderboard != null && leaderboard.IsEnteringInitials) return;

    Keyboard? kb = Keyboard.current;
    if (kb != null && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
    {
        StartNewGame();
    }
}

Use code with caution.
(Assign GameManager into SegmentoroidGameManager's Leaderboard slot in the Inspector.)

3. Arcade Initial Selector in SegmentoroidHud.cs

Add a 3-slot character drum (A–Z, 0–9, -) inside _leaderboardPanel that appears whenever OnInitialEntryRequested fires, then swaps directly to the saved Top 5 table once confirmed.

A. Fields & Event Subscriptions

Add these fields to SegmentoroidHud:
csharp
private const string InitialCharset = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-";

private VisualElement _initialEntryContainer = null!;
private readonly Label[] _initialSlotLabels = new Label[3];
private Label _restartHintLabel = null!;

private readonly int[] _charIndices =; // Defaults to "AAA"
private int _activeSlot;

Use code with caution.
In OnEnable() / OnDisable(), subscribe/unsubscribe leaderboard.OnInitialEntryRequested += HandleInitialEntryRequested;.

B. Building the 3-Slot Selector (inside BuildUi())

Add _initialEntryContainer inside _leaderboardPanel (right above _leaderboardRows), and store a reference to _restartHintLabel:
csharp
_initialEntryContainer = new VisualElement
{
    style =
    {
        flexDirection = FlexDirection.Column,
        alignItems = Align.Center,
        marginBottom = 14,
        paddingTop = 10,
        paddingBottom = 12,
        paddingLeft = 16,
        paddingRight = 16,
        backgroundColor = new Color(0.12f, 0.16f, 0.28f, 0.9f),
        borderTopLeftRadius = 6,
        borderTopRightRadius = 6,
        borderBottomLeftRadius = 6,
        borderBottomRightRadius = 6,
        display = DisplayStyle.None
    }
};

Label entryPrompt = CreateHudText("NEW HIGH SCORE! ENTER INITIALS", 18, new Color(1f, 0.88f, 0.28f));
entryPrompt.style.marginBottom = 10;
_initialEntryContainer.Add(entryPrompt);

VisualElement slotRow = new()
{
    style =
    {
        flexDirection = FlexDirection.Row,
        justifyContent = Justify.Center,
        alignItems = Align.Center
    }
};

for (int i = 0; i < 3; i++)
{
    Label slot = CreateHudText("A", 34, Color.white);
    slot.style.width = 44;
    slot.style.unityTextAlign = TextAnchor.MiddleCenter;
    slot.style.marginLeft = 6;
    slot.style.marginRight = 6;
    slot.style.paddingTop = 4;
    slot.style.paddingBottom = 4;
    slot.style.borderBottomWidth = 3;
    slot.style.borderBottomColor = new Color(0.4f, 0.6f, 0.9f);

    _initialSlotLabels[i] = slot;
    slotRow.Add(slot);
}

_initialEntryContainer.Add(slotRow);

Label controlsHint = CreateHudText("[UP/DOWN] LETTER   [LEFT/RIGHT] SLOT   [ENTER] SAVE", 13, new Color(0.7f, 0.8f, 0.92f));
controlsHint.style.marginTop = 10;
_initialEntryContainer.Add(controlsHint);

_leaderboardPanel.Add(_initialEntryContainer);

Use code with caution.

C. Handling Arcade Wheel Input (inside SegmentoroidHud.Update())

Call HandleInitialEntryInput() at the top of SegmentoroidHud.Update():
csharp
private void HandleInitialEntryRequested()
{
    _activeSlot = 0;
    _leaderboardPanel.style.display = DisplayStyle.Flex;
    _initialEntryContainer.style.display = DisplayStyle.Flex;
    _restartHintLabel.style.display = DisplayStyle.None;
    RefreshLeaderboardView();
    RefreshInitialSlots();
}

private void HandleInitialEntryInput()
{
    if (leaderboard == null || !leaderboard.IsEnteringInitials) return;

    Keyboard? kb = Keyboard.current;
    if (kb == null) return;

    int len = InitialCharset.Length;
    bool changed = false;

    // Cycle character up/down (wraps around A -> - -> 9 -> A)
    if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)
    {
        _charIndices[_activeSlot] = (_charIndices[_activeSlot] + 1) % len;
        changed = true;
    }
    else if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame)
    {
        _charIndices[_activeSlot] = (_charIndices[_activeSlot] - 1 + len) % len;
        changed = true;
    }

    // Move between slots 0, 1, 2
    if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame)
    {
        _activeSlot = Mathf.Max(0, _activeSlot - 1);
        changed = true;
    }
    else if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame)
    {
        _activeSlot = Mathf.Min(2, _activeSlot + 1);
        changed = true;
    }

    // Confirm: Enter / Space advances to next slot, or saves on the 3rd slot
    if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
    {
        if (_activeSlot < 2)
        {
            _activeSlot++;
            changed = true;
        }
        else
        {
            string initials = $"{InitialCharset[_charIndices[0]]}{InitialCharset[_charIndices[1]]}{InitialCharset[_charIndices[2]]}";
            _initialEntryContainer.style.display = DisplayStyle.None;
            _restartHintLabel.style.display = DisplayStyle.Flex;
            leaderboard.SubmitPendingScore(initials);
            return;
        }
    }

    if (changed) RefreshInitialSlots();
}

private void RefreshInitialSlots()
{
    for (int i = 0; i < 3; i++)
    {
        bool selected = (i == _activeSlot);
        _initialSlotLabels[i].text = InitialCharset[_charIndices[i]].ToString();
        _initialSlotLabels[i].style.color = selected ? new Color(1f, 0.9f, 0.25f) : Color.white;
        _initialSlotLabels[i].style.backgroundColor = selected ? new Color(0.28f, 0.24f, 0.06f, 0.85f) : Color.clear;
        _initialSlotLabels[i].style.borderBottomColor = selected
            ? new Color(1f, 0.9f, 0.25f)
            : new Color(0.35f, 0.5f, 0.75f);
    }
}

Use code with caution.
(Note: Remembered initials persist in _charIndices across games within the same session, so returning players don't have to dial their 3 letters from AAA every run.)
Would you like to add the burning Fuse timer (the final classic arcade hazard that ignites on your active trail when you pause mid-cut) or direct keyboard letter typing alongside the arcade Up/Down drum?

burning Fuse timer

To add the burning Fuse timer in Unity 7, track an inactivity timer whenever _isDrawing is active on SegmentoroidBoard: if the player pauses mid-cut longer than fuseIgnitionDelay (e.g., 0.45s), a glowing spark ignites at _trail[0] (where you left the wall) and burns forward along _trail toward your marker—pausing in place if you resume moving, and killing you if it reaches your current cell.

How the Arcade Fuse Works

• Stall Detection: Every frame while _isDrawing is true, if no movement step occurred, _stallTimer counts up.
• Ignition & Pursuit: Once _stallTimer >= fuseIgnitionDelay, _fuseActive turns true at _fuseTrailIndex = 0. While stalled, _fuseTrailIndex advances along _trail at fuseCellsPerSecond (slightly faster than Slow Draw so pausing during a Slow Draw is extra dangerous), consuming burned trail cells behind it.
• Resuming Movement: The moment you start moving again (StepPlayer), _stallTimer resets and the fuse holds its position on the line—giving you a tense race to reach the opposite wall before stalling again.

1. Updates to SegmentoroidBoard.cs (Fuse State, Texture Rendering & Events)

Add these fuse settings, events, and private state fields to SegmentoroidBoard:
csharp
[Header("Burning Fuse Hazard")]
[SerializeField] private float fuseIgnitionDelay = 0.45f;
[SerializeField] private float fuseCellsPerSecond = 34f;
[SerializeField] private Color32 burnedTrailColor = new(110, 35, 35, 255);
[SerializeField] private Color32 fuseHeadColor = new(255, 255, 220, 255);

public bool IsFuseBurning => _isDrawing && _fuseActive;
public event System.Action? OnFuseIgnited;

private float _stallTimer;
private bool _fuseActive;
private int _fuseTrailIndex;
private float _fuseStepAccumulator;
private bool _movedThisFrame;
Use code with caution.
Reset the fuse fields inside ResetBoard(), CompleteCapture(), and AbortTrail():
csharp
private void ResetFuseState()
{
    _stallTimer = 0f;
    _fuseActive = false;
    _fuseTrailIndex = 0;
    _fuseStepAccumulator = 0f;
}
Use code with caution.
(Call ResetFuseState(); inside ResetBoard(), CompleteCapture(), and AbortTrail().)
Update Update(), HandlePlayerMovement(), and add UpdateFuseHazard() in SegmentoroidBoard.cs:
csharp
private void Update()
{
    _movedThisFrame = false;
    HandlePlayerMovement(Time.deltaTime);
    UpdateFuseHazard(Time.deltaTime);
    CheckWispTrailCollision();

    if (_textureDirty)
    {
        RefreshTexture();
        _textureDirty = false;
    }
}
Use code with caution.
Inside StepPlayer(int dx, int dy, DrawMode requestedMode), mark _movedThisFrame = true; whenever _playerCell advances—and if _isDrawing was already active, reset _stallTimer = 0f; so the fuse pauses while you're moving.
Then add UpdateFuseHazard(float dt):
csharp
private void UpdateFuseHazard(float dt)
{
    if (!_isDrawing || ControlsLocked || _trail.Count == 0) return;

    if (_movedThisFrame)
    {
        _stallTimer = 0f;
        return;
    }

    _stallTimer += dt;
    if (_stallTimer < fuseIgnitionDelay) return;

    if (!_fuseActive)
    {
        _fuseActive = true;
        _fuseTrailIndex = 0;
        _fuseStepAccumulator = 0f;
        _textureDirty = true;
        OnFuseIgnited?.Invoke();
    }

    _fuseStepAccumulator += fuseCellsPerSecond * dt;
    while (_fuseStepAccumulator >= 1f)
    {
        _fuseStepAccumulator -= 1f;
        _fuseTrailIndex++;
        _textureDirty = true;

        // If the fuse reaches the player's tip of the trail, destroy the player
        if (_fuseTrailIndex >= _trail.Count - 1)
        {
            AbortTrail();
            return;
        }
    }
}
Use code with caution.
Finally, render the burned tail and bright flickering fuse head inside RefreshTexture() (right after drawing _grid pixels and before drawing the 3×3 player marker):
csharp
if (_isDrawing && _fuseActive && _trail.Count > 0)
{
    int clampedHead = Mathf.Clamp(_fuseTrailIndex, 0, _trail.Count - 1);

    // Darken already-burned segments behind the fuse spark
    for (int i = 0; i < clampedHead; i++)
    {
        Vector2Int burned = _trail[i];
        _pixels[burned.y * cols + burned.x] = burnedTrailColor;
    }

    // Draw a flickering 3x3 spark at the fuse head
    Vector2Int head = _trail[clampedHead];
    bool flicker = ((int)(Time.time * 30f) & 1) == 0;
    Color32 sparkCol = flicker ? fuseHeadColor : new Color32(255, 160, 40, 255);

    for (int oy = -1; oy <= 1; oy++)
    {
        for (int ox = -1; ox <= 1; ox++)
        {
            int fx = head.x + ox;
            int fy = head.y + oy;
            if (fx >= 0 && fx < cols && fy >= 0 && fy < rows)
            {
                _pixels[fy * cols + fx] = sparkCol;
            }
        }
    }
}
Use code with caution.

2. Optional Crackling Fuse Sound in SegmentoroidSynthAudio.cs

If you want the fuse to crackle audibly while burning, add a third AudioSource (_fuseLoopSource) using a high-pitched LFSR noise loop in SegmentoroidSynthAudio.cs:
csharp
private AudioSource _fuseLoopSource = null!;
private AudioClip _fuseCrackleClip = null!;
Use code with caution.
In Awake() / BuildAllClips(), create _fuseCrackleClip = CreateNoiseExplosion("WispFuseCrackle", 0.4f); (or a steady LFSR noise loop) and set _fuseLoopSource.loop = true;. Then in SegmentoroidSynthAudio.Update():
csharp
bool fuseBurning = board.IsFuseBurning && !board.ControlsLocked;
if (fuseBurning)
{
    if (!_fuseLoopSource.isPlaying)
    {
        _fuseLoopSource.volume = masterVolume * 0.55f;
        _fuseLoopSource.pitch = 1.65f;
        _fuseLoopSource.Play();
    }
}
else if (_fuseLoopSource.isPlaying)
{
    _fuseLoopSource.Stop();
}
Use code with caution.

How It Plays

• Start a cut with Space or Left Ctrl, then release the arrow keys mid-line: after 0.45s, a bright orange-white spark ignites where your line left the wall and races down your trail with a crackling hiss.
• Tap an arrow key to start moving again—the fuse freezes on the trail while you move, giving you one shot to slam into the opposite wall before stopping again.
Would you like to add direct keyboard letter typing for the 3-letter arcade initial entry, or pause menu / audio volume & CRT toggle controls on the HUD?

pause menu / audio volume & CRT toggle controls

To add a Pause Menu with Audio Volume and CRT Scanline toggle controls in Unity 7, toggle Time.timeScale = 0f when pressing Escape or P (guarding against Game Over or Initial Entry), expose a MasterVolume property on SegmentoroidSynthAudio, toggle the URP FullScreenPassRendererFeature.SetActive(...) directly on your Universal Renderer Data asset, and save preferences via PlayerPrefs.

1. Expose MasterVolume on SegmentoroidSynthAudio.cs

Add a public property to SegmentoroidSynthAudio so the UI Toolkit slider can adjust volume in real time (and immediately update active loops):
csharp
public float MasterVolume
{
    get => masterVolume;
    set
    {
        masterVolume = Mathf.Clamp01(value);
        if (_drawLoopSource != null && _drawLoopSource.isPlaying)
            _drawLoopSource.volume = masterVolume * 0.45f;
        if (_fuseLoopSource != null && _fuseLoopSource.isPlaying)
            _fuseLoopSource.volume = masterVolume * 0.55f;
    }
}
Use code with caution.

2. Add Pause State to SegmentoroidGameManager.cs

Add an IsPaused state and TogglePause() method to SegmentoroidGameManager so pressing Escape or P freezes simulation cleanly without interfering with Game Over or initial entry:
csharp
public bool IsPaused { get; private set; }
public event System.Action<bool>? OnPauseChanged;

private void Update()
{
    Keyboard? kb = Keyboard.current;
    if (kb == null) return;

    if (IsGameOver)
    {
        if (leaderboard != null && leaderboard.IsEnteringInitials) return;

        if (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)
            StartNewGame();
        return;
    }

    if (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame)
    {
        SetPaused(!IsPaused);
    }
}

public void SetPaused(bool paused)
{
    if (IsPaused == paused || IsGameOver) return;

    IsPaused = paused;
    Time.timeScale = paused ? 0f : 1f;
    board.ControlsLocked = paused || _transitioning;
    OnPauseChanged?.Invoke(paused);
}

private void OnDestroy()
{
    // Ensure Time.timeScale is restored when exiting Play Mode in Unity 7
    Time.timeScale = 1f;
}
Use code with caution.
(In StartNewGame(), also call SetPaused(false); and Time.timeScale = 1f;.)

3. Pause Menu Overlay in SegmentoroidHud.cs

Add references for SegmentoroidSynthAudio and your FullScreenPassRendererFeature (from your URP Renderer Data asset), build the centered Pause Menu with interactive UI Toolkit Slider and Toggle controls, and persist settings in PlayerPrefs.

A. Fields & Saved Settings Load

csharp
using UnityEngine.Rendering.Universal;

[Header("Settings Controls")]
[SerializeField] private SegmentoroidSynthAudio? synthAudio;
[SerializeField] private FullScreenPassRendererFeature? crtRendererFeature;

private const string PrefVolumeKey = "Segmentoroid_MasterVolume";
private const string PrefCrtKey = "Segmentoroid_CrtEnabled";

private VisualElement _pausePanel = null!;
private Slider _volumeSlider = null!;
private Toggle _crtToggle = null!;
Use code with caution.
Subscribe to gameManager.OnPauseChanged += HandlePauseChanged; inside OnEnable() (and unsubscribe in OnDisable()).

B. Building the Pause Overlay (inside BuildUi())

Ensure root.pickingMode = PickingMode.Position; (or leave _pausePanel.pickingMode = PickingMode.Position) so mouse clicks reach the slider and buttons when paused:
csharp
float savedVolume = PlayerPrefs.GetFloat(PrefVolumeKey, 0.35f);
bool savedCrt = PlayerPrefs.GetInt(PrefCrtKey, 1) == 1;
ApplyVolume(savedVolume);
ApplyCrtEnabled(savedCrt);

_pausePanel = new VisualElement
{
    style =
    {
        position = Position.Absolute,
        alignSelf = Align.Center,
        top = 210,
        width = 440,
        paddingTop = 24,
        paddingBottom = 24,
        paddingLeft = 28,
        paddingRight = 28,
        backgroundColor = new Color(0.04f, 0.06f, 0.11f, 0.96f),
        borderTopWidth = 2,
        borderBottomWidth = 2,
        borderLeftWidth = 2,
        borderRightWidth = 2,
        borderTopColor = new Color(0.35f, 0.65f, 0.96f, 0.9f),
        borderBottomColor = new Color(0.35f, 0.65f, 0.96f, 0.9f),
        borderLeftColor = new Color(0.35f, 0.65f, 0.96f, 0.9f),
        borderRightColor = new Color(0.35f, 0.65f, 0.96f, 0.9f),
        borderTopLeftRadius = 8,
        borderTopRightRadius = 8,
        borderBottomLeftRadius = 8,
        borderBottomRightRadius = 8,
        display = DisplayStyle.None
    }
};

Label pauseTitle = CreateHudText("PAUSED", 28, new Color(0.45f, 0.85f, 1f));
pauseTitle.style.unityTextAlign = TextAnchor.MiddleCenter;
pauseTitle.style.marginBottom = 18;
_pausePanel.Add(pauseTitle);

// 1. Audio Volume Slider
_volumeSlider = new Slider("SFX VOLUME", 0f, 1f) { value = savedVolume };
_volumeSlider.style.color = new Color(0.9f, 0.95f, 1f);
_volumeSlider.style.fontSize = 18;
_volumeSlider.style.marginBottom = 14;
_volumeSlider.RegisterValueChangedCallback(evt =>
{
    ApplyVolume(evt.newValue);
    PlayerPrefs.SetFloat(PrefVolumeKey, evt.newValue);
    PlayerPrefs.Save();
});
_pausePanel.Add(_volumeSlider);

// 2. CRT Scanlines Toggle
_crtToggle = new Toggle("CRT SCANLINES") { value = savedCrt };
_crtToggle.style.color = new Color(0.9f, 0.95f, 1f);
_crtToggle.style.fontSize = 18;
_crtToggle.style.marginBottom = 20;
_crtToggle.RegisterValueChangedCallback(evt =>
{
    ApplyCrtEnabled(evt.newValue);
    PlayerPrefs.SetInt(PrefCrtKey, evt.newValue ? 1 : 0);
    PlayerPrefs.Save();
});
_pausePanel.Add(_crtToggle);

// 3. Resume & Restart Buttons
Button resumeBtn = CreateMenuButton("RESUME  [ESC]", () => gameManager?.SetPaused(false));
resumeBtn.style.marginBottom = 10;
_pausePanel.Add(resumeBtn);

Button restartBtn = CreateMenuButton("RESTART RUN", () => gameManager?.StartNewGame());
_pausePanel.Add(restartBtn);

root.Add(_pausePanel);
Use code with caution.

C. Helper Methods in SegmentoroidHud.cs

csharp
private void HandlePauseChanged(bool isPaused)
{
    _pausePanel.style.display = isPaused ? DisplayStyle.Flex : DisplayStyle.None;
}

private void ApplyVolume(float volume)
{
    if (synthAudio != null) synthAudio.MasterVolume = volume;
}

private void ApplyCrtEnabled(bool enabled)
{
    if (crtRendererFeature != null) crtRendererFeature.SetActive(enabled);
}

private static Button CreateMenuButton(string label, System.Action onClick)
{
    Button btn = new(onClick)
    {
        text = label,
        style =
        {
            height = 40,
            fontSize = 18,
            unityFontStyleAndWeight = FontStyle.Bold,
            color = new Color(0.92f, 0.96f, 1f),
            backgroundColor = new Color(0.12f, 0.22f, 0.38f, 0.95f),
            borderTopWidth = 1,
            borderBottomWidth = 1,
            borderLeftWidth = 1,
            borderRightWidth = 1,
            borderTopColor = new Color(0.35f, 0.65f, 0.96f, 0.8f),
            borderBottomColor = new Color(0.35f, 0.65f, 0.96f, 0.8f),
            borderLeftColor = new Color(0.35f, 0.65f, 0.96f, 0.8f),
            borderRightColor = new Color(0.35f, 0.65f, 0.96f, 0.8f),
            borderTopLeftRadius = 5,
            borderTopRightRadius = 5,
            borderBottomLeftRadius = 5,
            borderBottomRightRadius = 5
        }
    };
    return btn;
}
Use code with caution.

Unity 7 Setup

1. Select HUD in the Hierarchy and assign SoundManager to Synth Audio.
2. To assign Crt Renderer Feature, click the circle picker next to Crt Renderer Feature on SegmentoroidHud (or expand your Universal Renderer Data asset in the Project window to reveal the nested FullScreenPassRendererFeature sub-asset) and drag it into the slot.
3. Press Play and hit Escape or P—the game freezes, the UI Toolkit settings panel appears, and toggling CRT Scanlines or dragging SFX Volume updates immediately and saves across sessions.
Would you like to add gamepad / controller support (via Gamepad.current in the Input System) or particle burst effects when capturing territory or losing a life?

particle burst effects

To add particle burst effects in Unity 7 (URP) without relying on external particle textures or prefab assets, procedurally configure a ParticleSystem using URP's Universal Render Pipeline/Particles/Unlit material and trigger HDR-tinted bursts (intensity > 1.0 so they trigger your URP Bloom) at exact world coordinates whenever you capture territory, split a Wisp, ignite a fuse, or lose a life.

1. Expose Capture World Center on SegmentoroidBoard.cs

Add a LastCaptureWorldPos property and PlayerWorldPos helper to SegmentoroidBoard so particle bursts spawn directly over the newly filled pocket or the player's marker:
csharp
public Vector3 PlayerWorldPos => CellToWorld(_playerCell, -0.15f);
public Vector3 LastCaptureWorldPos { get; private set; }
Use code with caution.
Inside CompleteCapture(), compute the average world position of the newly claimed cells right before firing OnTerritoryClaimed:
csharp
Vector2 sumCell = Vector2.zero;
int newlyClaimed = 0;

for (int i = 0; i < _grid.Length; i++)
{
    if (_grid[i] == Empty && _regionIds[i] == 0)
    {
        _grid[i] = Claimed;
        _fillTypes[i] = completedMode;
        sumCell += new Vector2(i % cols, i / cols);
        newlyClaimed++;
    }
}

LastCaptureWorldPos = newlyClaimed > 0
    ? CellToWorld(Vector2Int.RoundToInt(sumCell / newlyClaimed), -0.15f)
    : PlayerWorldPos;
Use code with caution.

2. WispParticleBursts.cs (Unity 7 / URP / C# 14)

Attach this to a ParticleManager GameObject and assign Board and GameManager. It creates a self-contained square-pixel ParticleSystem on Awake(), cleans up its runtime Material on OnDestroy(), and emits HDR bursts tailored to each gameplay event.
csharp
#nullable enable
using UnityEngine;

[RequireComponent(typeof(ParticleSystem))]
public sealed class WispParticleBursts : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private SegmentoroidBoard board = null!;
    [SerializeField] private SegmentoroidGameManager gameManager = null!;

    [Header("HDR Burst Colors (Triggers URP Bloom)")]
    [SerializeField] private Color fastCaptureColor = new(0.35f, 0.85f, 1.0f, 1f);
    [SerializeField] private Color slowCaptureColor = new(1.0f, 0.50f, 0.22f, 1f);
    [SerializeField] private Color splitBurstColor = new(1.0f, 0.92f, 0.25f, 1f);
    [SerializeField] private Color deathExplosionColor = new(1.0f, 0.25f, 0.30f, 1f);
    [SerializeField] private Color fuseSparkColor = new(1.0f, 0.72f, 0.20f, 1f);
    [SerializeField, Range(1f, 4f)] private float hdrIntensity = 2.4f;

    private ParticleSystem _ps = null!;
    private Material _particleMaterial = null!;

    private void Awake()
    {
        _ps = GetComponent<ParticleSystem>();
        ConfigureParticleSystem();
    }

    private void OnEnable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed += HandleTerritoryClaimed;
            board.OnSegmentoroidSplit += HandleSegmentoroidSplit;
            board.OnFuseIgnited += HandleFuseIgnited;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost += HandleLifeLost;
        }
    }

    private void OnDisable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed -= HandleTerritoryClaimed;
            board.OnSegmentoroidSplit -= HandleSegmentoroidSplit;
            board.OnFuseIgnited -= HandleFuseIgnited;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost -= HandleLifeLost;
        }
    }

    private void OnDestroy()
    {
        if (_particleMaterial != null) Destroy(_particleMaterial);
    }

    private void ConfigureParticleSystem()
    {
        // Disable automatic looping emission; we trigger bursts manually via Emit()
        var main = _ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.0f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
        main.maxParticles = 600;

        var emission = _ps.emission;
        emission.enabled = false;

        // Shrink & fade particles smoothly over their lifetime
        var sizeOverLifetime = _ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        // Slight drag so bursts expand crisply and settle like arcade sparks
        var limitVelocity = _ps.limitVelocityOverLifetime;
        limitVelocity.enabled = true;
        limitVelocity.dampen = 0.08f;

        // Assign URP-native unlit particle shader (renders crisp retro square sparks without a sprite texture)
        var renderer = GetComponent<ParticleSystemRenderer>();
        Shader? shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");

        _particleMaterial = new Material(shader) { name = "WispParticleMat" };
        renderer.sharedMaterial = _particleMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
    }

    private void HandleTerritoryClaimed(int cellsClaimed, SegmentoroidBoard.DrawMode mode, int pointsAwarded)
    {
        if (cellsClaimed <= 0 || board == null) return;

        Color baseCol = mode == SegmentoroidBoard.DrawMode.Slow ? slowCaptureColor : fastCaptureColor;
        int count = Mathf.Clamp(16 + cellsClaimed / 25, 16, 90);
        float speedScale = mode == SegmentoroidBoard.DrawMode.Slow ? 1.25f : 1.0f;

        EmitRadialBurst(board.LastCaptureWorldPos, baseCol, count, speedScale);
    }

    private void HandleSegmentoroidSplit(int roomCount)
    {
        if (board == null) return;
        EmitRadialBurst(board.PlayerWorldPos, splitBurstColor, count: 75, speedMultiplier: 1.4f);
    }

    private void HandleFuseIgnited()
    {
        if (board == null) return;
        EmitRadialBurst(board.PlayerWorldPos, fuseSparkColor, count: 22, speedMultiplier: 0.75f);
    }

    private void HandleLifeLost(int remainingLives)
    {
        if (board == null) return;
        EmitRadialBurst(board.PlayerWorldPos, deathExplosionColor, count: 110, speedMultiplier: 1.65f);
    }

    public void EmitRadialBurst(Vector3 worldPos, Color baseColor, int count, float speedMultiplier = 1f)
    {
        Color hdrColor = baseColor * hdrIntensity;
        hdrColor.a = 1f;

        for (int i = 0; i < count; i++)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float speed = Random.Range(2.0f, 7.5f) * speedMultiplier;
            Vector3 velocity = new(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed, 0f);

            ParticleSystem.EmitParams emitParams = new()
            {
                position = worldPos,
                velocity = velocity,
                startColor = hdrColor,
                startSize = Random.Range(0.06f, 0.15f),
                startLifetime = Random.Range(0.35f, 0.75f),
                rotation = Random.Range(0f, 360f)
            };

            _ps.Emit(emitParams, 1);
        }
    }
}
Use code with caution.

Unity 7 Scene Setup

1. Create an empty GameObject named ParticleManager (GameObject > Create Empty) and attach WispParticleBursts.cs (Unity automatically adds the required ParticleSystem).
2. Drag Board and GameManager into the Inspector slots on WispParticleBursts.
3. Press Play:
	• Territory Captures erupt with glowing cyan sparks (Fast Draw) or fiery orange-gold sparks (Slow Draw) scaled to the size of the captured pocket.
	• Splitting Wisp fires a wide golden celebratory burst.
	• Taking a Hit triggers a dense red-orange pixel shrapnel explosion at your marker's position.
Would you like to add gamepad / controller support (via Gamepad.current in the Input System) or screen shake + hit-stop impact frames synced with the death and Wisp-split bursts?

screen shake + hit-stop impact frames

To add screen shake and hit-stop impact frames in Unity 7, attach a single WispCameraJuice.cs script to your Main Camera.
It uses Time.unscaledDeltaTime so camera trauma decays smoothly even while Time.timeScale is temporarily dropped to 0f during a hit-stop freeze—and safely restores Time.timeScale without fighting your SegmentoroidGameManager Pause Menu.

WispCameraJuice.cs (Unity 7 / C# 14)

csharp
#nullable enable
using System.Collections;
using UnityEngine;

public sealed class WispCameraJuice : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private SegmentoroidBoard board = null!;
    [SerializeField] private SegmentoroidGameManager gameManager = null!;

    [Header("Shake Tuning")]
    [SerializeField] private float maxShakeOffset = 0.42f;
    [SerializeField] private float maxShakeRollDegrees = 1.6f;
    [SerializeField] private float traumaDecayPerSecond = 2.4f;
    [SerializeField] private float shakeFrequency = 32f;

    [Header("Hit-Stop Durations (Realtime Seconds)")]
    [SerializeField] private float deathHitStopDuration = 0.09f;
    [SerializeField] private float splitHitStopDuration = 0.06f;

    private Vector3 _baseLocalPosition;
    private Quaternion _baseLocalRotation;
    private float _trauma; // Clamped 0..1; actual shake scales quadratically (_trauma * _trauma)
    private Coroutine? _hitStopRoutine;

    private void Awake()
    {
        _baseLocalPosition = transform.localPosition;
        _baseLocalRotation = transform.localRotation;
    }

    private void OnEnable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed += HandleTerritoryClaimed;
            board.OnSegmentoroidSplit += HandleSegmentoroidSplit;
            board.OnFuseIgnited += HandleFuseIgnited;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost += HandleLifeLost;
            gameManager.OnGameRestarted += ResetCameraTransform;
        }
    }

    private void OnDisable()
    {
        if (board != null)
        {
            board.OnTerritoryClaimed -= HandleTerritoryClaimed;
            board.OnSegmentoroidSplit -= HandleSegmentoroidSplit;
            board.OnFuseIgnited -= HandleFuseIgnited;
        }
        if (gameManager != null)
        {
            gameManager.OnLifeLost -= HandleLifeLost;
            gameManager.OnGameRestarted -= ResetCameraTransform;
        }

        // Guarantee Time.timeScale is never left frozen if disabled mid-hitstop
        if (_hitStopRoutine != null)
        {
            StopCoroutine(_hitStopRoutine);
            _hitStopRoutine = null;
            if (gameManager == null || !gameManager.IsPaused)
                Time.timeScale = 1f;
        }
    }

    private void LateUpdate()
    {
        if (_trauma <= 0f) return;

        float dt = Time.unscaledDeltaTime;
        float shake = _trauma * _trauma; // Quadratic falloff feels snappier than linear
        float t = Time.unscaledTime * shakeFrequency;

        // Deterministic Perlin noise offsets on distinct seed rows
        float offsetX = (Mathf.PerlinNoise(t, 1.37f) * 2f - 1f) * maxShakeOffset * shake;
        float offsetY = (Mathf.PerlinNoise(4.91f, t) * 2f - 1f) * maxShakeOffset * shake;
        float roll = (Mathf.PerlinNoise(t, 8.23f) * 2f - 1f) * maxShakeRollDegrees * shake;

        transform.localPosition = _baseLocalPosition + new Vector3(offsetX, offsetY, 0f);
        transform.localRotation = _baseLocalRotation * Quaternion.Euler(0f, 0f, roll);

        _trauma = Mathf.Max(0f, _trauma - traumaDecayPerSecond * dt);
        if (_trauma <= 0f)
        {
            ResetCameraTransform();
        }
    }

    public void AddTrauma(float amount)
    {
        _trauma = Mathf.Clamp01(_trauma + amount);
    }

    public void TriggerHitStop(float durationSeconds)
    {
        if (durationSeconds <= 0f) return;
        if (gameManager != null && gameManager.IsPaused) return;

        if (_hitStopRoutine != null) StopCoroutine(_hitStopRoutine);
        _hitStopRoutine = StartCoroutine(HitStopCoroutine(durationSeconds));
    }

    private IEnumerator HitStopCoroutine(float durationSeconds)
    {
        Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(durationSeconds);

        // Only restore timeScale if the player didn't open the Pause Menu during the freeze frame
        if (gameManager == null || !gameManager.IsPaused)
        {
            Time.timeScale = 1f;
        }
        _hitStopRoutine = null;
    }

    private void HandleTerritoryClaimed(int cellsClaimed, SegmentoroidBoard.DrawMode mode, int pointsAwarded)
    {
        if (cellsClaimed <= 0) return;

        // Subtle tactile thump scaled to capture size, slightly punchier on Slow Draw
        float sizeFactor = Mathf.Clamp01(cellsClaimed / 2500f);
        float baseTrauma = mode == SegmentoroidBoard.DrawMode.Slow ? 0.28f : 0.16f;
        AddTrauma(baseTrauma + sizeFactor * 0.25f);
    }

    private void HandleSegmentoroidSplit(int roomCount)
    {
        AddTrauma(0.65f);
        TriggerHitStop(splitHitStopDuration);
    }

    private void HandleFuseIgnited()
    {
        AddTrauma(0.22f);
    }

    private void HandleLifeLost(int remainingLives)
    {
        AddTrauma(0.95f);
        TriggerHitStop(deathHitStopDuration);
    }

    private void ResetCameraTransform()
    {
        _trauma = 0f;
        transform.localPosition = _baseLocalPosition;
        transform.localRotation = _baseLocalRotation;
    }
}
Use code with caution.

Unity 7 Setup

1. Select your Main Camera in the Hierarchy and attach WispCameraJuice.cs.
2. Drag Board and GameManager into its two Inspector slots.
3. Press Play:
	• Territory Captures give a crisp micro-thump scaled to the size of the enclosed area.
	• Wisp Splits trigger a 60ms impact freeze and a sharp mid-intensity rumble.
	• Player Deaths trigger a 90ms hit-stop frame paired with a heavy shake right as your explosion burst fires.
Would you like to add gamepad / controller support (via Gamepad.current in the Input System) or direct keyboard letter typing for the 3-letter arcade initial entry?

now export this as a .md

Something went wrong and an AI response wasn't generated.