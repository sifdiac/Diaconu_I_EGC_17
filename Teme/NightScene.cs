// Varianta A: o scenă de noapte (piațetă cu lună, 4 felinare și lanternă)
using OpenTK.Mathematics;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace Egc;

/// <summary>
/// Tema 8 – Varianta A: piațetă luminată noaptea cu trei tipuri de lumină (Blinn-Phong în night.frag):
///   1. Luna       – lumină direcțională slabă și albăstruie, fără atenuare;
///   2. 4 felinare – lumini punctiforme cu atenuare, cu pâlpâire ușoară și aprindere/stingere lină pe rând (tasta E);
///   3. Lanterna   – lumină spot legată de cameră, cu con neted (tasta Space aprinde/stinge lin).
/// Include obiecte scalate neuniform (piațetă, apă în fântână, acoperișuri, bănci), o formă proprie
/// cu normale calculate din triunghiuri (acoperișul cu două ape) și ferestre emițătoare de lumină.
/// </summary>
public sealed class NightScene : Scene
{
    private const string ToggleLampsAction = "felinare: aprinde / stinge pe rând";
    private const string ToggleSpotAction = "lanternă: pornită / oprită";
    private const string ToggleFlickerAction = "felinare: pâlpâire pornită / oprită";

    private const int LampCount = 4;

    private Material _stone = null!;
    private Material _metal = null!;
    private Material _window = null!;

    private readonly Vector3[] _lampPositions = new Vector3[LampCount];
    private readonly SceneObject[] _lampBulbs = new SceneObject[LampCount];
    private readonly Tween[] _lampTweens = new Tween[LampCount];
    private readonly float[] _lampDelays = new float[LampCount];
    private readonly bool[] _lampPending = new bool[LampCount];
    private readonly float[] _lampPower = new float[LampCount];

    private bool _lampsOn = true;
    private bool _flicker = true;
    private float _flickerTime;

    private Tween _spotTween = null!;
    private bool _spotOn = true;

    private readonly Vector3 _ambient = new(0.05f, 0.07f, 0.13f);
    private readonly Vector3 _moonDir = Vector3.Normalize(new Vector3(-0.45f, -0.8f, -0.35f));
    private readonly Vector3 _moonColor = new(0.58f, 0.74f, 1.0f);
    private readonly Vector3 _lampColor = new(1.0f, 0.78f, 0.42f);

    public override string Name => "noapte (varianta A)";

    public override IEnumerable<string> ActionNames => new[]
    {
        ToggleLampsAction, ToggleSpotAction, ToggleFlickerAction
    };

    public override string Status =>
        $"felinare: {(_lampsOn ? "aprinse" : "stinse")} | lanternă: {(_spotOn ? "pornită" : "oprită")} | pâlpâire: {(_flicker ? "da" : "nu")}";

    public override void SetFrameUniforms(UniformSet frame)
    {
        // Luminile acestei scene se trimit prin uniformele materialelor (night.frag),
        // pentru a nu genera avertismente pe basic.frag și normals.frag.
    }

