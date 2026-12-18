using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>
/// Draws a <see cref="GameMap"/> in 3D: hex prisms for terrain, cones for trees and mountains,
/// a fog-of-war texture, and translucent overlays for highlighting tiles.
/// It only reads the map; the rules never depend on anything here.
/// </summary>
public partial class MapView : Node3D
{
    public const float HexSize = 1f;
    public const float HeightStep = 0.15f;
    private const float BorderSkirt = -0.4f;

    // Fog texel values: 0 = never seen, 0.5 = seen before, 1 = in sight now.
    private const float FogUnexplored = 0f;
    private const float FogExplored = 0.5f;
    private const float FogVisible = 1f;

    private const string FogShaderCode = @"
shader_type spatial;
render_mode cull_disabled;

uniform sampler2D fog_tex : filter_nearest, repeat_disable;
uniform bool per_instance = false;
uniform vec4 tint : source_color = vec4(1.0);
uniform float explored_brightness = 0.45;

varying flat float fog;

void vertex() {
    vec2 uv = per_instance ? INSTANCE_CUSTOM.xy : UV2;
    fog = textureLod(fog_tex, uv, 0.0).r;
    // Decorations on tiles we've never seen collapse to nothing.
    if (per_instance && fog < 0.25) {
        VERTEX = vec3(0.0);
    }
}

void fragment() {
    // Vertex colors are authored as ordinary sRGB colors; lighting wants them linear.
    vec3 base = per_instance ? tint.rgb : pow(COLOR.rgb, vec3(2.2));
    if (fog < 0.25) {
        ALBEDO = vec3(0.012, 0.016, 0.024);
        ROUGHNESS = 1.0;
    } else if (fog < 0.75) {
        float grey = dot(base, vec3(0.299, 0.587, 0.114));
        ALBEDO = mix(vec3(grey), base, 0.45) * explored_brightness;
        ROUGHNESS = 1.0;
    } else {
        ALBEDO = base;
        ROUGHNESS = 0.9;
    }
}
";

    private GameState _state = null!;
    private Image _fogImage = null!;
    private ImageTexture _fogTexture = null!;
    private Shader _shader = null!;

    private MeshInstance3D _reachOverlay = null!;
    private MeshInstance3D _pathOverlay = null!;
    private MeshInstance3D _hoverOverlay = null!;

    public static float TopY(Tile tile) => tile.Height * HeightStep;

    public static Vector3 WorldPos(HexCoord h, float y = 0f)
    {
        var (x, z) = HexLayout.ToWorld(h, HexSize);
        return new Vector3((float)x, y, (float)z);
    }

    /// <summary>World-space rectangle covering the map, as (min, max) in (x, z).</summary>
    public (Vector2 Min, Vector2 Max) Bounds()
    {
        var map = _state.Map;
        var a = WorldPos(HexCoord.FromOffset(0, 0));
        var b = WorldPos(HexCoord.FromOffset(map.Width - 1, map.Height - 1));
        return (new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
    }

    public void Build(GameState state)
    {
        _state = state;
        var map = state.Map;

        _fogImage = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.L8);
        _fogImage.Fill(new Color(FogUnexplored, FogUnexplored, FogUnexplored));
        _fogTexture = ImageTexture.CreateFromImage(_fogImage);
        _shader = new Shader { Code = FogShaderCode };

        AddChild(new MeshInstance3D { Mesh = BuildTerrainMesh(map), MaterialOverride = NewFogMaterial(perInstance: false) });
        BuildDecorations(map);

        _reachOverlay = NewOverlay(new Color(0.35f, 0.85f, 1f, 0.28f));
        _pathOverlay = NewOverlay(new Color(1f, 0.85f, 0.2f, 0.55f));
        _hoverOverlay = NewOverlay(new Color(1f, 1f, 1f, 0.22f));
    }

    private ShaderMaterial NewFogMaterial(bool perInstance, Color? tint = null)
    {
        var mat = new ShaderMaterial { Shader = _shader };
        mat.SetShaderParameter("fog_tex", _fogTexture);
        mat.SetShaderParameter("per_instance", perInstance);
        if (tint is { } c) mat.SetShaderParameter("tint", c);
        return mat;
    }

