using System;
using System.Collections.Generic;
using System.Globalization;
using Gi;
using UnityEngine;
using Grid = Gi.Grid;

namespace GiDemo
{

public sealed partial class GiEcosystemDemo : MonoBehaviour
{
    public const float WorldUnits = 256f;
    public const int CellCount = 256;
    public const int SheepCount = 120;
    public const int WolfCount = 8;
    public const int FoodClusterCount = 6;

    private static GiEcosystemDemo _owner;
    private readonly List<GameObject> _objects = new();
    private readonly List<Material> _materials = new();
    internal static int WorldId = -1;
    internal static byte GridOne;
    internal static byte GridHalf;
    internal static byte Food;
    internal static byte Threat;
    internal static byte Herd;
    internal static byte Calm;
    internal static long Queries;

    private readonly System.Random _rng = new(42);
    private GiSheep[] _sheep = Array.Empty<GiSheep>();
    private GiWolf[] _wolves = Array.Empty<GiWolf>();
    private readonly GiMinimap _minimap = new();
    private Camera _camera;
    private Plane _ground = new(Vector3.up, Vector3.zero);
    private World.SourceId _fearSource;
    private Vector2 _lastPaint;
    private Vector2 _guiMouse;
    private bool _mouseValid;
    private bool _leftDown;
    private bool _rightDown;
    private int _eaten;
    private double _frameMs;
    private int _frames;
    private int _fps;
    private float _statClock;
    private long _gcMark;
    private long _gcPerSecond;
    private long _queriesPerSecond;
    private long _queriesAtStat;
    private string _conservation = "";
    private string _calmest = "";
    private float _recordClock;
    private int _snapSlot;
    private readonly Vector2[] _sheepSnaps = new Vector2[6 * SheepCount];
    private readonly Vector2[] _wolfSnaps = new Vector2[6 * WolfCount];

    private void Awake()
    {
        if (_owner != null) _owner.Release();
        _owner = this;
        WorldId = -1;
        try
        {
            Gi.Entities.GiHostMemory.InstallBeforeGiIsTouched();
            var id = World.New();
            WorldId = id;
            GridOne = Grid.New(id, 8, 0f, 0f, WorldUnits);
            GridHalf = Grid.New(id, 7, 0f, 0f, WorldUnits);
            Food = Layer.New(id);
            Threat = Layer.New(id);
            Herd = Layer.New(id);
            GiDemoStamps.Create(id);
            Calm = Layer.Sum(id, Food, 1, Threat, -2);

            _gcMark = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            BuildScene();
            SpawnFood();
            SpawnAgents();
        }
        catch
        {
            Release();
            throw;
        }
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(_owner, this)) Release();
    }

    private void Release()
    {
        _owner = null;
        if (WorldId >= 0) World.Free((byte)WorldId);
        WorldId = -1;
        GridOne = GridHalf = Food = Threat = Herd = Calm = 0;
        GiDemoStamps.FoodCrumb = GiDemoStamps.WolfAura = GiDemoStamps.FearBrush = GiDemoStamps.HerdPing = 0;
        Queries = CrowdedSheep = 0;
        foreach (var item in _objects)
        {
            if (item == null) continue;
            item.SetActive(false);
            Destroy(item);
        }
        _objects.Clear();
        foreach (var material in _materials) Destroy(material);
        _materials.Clear();
        _minimap.Release();
    }

    private GameObject Own(GameObject item)
    {
        _objects.Add(item);
        if (item.scene != gameObject.scene)
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(item, gameObject.scene);
        return item;
    }

    internal static short Q(byte world, byte grid, byte layer, int x, int y)
    {
        Queries++;
        return World.Query(world, grid, layer, x, y);
    }

    internal static short Sense(byte layer, Vector2 p)
    {
        Queries++;
        World.TrySense((byte)WorldId, layer, p.x, p.y, out var value);
        return value;
    }

    internal static Vector2 Gradient(byte layer, Vector2 p, World.SourceId exclude)
    {
        Queries++;
        World.TrySenseGradient((byte)WorldId, layer, p.x, p.y, exclude, out var gx, out var gy);
        return new Vector2(gx, gy);
    }