    protected override void Load(Input input)
    {
        CameraPosition = new Vector3(0.0f, 6.0f, 13.0f);
        CameraTarget = new Vector3(0.0f, 1.4f, -0.8f);

        input.Bind(ToggleLampsAction, Keys.E);
        input.Bind(ToggleSpotAction, Keys.Space);
        input.Bind(ToggleFlickerAction, Keys.C);

        // --- Materiale (toate folosesc phong.vert + night.frag) ---
        _stone = AddMaterial("piatră", "phong.vert", "night.frag")
            .Param("uMoonStrength", 0.0f, 1.0f, 0.28f)
            .Param("uSpotAngle", 6.0f, 40.0f, 18.0f)
            .Param("uKs", 0.0f, 1.5f, 0.25f)
            .Param("uShininess", 2.0f, 128.0f, 16.0f);
        _stone.Uniforms.Set("uEmission", 0.0f);

        _metal = AddMaterial("metal/apă", "phong.vert", "night.frag")
            .Param("uKs", 0.0f, 1.5f, 0.9f)
            .Param("uShininess", 4.0f, 256.0f, 64.0f);
        _metal.Uniforms.Set("uEmission", 0.0f);

        _window = AddMaterial("ferestre", "phong.vert", "night.frag")
            .Param("uEmission", 0.0f, 1.5f, 0.9f);
        _window.Uniforms.Set("uKs", 0.5f);
        _window.Uniforms.Set("uShininess", 32.0f);

        // --- Forme ---
        Mesh groundMesh = AddMesh(Shapes.Quad(34.0f, 26.0f));
        Mesh cubeMesh = AddMesh(Shapes.Cube());
        Mesh cylMesh = AddMesh(Shapes.Cylinder(0.5f, 1.0f, 18));
        Mesh sphereMesh = AddMesh(Shapes.Sphere(0.5f, 32, 16));
        Mesh torusMesh = AddMesh(Shapes.Torus(0.55f, 0.16f, 36, 16));
        Mesh bulbMesh = AddMesh(Shapes.Sphere(0.18f, 16, 8));
        Mesh roofMesh = AddMesh(CreatePitchedRoof(1.0f, 0.5f, 1.0f));
        Mesh gardenMesh = AddMesh(Shapes.HeightField(3.2f, 14, GardenMound));

        // --- Piațeta și solul ---
        SceneObject ground = AddObject("pavaj", groundMesh, _stone);
        ground.Transform.Rotation = new Vector3(-90.0f, 0.0f, 0.0f);
        ground.Tint = new Color4(0.24f, 0.26f, 0.30f, 1.0f);
        ground.ShowNormals = false;

        SceneObject plaza = AddObject("platformă centrală", cubeMesh, _stone);
        plaza.Transform.Position = new Vector3(0.0f, 0.07f, 0.0f);
        plaza.Transform.Scale = new Vector3(9.0f, 0.14f, 9.0f);   // scalare neuniformă
        plaza.Tint = new Color4(0.38f, 0.39f, 0.42f, 1.0f);

        // --- Fântâna centrală (cu obiecte scalate neuniform + animație) ---
        SceneObject basinRim = AddObject("bazin fântână", torusMesh, _stone);
        basinRim.Transform.Position = new Vector3(0.0f, 0.28f, 0.0f);
        basinRim.Transform.Scale = new Vector3(2.8f, 1.4f, 2.8f);  // scalare neuniformă
        basinRim.Tint = new Color4(0.55f, 0.56f, 0.58f, 1.0f);

        SceneObject water = AddObject("apă fântână", sphereMesh, _metal);
        water.Transform.Position = new Vector3(0.0f, 0.25f, 0.0f);
        water.Transform.Scale = new Vector3(2.9f, 0.08f, 2.9f);    // sferă turtită (test uNormalMatrix!)
        water.Tint = new Color4(0.14f, 0.34f, 0.52f, 1.0f);

        SceneObject pedestal = AddObject("soclu fântână", cubeMesh, _stone);
        pedestal.Transform.Position = new Vector3(0.0f, 0.72f, 0.0f);
        pedestal.Transform.Scale = new Vector3(0.65f, 1.15f, 0.65f);
        pedestal.Tint = new Color4(0.52f, 0.52f, 0.54f, 1.0f);

        SceneObject sculpture = AddObject("inel monument", torusMesh, _metal);
        sculpture.Transform.Position = new Vector3(0.0f, 1.72f, 0.0f);
        sculpture.Transform.Rotation = new Vector3(25.0f, 0.0f, 0.0f);
        sculpture.Transform.Scale = new Vector3(0.75f, 0.75f, 0.75f);
        sculpture.Spin = new Vector3(0.0f, 24.0f, 0.0f);           // folosește dt (P, [, ])
        sculpture.Tint = new Color4(0.85f, 0.68f, 0.32f, 1.0f);

        // --- 4 Felinare ---
        Vector3[] lampCoords =
        {
            new(-3.8f, 0.0f,  3.8f),
            new( 3.8f, 0.0f,  3.8f),
            new( 3.8f, 0.0f, -3.8f),
            new(-3.8f, 0.0f, -3.8f),
        };
        for (int i = 0; i < LampCount; i++)
        {
            Vector3 p = lampCoords[i];
            _lampPositions[i] = new Vector3(p.X, 2.75f, p.Z);
            _lampTweens[i] = Tween.Float(1.0f, 1.0f, 0.75f, Easing.EaseInOut);
            _lampPower[i] = 1.0f;

            SceneObject plinth = AddObject($"bază felinar {i + 1}", cubeMesh, _metal);
            plinth.Transform.Position = new Vector3(p.X, 0.28f, p.Z);
            plinth.Transform.Scale = new Vector3(0.36f, 0.28f, 0.36f);
            plinth.Tint = new Color4(0.22f, 0.24f, 0.27f, 1.0f);

            SceneObject post = AddObject($"stâlp felinar {i + 1}", cylMesh, _metal);
            post.Transform.Position = new Vector3(p.X, 1.48f, p.Z);
            post.Transform.Scale = new Vector3(0.14f, 2.15f, 0.14f);
            post.Tint = new Color4(0.20f, 0.22f, 0.25f, 1.0f);

            // Becul: desenat fără lumină (Material = null -> Basic)
            SceneObject bulb = AddObject($"bec felinar {i + 1}", bulbMesh);
            bulb.Transform.Position = _lampPositions[i];
            bulb.ShowNormals = false;
            _lampBulbs[i] = bulb;

            SceneObject cap = AddObject($"capac felinar {i + 1}", sphereMesh, _metal);
            cap.Transform.Position = new Vector3(p.X, 2.97f, p.Z);
            cap.Transform.Scale = new Vector3(0.46f, 0.14f, 0.46f);
            cap.Tint = new Color4(0.18f, 0.20f, 0.23f, 1.0f);
        }

        // --- Case în jurul piațetei (cu acoperiș propriu și ferestre luminate) ---
        AddHouse("casă nord-vest", new Vector3(-4.6f, 0.0f, -7.2f), 0.0f,
                 new Vector3(4.2f, 3.0f, 3.2f), new Color4(0.68f, 0.60f, 0.52f, 1.0f),
                 cubeMesh, roofMesh);

        AddHouse("casă nord-est", new Vector3(4.2f, 0.0f, -7.0f), -10.0f,
                 new Vector3(3.6f, 3.8f, 3.2f), new Color4(0.72f, 0.50f, 0.42f, 1.0f),
                 cubeMesh, roofMesh);

        AddHouse("casă vest", new Vector3(-8.2f, 0.0f, 0.5f), 85.0f,
                 new Vector3(4.4f, 2.7f, 3.0f), new Color4(0.55f, 0.62f, 0.64f, 1.0f),
                 cubeMesh, roofMesh);

        // --- Bănci și ronduri verzi cu HeightField ---
        AddBench("bancă est", new Vector3(2.8f, 0.14f, 0.0f), -90.0f, cubeMesh);
        AddBench("bancă vest", new Vector3(-2.8f, 0.14f, 0.0f), 90.0f, cubeMesh);

        AddParkCorner("rond sud-vest", new Vector3(-6.8f, 0.02f, 4.8f), gardenMesh, cylMesh, sphereMesh);
        AddParkCorner("rond sud-est", new Vector3(6.8f, 0.02f, 4.4f), gardenMesh, cylMesh, sphereMesh);

        _spotTween = Tween.Float(1.0f, 1.0f, 0.35f, Easing.EaseOut);
        SyncLightingUniforms();
    }