    // ---- Terrain -----------------------------------------------------------

    private static Vector2 FogUv(GameMap map, HexCoord h)
    {
        var (col, row) = h.ToOffset();
        return new Vector2((col + 0.5f) / map.Width, (row + 0.5f) / map.Height);
    }

    private static Vector3 Corner(HexCoord h, int i, float y, float scale = 1f)
    {
        var (cx, cz) = HexLayout.ToWorld(h, HexSize);
        var (dx, dz) = HexLayout.Corner(i, HexSize * scale);
        return new Vector3((float)(cx + dx), y, (float)(cz + dz));
    }

    /// <summary>Neighbor direction (see <see cref="HexCoord.Directions"/>) across the edge between corners i and i+1.</summary>
    private static int DirectionForEdge(int i) => (6 - i) % 6;

    private static void Vertex(SurfaceTool st, Vector3 p, Vector3 normal, Color color, Vector2 uv2)
    {
        st.SetColor(color);
        st.SetNormal(normal);
        st.SetUV2(uv2);
        st.AddVertex(p);
    }

    private static ArrayMesh BuildTerrainMesh(GameMap map)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        for (int i = 0; i < map.TileCount; i++)
        {
            var h = map.CoordOf(i);
            var tile = map.GetByIndex(i);
            var uv2 = FogUv(map, h);
            float top = TopY(tile);

            // A little per-tile variation so large flat areas don't look dead.
            float variation = ((i * 2654435761u) >> 20 & 0xFF) / 255f * 0.07f - 0.035f;
            var baseColor = Palette.TerrainColor(tile.Terrain);
            baseColor = new Color(baseColor.R + variation, baseColor.G + variation, baseColor.B + variation);
            var centerColor = baseColor * 1.06f;
            var edgeColor = baseColor * 0.90f;
            var wallColor = baseColor * 0.62f;
            centerColor.A = edgeColor.A = wallColor.A = 1f;

            var center = new Vector3(WorldPos(h).X, top, WorldPos(h).Z);

            // Top face: a fan of six triangles, darker toward the rim so each hex reads on its own.
            for (int c = 0; c < 6; c++)
            {
                var a = Corner(h, c, top);
                var b = Corner(h, (c + 1) % 6, top);
                Vertex(st, center, Vector3.Up, centerColor, uv2);
                Vertex(st, a, Vector3.Up, edgeColor, uv2);
                Vertex(st, b, Vector3.Up, edgeColor, uv2);
            }

            // Side walls wherever the neighbor is lower (or the map ends).
            for (int e = 0; e < 6; e++)
            {
                var n = h.Neighbor(DirectionForEdge(e));
                float low = map.Contains(n) ? TopY(map[n]) : BorderSkirt;
                if (low >= top) continue;

                float angle = Mathf.DegToRad(60f * e);
                var normal = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                var topA = Corner(h, e, top);
                var topB = Corner(h, (e + 1) % 6, top);
                var botA = Corner(h, e, low);
                var botB = Corner(h, (e + 1) % 6, low);

                Vertex(st, topB, normal, wallColor, uv2);
                Vertex(st, topA, normal, wallColor, uv2);
                Vertex(st, botA, normal, wallColor, uv2);

                Vertex(st, topB, normal, wallColor, uv2);
                Vertex(st, botA, normal, wallColor, uv2);
                Vertex(st, botB, normal, wallColor, uv2);
            }
        }

