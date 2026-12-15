using Godot;

/// <summary>
/// Animated four-sided fire overlay used while an entity is burning.
/// The effect is visual only; damage is handled by the owning entity.
/// </summary>
public partial class BurningEffect : Node3D
{
    private MeshInstance3D _visual;

    public override void _Ready()
    {
        Texture2D texture = GD.Load<Texture2D>("res://Assets/Textures/Element/fire.png");
        if (texture == null)
        {
            Visible = false;
            return;
        }

        var shader = new Shader
        {
            Code = @"shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_alpha_prepass;
uniform sampler2D frame_texture : source_color, filter_nearest, repeat_disable;
uniform int frame_count = 6;
uniform float frame_duration = 0.1;
void fragment() {
    float frame_index = mod(floor(TIME / max(frame_duration, 0.001)), float(frame_count));
    vec2 frame_uv = UV;
    frame_uv.y = (UV.y + frame_index) / float(frame_count);
    vec4 c = texture(frame_texture, frame_uv);
    if (c.a <= 0.01) discard;
    ALBEDO = c.rgb;
    EMISSION = c.rgb * 0.12;
    ALPHA = c.a;
}"
        };
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("frame_texture", texture);
        material.SetShaderParameter("frame_count", 6);
        material.SetShaderParameter("frame_duration", 0.1f);

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const float halfWidth = 0.42f;
        const float height = 1.8f;
        AddQuad(st, new Vector3(-halfWidth, 0f, -halfWidth), new Vector3(halfWidth, 0f, -halfWidth),
            new Vector3(halfWidth, height, -halfWidth), new Vector3(-halfWidth, height, -halfWidth));
        AddQuad(st, new Vector3(halfWidth, 0f, halfWidth), new Vector3(-halfWidth, 0f, halfWidth),
            new Vector3(-halfWidth, height, halfWidth), new Vector3(halfWidth, height, halfWidth));
        AddQuad(st, new Vector3(-halfWidth, 0f, halfWidth), new Vector3(-halfWidth, 0f, -halfWidth),
            new Vector3(-halfWidth, height, -halfWidth), new Vector3(-halfWidth, height, halfWidth));
        AddQuad(st, new Vector3(halfWidth, 0f, -halfWidth), new Vector3(halfWidth, 0f, halfWidth),
            new Vector3(halfWidth, height, halfWidth), new Vector3(halfWidth, height, -halfWidth));

        _visual = new MeshInstance3D
        {
            Name = "BurningFireOverlay",
            Mesh = st.Commit(),
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_visual);
        Visible = false;
    }

    private static void AddQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        st.SetUV(new Vector2(0f, 1f)); st.AddVertex(a);
        st.SetUV(new Vector2(1f, 1f)); st.AddVertex(b);
        st.SetUV(new Vector2(1f, 0f)); st.AddVertex(c);
        st.SetUV(new Vector2(0f, 1f)); st.AddVertex(a);
        st.SetUV(new Vector2(1f, 0f)); st.AddVertex(c);
        st.SetUV(new Vector2(0f, 0f)); st.AddVertex(d);
    }

    public void SetBurning(bool burning)
    {
        Visible = burning;
    }
}