    private void AddHouse(string name, Vector3 pos, float yawDeg, Vector3 size, Color4 wallTint, Mesh cube, Mesh roof)
    {
        SceneObject body = AddObject(name, cube, _stone);
        body.Transform.Position = new Vector3(pos.X, size.Y * 0.5f, pos.Z);
        body.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
        body.Transform.Scale = size;
        body.Tint = wallTint;

        SceneObject gable = AddObject($"{name} acoperiș", roof, _stone);
        gable.Transform.Position = new Vector3(pos.X, size.Y, pos.Z);
        gable.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
        gable.Transform.Scale = new Vector3(size.X + 0.35f, size.Y * 0.45f, size.Z + 0.35f);
        gable.Tint = new Color4(0.45f, 0.20f, 0.18f, 1.0f);

        float rad = MathHelper.DegreesToRadians(yawDeg);
        Vector3 right = new(MathF.Cos(rad), 0.0f, -MathF.Sin(rad));
        Vector3 forward = new(MathF.Sin(rad), 0.0f, MathF.Cos(rad));

        // Ușă pe fațadă
        SceneObject door = AddObject($"{name} ușă", cube, _stone);
        door.Transform.Position = pos + forward * (size.Z * 0.5f + 0.03f) + new Vector3(0.0f, 0.75f, 0.0f);
        door.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
        door.Transform.Scale = new Vector3(0.8f, 1.5f, 0.08f);
        door.Tint = new Color4(0.30f, 0.18f, 0.10f, 1.0f);

        // Ferestre emițătoare pe fațadă (bonus)
        float[] wx = { -size.X * 0.28f, size.X * 0.28f };
        for (int i = 0; i < wx.Length; i++)
        {
            SceneObject win = AddObject($"{name} fereastră {i + 1}", cube, _window);
            win.Transform.Position = pos + right * wx[i] + forward * (size.Z * 0.5f + 0.03f) + new Vector3(0.0f, size.Y * 0.64f, 0.0f);
            win.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
            win.Transform.Scale = new Vector3(0.65f, 0.75f, 0.08f);
            win.Tint = new Color4(1.0f, 0.84f, 0.45f, 1.0f);
        }
    }