        return st.Commit();
    }

    // ---- Trees and mountains -----------------------------------------------

    private void BuildDecorations(GameMap map)
    {
        var trees = new List<(Transform3D Xform, Vector2 Uv)>();
        var peaks = new List<(Transform3D Xform, Vector2 Uv)>();

        const float treeHeight = 0.46f;
        const float peakHeight = 1.15f;

        for (int i = 0; i < map.TileCount; i++)
        {
            var h = map.CoordOf(i);
            var tile = map.GetByIndex(i);
            var uv = FogUv(map, h);
            var origin = WorldPos(h, TopY(tile));

            if (tile.Terrain == Terrain.Forest)
            {
                var offsets = new[] { new Vector2(-0.30f, 0.12f), new Vector2(0.28f, 0.18f), new Vector2(0.02f, -0.30f) };
                for (int t = 0; t < offsets.Length; t++)
                {
                    float scale = 0.85f + ((i * 31 + t * 17) % 5) * 0.08f;
                    var pos = origin + new Vector3(offsets[t].X, treeHeight * scale / 2f, offsets[t].Y);
                    trees.Add((new Transform3D(Basis.FromScale(Vector3.One * scale), pos), uv));
                }
            }
            else if (tile.Terrain == Terrain.Mountains)
            {
                float big = 1f + (i % 3) * 0.12f;
                peaks.Add((new Transform3D(Basis.FromScale(Vector3.One * big), origin + new Vector3(0, peakHeight * big / 2f, 0)), uv));
                var small = 0.55f;
                peaks.Add((new Transform3D(Basis.FromScale(Vector3.One * small), origin + new Vector3(0.38f, peakHeight * small / 2f, 0.2f)), uv));
            }
        }

        AddDecorationSet(trees, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.17f, Height = treeHeight, RadialSegments = 6, Rings = 1 },
            new Color(0.09f, 0.33f, 0.12f));
        AddDecorationSet(peaks, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.52f, Height = peakHeight, RadialSegments = 6, Rings = 1 },
            new Color(0.40f, 0.38f, 0.37f));
    }

    private void AddDecorationSet(List<(Transform3D Xform, Vector2 Uv)> items, Mesh mesh, Color tint)
    {
        if (items.Count == 0) return;

        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = mesh,
            InstanceCount = items.Count,
        };
        for (int i = 0; i < items.Count; i++)
        {
            mm.SetInstanceTransform(i, items[i].Xform);
            mm.SetInstanceCustomData(i, new Color(items[i].Uv.X, items[i].Uv.Y, 0, 0));
        }

        AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = NewFogMaterial(perInstance: true, tint) });
    }

    // ---- Fog of war --------------------------------------------------------

    public void UpdateFog(PlayerVisibility vis)
    {
        var map = _state.Map;
        for (int i = 0; i < map.TileCount; i++)
        {
            float v = vis.IsVisible(i) ? FogVisible : vis.IsExplored(i) ? FogExplored : FogUnexplored;
            _fogImage.SetPixel(i % map.Width, i / map.Width, new Color(v, v, v));
        }
        _fogTexture.Update(_fogImage);
    }

    // ---- Highlights --------------------------------------------------------

    private MeshInstance3D NewOverlay(Color color)
    {
        var overlay = new MeshInstance3D
        {
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                AlbedoColor = color,
            },
        };
        AddChild(overlay);
        return overlay;
    }

    private void FillOverlay(MeshInstance3D overlay, IEnumerable<HexCoord> tiles, float lift)
    {
        var list = tiles.Where(_state.Map.Contains).ToList();
        if (list.Count == 0)
        {
            overlay.Mesh = null;
            return;
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var h in list)
        {
            float y = TopY(_state.Map[h]) + lift;
            var center = WorldPos(h, y);
            for (int c = 0; c < 6; c++)
            {
                st.AddVertex(center);
                st.AddVertex(Corner(h, c, y, 0.92f));
                st.AddVertex(Corner(h, (c + 1) % 6, y, 0.92f));
            }
        }
        overlay.Mesh = st.Commit();
    }

    public void ShowReachable(IEnumerable<HexCoord> tiles) => FillOverlay(_reachOverlay, tiles, 0.03f);
    public void ShowPath(IEnumerable<HexCoord> tiles) => FillOverlay(_pathOverlay, tiles, 0.05f);
    public void ShowHover(HexCoord? tile) => FillOverlay(_hoverOverlay, tile is { } t ? new[] { t } : Array.Empty<HexCoord>(), 0.07f);

    public void ClearSelectionOverlays()
    {
        _reachOverlay.Mesh = null;
        _pathOverlay.Mesh = null;
    }
}
