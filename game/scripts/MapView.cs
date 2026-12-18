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
            var baseColor = Palette.TileColor(tile);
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

    // ---- Trees, mountains and other props ----------------------------------

    /// <summary>A kind of small prop (tree, jungle bush, peak...) that gets drawn many times.</summary>
    private sealed class Prop
    {
        public readonly Mesh Mesh;
        public readonly Color Tint;
        public readonly float Height;
        public readonly List<(Transform3D Xform, Vector2 Uv)> Items = new();

        public Prop(Mesh mesh, Color tint, float height)
        {
            Mesh = mesh;
            Tint = tint;
            Height = height;
        }

        /// <summary>Adds one at <paramref name="origin"/> plus a sideways offset, standing on the ground.</summary>
        public void Add(Vector3 origin, float dx, float dz, float scale, Vector2 uv, float lift = 0f, float yaw = 0f)
        {
            var basis = Basis.FromScale(Vector3.One * scale).Rotated(Vector3.Up, yaw);
            var pos = origin + new Vector3(dx, lift + Height * scale / 2f, dz);
            Items.Add((new Transform3D(basis, pos), uv));
        }
    }

    private void BuildDecorations(GameMap map)
    {
        const float treeH = 0.46f, peakH = 1.15f, capH = 0.38f, iceH = 0.14f, coralH = 0.30f, pondH = 0.03f, bushH = 0.36f;

        var trees = new Prop(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.17f, Height = treeH, RadialSegments = 6, Rings = 1 }, new Color(0.09f, 0.33f, 0.12f), treeH);
        var bushes = new Prop(new SphereMesh { Radius = 0.21f, Height = bushH, RadialSegments = 8, Rings = 4 }, new Color(0.03f, 0.27f, 0.09f), bushH);
        var peaks = new Prop(new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.52f, Height = peakH, RadialSegments = 6, Rings = 1 }, new Color(0.40f, 0.38f, 0.37f), peakH);
        var caps = new Prop(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.17f, Height = capH, RadialSegments = 6, Rings = 1 }, new Color(0.96f, 0.97f, 1.0f), capH);
        var ice = new Prop(new CylinderMesh { TopRadius = 0.50f, BottomRadius = 0.56f, Height = iceH, RadialSegments = 6, Rings = 1 }, new Color(0.84f, 0.93f, 0.98f), iceH);
        var coral = new Prop(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.13f, Height = coralH, RadialSegments = 5, Rings = 1 }, new Color(0.95f, 0.50f, 0.45f), coralH);
        var ponds = new Prop(new CylinderMesh { TopRadius = 0.36f, BottomRadius = 0.36f, Height = pondH, RadialSegments = 10, Rings = 1 }, new Color(0.18f, 0.58f, 0.85f), pondH);
        var bog = new Prop(new CylinderMesh { TopRadius = 0.30f, BottomRadius = 0.30f, Height = pondH, RadialSegments = 8, Rings = 1 }, new Color(0.14f, 0.34f, 0.36f), pondH);

        for (int i = 0; i < map.TileCount; i++)
        {
            var h = map.CoordOf(i);
            var tile = map.GetByIndex(i);
            var uv = FogUv(map, h);
            var origin = WorldPos(h, TopY(tile));
            float jitter = ((i * 31) % 5) * 0.08f;

            if (tile.Landform == Landform.Mountains)
            {
                float big = 1f + (i % 3) * 0.12f;
                peaks.Add(origin, 0, 0, big, uv);
                caps.Add(origin, 0, 0, big, uv, lift: peakH * big - capH * big * 0.55f);
                peaks.Add(origin, 0.38f, 0.2f, 0.55f, uv);
                continue;
            }

            switch (tile.Feature)
            {
                case Feature.Forest:
                    trees.Add(origin, -0.30f, 0.12f, 0.85f + jitter, uv);
                    trees.Add(origin, 0.28f, 0.18f, 0.9f + jitter, uv);
                    trees.Add(origin, 0.02f, -0.30f, 0.8f + jitter, uv);
                    break;

                case Feature.Jungle:
                    bushes.Add(origin, -0.32f, 0.10f, 0.9f + jitter, uv);
                    bushes.Add(origin, 0.30f, 0.14f, 1.0f + jitter, uv);
                    bushes.Add(origin, 0.04f, -0.32f, 0.9f + jitter, uv);
                    bushes.Add(origin, -0.05f, 0.34f, 0.75f + jitter, uv);
                    trees.Add(origin, 0.0f, 0.0f, 1.2f + jitter, uv);
                    break;

                case Feature.Marsh:
                    bog.Add(origin, -0.25f, 0.1f, 1f, uv, lift: 0.01f);
                    bog.Add(origin, 0.28f, -0.18f, 0.8f, uv, lift: 0.01f);
                    break;

                case Feature.Oasis:
                    ponds.Add(origin, 0, 0, 1f, uv, lift: 0.01f);
                    trees.Add(origin, 0.34f, 0.2f, 1.1f, uv);
                    trees.Add(origin, -0.3f, -0.22f, 0.9f, uv);
                    break;

                case Feature.Ice:
                    ice.Add(origin, 0, 0, 1f, uv, lift: 0.0f, yaw: (i % 6) * 0.5f);
                    ice.Add(origin, 0.25f, 0.2f, 0.5f, uv, lift: iceH * 0.9f);
                    break;

                case Feature.Reef:
                    coral.Add(origin, -0.25f, 0.1f, 0.9f, uv);
                    coral.Add(origin, 0.22f, -0.15f, 1.1f, uv);
                    coral.Add(origin, 0.05f, 0.3f, 0.7f, uv);
                    break;
            }

            // Tundra forests get a few trees too (the Forest feature case above handles them).
        }

        foreach (var prop in new[] { trees, bushes, peaks, caps, ice, coral, ponds, bog })
            AddDecorationSet(prop.Items, prop.Mesh, prop.Tint);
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

    /// <param name="revealAll">Debug view: show the whole map as if every tile were in sight.</param>
    public void UpdateFog(PlayerVisibility vis, bool revealAll = false)
    {
        var map = _state.Map;
        for (int i = 0; i < map.TileCount; i++)
        {
            float v = revealAll || vis.IsVisible(i) ? FogVisible : vis.IsExplored(i) ? FogExplored : FogUnexplored;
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