    internal static long Crowd(Vector2 p, World.SourceId self)
    {
        Queries++;
        World.TrySenseArea((byte)WorldId, Herd, p.x, p.y, CrowdReach, self, out var crowd);
        return crowd;
    }

    internal const float CrowdReach = 4f;
    internal const long Crowded = 4000;
    internal static int CrowdedSheep;

    internal static Vector2 ClampWorld(Vector2 p) =>
        new(Mathf.Clamp(p.x, 3f, WorldUnits - 3f), Mathf.Clamp(p.y, 3f, WorldUnits - 3f));

    private void BuildScene()
    {
        var main = Camera.main;
        if (main == null)
        {
            var camGo = Own(new GameObject("DemoCamera"));
            camGo.tag = "MainCamera";
            main = camGo.AddComponent<Camera>();
            main.transform.position = new Vector3(128f, 165f, 215f);
            main.transform.LookAt(new Vector3(128f, 0f, 96f));
        }
        _camera = main;

        var lightGo = Own(new GameObject("DemoLight"));
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.15f;
        lightGo.transform.rotation = Quaternion.Euler(52f, 32f, 0f);

        var groundGo = Own(GameObject.CreatePrimitive(PrimitiveType.Plane));
        groundGo.name = "Ground";
        groundGo.transform.position = new Vector3(128f, 0f, 128f);
        groundGo.transform.localScale = new Vector3(26f, 1f, 26f);
        Paint(groundGo, new Color32(36, 44, 34, 255));
    }

    private void SpawnFood()
    {
        for (var c = 0; c < FoodClusterCount; c++)
        {
            var cx = 34f + (float)(_rng.NextDouble() * 188);
            var cy = 34f + (float)(_rng.NextDouble() * 188);
            for (var i = 0; i < 12; i++)
                Place(GiDemoStamps.FoodCrumb, Food, cx + (float)(_rng.NextDouble() * 18 - 9),
                    cy + (float)(_rng.NextDouble() * 18 - 9), 5);

            var marker = Own(GameObject.CreatePrimitive(PrimitiveType.Cylinder));
            marker.name = "FoodCluster";
            marker.transform.position = new Vector3(cx, 0.12f, cy);
            marker.transform.localScale = new Vector3(16f, 0.08f, 16f);
            Paint(marker, new Color32(28, 84, 40, 255));
        }
    }

    private void SpawnAgents()
    {
        _sheep = new GiSheep[SheepCount];
        for (var i = 0; i < SheepCount; i++)
        {
            var body = Own(GameObject.CreatePrimitive(PrimitiveType.Sphere));
            body.name = "Sheep";
            body.transform.localScale = new Vector3(0.9f, 0.7f, 0.9f);
            Paint(body, new Color32(228, 226, 214, 255));
            var pos = new Vector2(12f + (float)_rng.NextDouble() * 232f, 12f + (float)_rng.NextDouble() * 232f);
            _sheep[i] = new GiSheep
            {
                Body = body.transform,
                Pos = pos,
                Phase = (float)_rng.NextDouble() * 10f,
                Source = World.Place((byte)WorldId, Herd, pos.x, pos.y, GiDemoStamps.HerdPing, 5)
            };
        }

        _wolves = new GiWolf[WolfCount];
        for (var i = 0; i < WolfCount; i++)
        {
            var body = Own(GameObject.CreatePrimitive(PrimitiveType.Capsule));
            body.name = "Wolf";
            body.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
            Paint(body, new Color32(168, 42, 42, 255));
            var pos = new Vector2(24f + (float)_rng.NextDouble() * 208f, 24f + (float)_rng.NextDouble() * 208f);
            _wolves[i] = new GiWolf
            {
                Body = body.transform,
                Pos = pos,
                Source = World.Place((byte)WorldId, Threat, pos.x, pos.y, GiDemoStamps.WolfAura, 7)
            };
        }
    }

    private void Place(byte stamp, byte layer, float x, float y, sbyte gain) =>
        World.Place((byte)WorldId, layer, x, y, stamp, gain);

    private void Paint(GameObject go, Color32 color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var material = new Material(shader);
        _materials.Add(material);
        material.color = color;
        go.GetComponent<Renderer>().sharedMaterial = material;
    }