    private void AddBench(string name, Vector3 pos, float yawDeg, Mesh cube)
    {
        float rad = MathHelper.DegreesToRadians(yawDeg);
        Vector3 forward = new(MathF.Sin(rad), 0.0f, MathF.Cos(rad));

        SceneObject seat = AddObject($"{name} șezut", cube, _stone);
        seat.Transform.Position = pos + new Vector3(0.0f, 0.36f, 0.0f);
        seat.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
        seat.Transform.Scale = new Vector3(1.5f, 0.10f, 0.48f);
        seat.Tint = new Color4(0.42f, 0.26f, 0.16f, 1.0f);

        SceneObject back = AddObject($"{name} spătar", cube, _stone);
        back.Transform.Position = pos - forward * 0.20f + new Vector3(0.0f, 0.62f, 0.0f);
        back.Transform.Rotation = new Vector3(0.0f, yawDeg, 0.0f);
        back.Transform.Scale = new Vector3(1.5f, 0.42f, 0.08f);
        back.Tint = new Color4(0.42f, 0.26f, 0.16f, 1.0f);
    }

    private void AddParkCorner(string name, Vector3 pos, Mesh gardenMesh, Mesh cylMesh, Mesh sphereMesh)
    {
        SceneObject mound = AddObject(name, gardenMesh, _stone);
        mound.Transform.Position = pos;
        mound.Tint = new Color4(0.18f, 0.36f, 0.20f, 1.0f);

        SceneObject trunk = AddObject($"{name} trunchi", cylMesh, _stone);
        trunk.Transform.Position = pos + new Vector3(0.0f, 0.9f, 0.0f);
        trunk.Transform.Scale = new Vector3(0.24f, 1.5f, 0.24f);
        trunk.Tint = new Color4(0.35f, 0.23f, 0.15f, 1.0f);

        SceneObject crown = AddObject($"{name} coroană", sphereMesh, _stone);
        crown.Transform.Position = pos + new Vector3(0.0f, 2.15f, 0.0f);
        crown.Transform.Scale = new Vector3(1.45f, 2.0f, 1.45f);   // scalare neuniformă
        crown.Tint = new Color4(0.18f, 0.42f, 0.22f, 1.0f);
    }

    private static float GardenMound(float x, float z)
    {
        float r2 = x * x + z * z;
        return 0.26f * MathF.Exp(-0.45f * r2);
    }

    /// <summary>Construiește un acoperiș cu două ape, cu normale calculate din triunghiuri (ComputeNormals).</summary>
    private static Mesh CreatePitchedRoof(float width, float height, float depth)
    {
        float hw = width * 0.5f;
        float hd = depth * 0.5f;
        var list = new List<float>();
        var idx = new List<uint>();

        void AddTri(Vector3 a, Vector3 b, Vector3 c)
        {
            uint start = (uint)(list.Count / Mesh.FloatsPerVertex);
            foreach (Vector3 p in new[] { a, b, c })
            {
                list.AddRange(new[] { p.X, p.Y, p.Z, 1f, 1f, 1f, 0f, 0f, 0f, 1f, 0f });
            }
            idx.Add(start);
            idx.Add(start + 1);
            idx.Add(start + 2);
        }

        void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddTri(a, b, c);
            AddTri(c, d, a);
        }

        Vector3 fl = new(-hw, 0.0f,  hd);
        Vector3 fr = new( hw, 0.0f,  hd);
        Vector3 br = new( hw, 0.0f, -hd);
        Vector3 bl = new(-hw, 0.0f, -hd);
        Vector3 rl = new(-hw, height, 0.0f);
        Vector3 rr = new( hw, height, 0.0f);

        AddQuad(fl, fr, rr, rl);   // panta +Z
        AddQuad(br, bl, rl, rr);   // panta -Z
        AddTri(fr, br, rr);        // triunghi +X
        AddTri(bl, fl, rl);        // triunghi -X
        AddQuad(bl, br, fr, fl);   // bază -Y