    private void Update()
    {
        if (_owner != this) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = Time.time;

        if (Input.GetKeyDown(KeyCode.R)) Rewind();

        UpdateWolves();
        UpdateCursor();
        World.Process((byte)WorldId);

        _recordClock += Time.unscaledDeltaTime;
        if (_recordClock >= 5f)
        {
            _recordClock = 0f;
            World.Record((byte)WorldId);
        }

        CrowdedSheep = 0;
        for (var i = 0; i < _sheep.Length; i++) _sheep[i].Update(t);
        for (var i = 0; i < _wolves.Length; i++) _wolves[i].Sync();

        _frameMs = _frameMs * 0.9 + sw.Elapsed.TotalMilliseconds * 0.1;
        _frames++;

        _statClock += Time.unscaledDeltaTime;
        if (_statClock >= 1f)
        {
            _fps = _frames;
            _frames = 0;
            _statClock = 0f;
            _snapSlot = (_snapSlot + 1) % 6;
            for (var i = 0; i < _sheep.Length; i++) _sheepSnaps[_snapSlot * SheepCount + i] = _sheep[i].Pos;
            for (var i = 0; i < _wolves.Length; i++) _wolfSnaps[_snapSlot * WolfCount + i] = _wolves[i].Pos;
            var gc = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            _gcPerSecond = gc - _gcMark;
            _gcMark = gc;
            _queriesPerSecond = Queries - _queriesAtStat;
            _queriesAtStat = Queries;
            RefreshConservation();
        }
    }

    private void Rewind()
    {
        World.Rewind((byte)WorldId);
        World.Process((byte)WorldId);

        var slot = (_snapSlot + 1) % 6;
        for (var i = 0; i < _sheep.Length; i++)
        {
            _sheep[i].Pos = _sheepSnaps[slot * SheepCount + i];
            _sheep[i].Vel = Vector2.zero;
            if (_sheep[i].Pos.sqrMagnitude < 0.01f) _sheep[i].Respawn(_rng);
        }

        for (var i = 0; i < _wolves.Length; i++)
        {
            _wolves[i].Pos = _wolfSnaps[slot * WolfCount + i];
            _wolves[i].Vel = Vector2.zero;
            _wolves[i].Hunting = false;
            _wolves[i].RetryClock = 0f;
            if (_wolves[i].Pos.sqrMagnitude < 0.01f) _wolves[i].Pos = new Vector2(24f + (float)_rng.NextDouble() * 208f, 24f + (float)_rng.NextDouble() * 208f);
        }

        if (_fearSource != default)
        {
            World.Remove((byte)WorldId, _fearSource);
            _fearSource = default;
        }
    }

    private void UpdateWolves()
    {
        var dt = Time.deltaTime;
        for (var i = 0; i < _wolves.Length; i++)
        {
            var w = _wolves[i];
            w.RetryClock -= dt;
            if (w.RetryClock <= 0f)
            {
                w.RetryClock = 0.25f;
                Queries++;
                World.TrySenseNearest((byte)WorldId, Herd, w.Pos.x, w.Pos.y, 48f, 8, out var peak, out var hx, out var hy);
                w.Hunting = peak >= 8;
                if (w.Hunting) w.Hunt = new Vector2(hx, hy);
            }

            if (w.Hunting)
            {
                var to = w.Hunt - w.Pos;
                var dist = to.magnitude;
                if (dist > 1.1f)
                {
                    w.Vel = to / dist * 3.6f;
                }
                else
                {
                    var nearest = -1;
                    var bestSq = 16f;
                    for (var s = 0; s < _sheep.Length; s++)
                    {
                        var sq = (_sheep[s].Pos - w.Pos).sqrMagnitude;
                        if (sq < bestSq)
                        {
                            bestSq = sq;
                            nearest = s;
                        }
                    }

                    if (nearest >= 0)
                    {
                        _eaten++;
                        _sheep[nearest].Respawn(_rng);
                    }

                    w.Hunting = false;
                    w.Vel *= 0.4f;
                }
            }
            else
            {
                w.Vel *= 0.94f;
            }

            w.Pos = ClampWorld(w.Pos + w.Vel * dt);
            World.Move((byte)WorldId, w.Source, w.Pos.x, w.Pos.y);
            if (w.Vel.sqrMagnitude > 0.04f) w.Facing = Mathf.Atan2(w.Vel.y, w.Vel.x);
            World.Turn((byte)WorldId, w.Source, w.Facing);

            var gain = (sbyte)(w.Hunting ? 12 : 7);
            if (gain != w.Gain)
            {
                World.SetGain((byte)WorldId, w.Source, gain);
                w.Gain = gain;
            }
        }
    }

    private void UpdateCursor()
    {
        if (!_mouseValid || _camera == null) return;

        var ray = _camera.ScreenPointToRay(new Vector3(_guiMouse.x, Screen.height - _guiMouse.y, 0f));
        if (!_ground.Raycast(ray, out var enter)) return;
        var hit = ray.origin + ray.direction * enter;
        var x = Mathf.Clamp(hit.x, 2f, WorldUnits - 2f);
        var y = Mathf.Clamp(hit.z, 2f, WorldUnits - 2f);

        if (_leftDown)
        {
            if (_fearSource == default)
                _fearSource = World.Place((byte)WorldId, Threat, x, y, GiDemoStamps.FearBrush, 11);
            else
                World.Move((byte)WorldId, _fearSource, x, y);
        }
        else if (_fearSource != default)
        {
            World.Remove((byte)WorldId, _fearSource);
            _fearSource = default;
        }

        if (_rightDown)
        {
            var p = new Vector2(x, y);
            if ((p - _lastPaint).sqrMagnitude > 9f)
            {
                var painted = World.Place((byte)WorldId, Food, x, y, GiDemoStamps.FoodCrumb, 4);
                World.Fade((byte)WorldId, painted, 0, 600);
                World.Expire((byte)WorldId, painted, 600);
                _lastPaint = p;
            }
        }
    }

    private void RefreshConservation()
    {
        var full = World.Query((byte)WorldId, GridOne, Food, 0, 0, CellCount, CellCount);
        var half = World.Query((byte)WorldId, GridHalf, Food, 0, 0, CellCount >> 1, CellCount >> 1);
        _conservation = full == 4 * half
            ? "food 1x " + full.ToString(CultureInfo.InvariantCulture) + " == 4 x half " + half.ToString(CultureInfo.InvariantCulture)
            : "food 1x " + full.ToString(CultureInfo.InvariantCulture) + " != 4 x half " + half.ToString(CultureInfo.InvariantCulture);
        var calm = World.QueryMax((byte)WorldId, GridOne, Calm, out var cx, out var cy);
        _calmest = "calmest cell (" + cx.ToString(CultureInfo.InvariantCulture) + "," + cy.ToString(CultureInfo.InvariantCulture)
            + ") reads " + calm.ToString(CultureInfo.InvariantCulture) + " — comfort = food − 2 × threat (derived, maintained by Process)";
    }

    private void OnGUI()
    {
        if (_owner != this) return;
        var e = Event.current;
        if (e != null && (e.type == EventType.MouseDown || e.type == EventType.MouseUp))
        {
            _guiMouse = e.mousePosition;
            _mouseValid = true;
            if (e.button == 0) _leftDown = e.type == EventType.MouseDown;
            if (e.button == 1) _rightDown = e.type == EventType.MouseDown;
        }
        else if (e != null && (e.type == EventType.Repaint || e.type == EventType.MouseMove))
        {
            _guiMouse = e.mousePosition;
            _mouseValid = true;
        }

        _minimap.Draw();

        var stats = "fps " + _fps.ToString(CultureInfo.InvariantCulture)
            + "   sim+queries " + _frameMs.ToString("F2", CultureInfo.InvariantCulture) + " ms"
            + "   field queries/s " + _queriesPerSecond.ToString("N0", CultureInfo.InvariantCulture)
            + "\nwolves " + WolfCount + "   sheep " + SheepCount + "   eaten " + _eaten.ToString(CultureInfo.InvariantCulture)
            + "   crowded sheep " + CrowdedSheep.ToString(CultureInfo.InvariantCulture) + " (herd sensed excluding self)"
            + "\nmanaged heap delta/s " + _gcPerSecond.ToString("N0", CultureInfo.InvariantCulture) + " B"
            + "\n" + _conservation
            + "\n" + _calmest
            + "\nhold LMB: fear brush chases the cursor   hold RMB: paint fading food   R: rewind to checkpoint";
        GUI.Label(new Rect(14f, 14f, 940f, 160f), stats);
    }
}
}