        var mesh = new Mesh(list.ToArray(), idx.ToArray());
        mesh.ComputeNormals();
        return mesh;
    }

    public override void Update(float dt, Input input)
    {
        base.Update(dt, input);

        if (input.WasPressed(ToggleLampsAction))
        {
            _lampsOn = !_lampsOn;
            for (int i = 0; i < LampCount; i++)
            {
                _lampDelays[i] = i * 0.35f;
                _lampPending[i] = true;
            }
            ConsolePanel.PrintMessage($"felinare: {(_lampsOn ? "se aprind pe rând" : "se sting pe rând")}");
        }

        if (input.WasPressed(ToggleSpotAction))
        {
            _spotOn = !_spotOn;
            _spotTween.GoTo(_spotOn ? 1.0f : 0.0f, 0.35f);
            ConsolePanel.PrintMessage($"lanternă: {(_spotOn ? "pornită" : "oprită")}");
        }

        if (input.WasPressed(ToggleFlickerAction))
        {
            _flicker = !_flicker;
            ConsolePanel.PrintMessage($"pâlpâire felinare: {(_flicker ? "pornită" : "oprită")}");
        }

        _flickerTime += dt;
        _spotTween.Update(dt);

        // Ritmuri diferite de pâlpâire pentru fiecare felinar (bonus)
        float[] f1 = { 5.3f, 6.7f, 4.9f, 7.3f };
        float[] f2 = { 13.1f, 11.7f, 14.9f, 12.3f };

        for (int i = 0; i < LampCount; i++)
        {
            if (_lampPending[i])
            {
                _lampDelays[i] -= dt;
                if (_lampDelays[i] <= 0.0f)
                {
                    _lampPending[i] = false;
                    _lampTweens[i].GoTo(_lampsOn ? 1.0f : 0.0f, 0.75f);
                }
            }
            _lampTweens[i].Update(dt);

            float wave = _flicker
                ? 0.92f + 0.05f * MathF.Sin(_flickerTime * f1[i] + i * 1.7f) + 0.03f * MathF.Sin(_flickerTime * f2[i] + i * 0.9f)
                : 1.0f;
            float power = MathF.Max(0.0f, _lampTweens[i].Scalar * wave);
            _lampPower[i] = power;

            // Luminozitatea becului urmărește intensitatea felinarului
            Vector3 offColor = new(0.15f, 0.14f, 0.12f);
            Vector3 onColor = new(1.0f, 0.88f, 0.50f);
            Vector3 c = Vector3.Lerp(offColor, onColor, Math.Clamp(power, 0.0f, 1.0f));
            _lampBulbs[i].Tint = new Color4(c.X, c.Y, c.Z, 1.0f);
        }

        SyncLightingUniforms();
    }

    private void SyncLightingUniforms()
    {
        float moonStrength = _stone.Uniforms.Get<float>("uMoonStrength");
        float spotAngle = _stone.Uniforms.Get<float>("uSpotAngle");
        float spotPower = _spotTween.Scalar;
        Vector3 spotPos = Camera.Position;
        Vector3 spotDir = (Camera.Target - Camera.Position).Normalized();

        foreach (Material mat in new[] { _stone, _metal, _window })
        {
            mat.Uniforms.Set("uAmbient", _ambient);
            mat.Uniforms.Set("uMoonDir", _moonDir);
            mat.Uniforms.Set("uMoonColor", _moonColor);
            mat.Uniforms.Set("uMoonStrength", moonStrength);
            mat.Uniforms.Set("uLampColor", _lampColor);
            for (int i = 0; i < LampCount; i++)
            {
                mat.Uniforms.Set($"uLampPos[{i}]", _lampPositions[i]);
                mat.Uniforms.Set($"uLampPower[{i}]", _lampPower[i]);
            }
            mat.Uniforms.Set("uSpotPos", spotPos);
            mat.Uniforms.Set("uSpotDir", spotDir);
            mat.Uniforms.Set("uSpotPower", spotPower);
            mat.Uniforms.Set("uSpotAngle", spotAngle);
        }
    }

    public override IEnumerable<string> Describe()
    {
        yield return $"Obiecte        : {Objects.Count}   materiale: {Materials.Count}";
        string powers = string.Join(", ", _lampPower.Select(p => p.ToString("0.00")));
        yield return $"Lună           : intensitate {_stone.Uniforms.Get<float>("uMoonStrength"):0.00}";
        yield return $"Felinare       : {(_lampsOn ? "aprinse" : "stinse")} (puteri: {powers}), pâlpâire {(_flicker ? "da" : "nu")}";
        yield return $"Lanternă       : {(_spotOn ? "pornită" : "oprită")} (putere {_spotTween.Scalar:0.00}, unghi {_stone.Uniforms.Get<float>("uSpotAngle"):0}°)";
    }
}
