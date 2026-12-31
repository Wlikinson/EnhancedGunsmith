using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Numerics;
using EnhancedGunsmith;

// Read the asset from the compiled plugin without loading any Unity types or starting the game.
internal static class WorkshopCheck
{
    private static void CheckPreloadWindow()
    {
        var window = new NativeLoadWindow(100f);
        if (!window.ProbeScene(100f) || !window.SearchMerged(100f)
            || window.ProbeScene(100.04f) || !window.ProbeScene(100.06f)
            || window.SearchMerged(100.06f) || !window.SearchMerged(100.5f)
            || window.Expired(144.99f) || !window.ProbeScene(144.99f)
            || !window.Expired(145f) || !window.ProbeScene(145f))
            throw new InvalidDataException("Native preload probe, merged search or deadline");
        Console.WriteLine("PASS: native startup probes, merged search throttle and final deadline check");
    }

    internal static void Run(string plugin, string source)
    {
        CheckPreloadWindow();
        var assembly = Assembly.Load(File.ReadAllBytes(plugin));
        using var resource = assembly.GetManifestResourceStream(SceneBatch.Resource)
            ?? throw new InvalidDataException("Scene missing from plugin");
        using var data = new MemoryStream();
        resource.CopyTo(data);
        byte[] packed = data.ToArray();
        if (!packed.AsSpan().SequenceEqual(File.ReadAllBytes(source)))
        {
            throw new InvalidDataException("Embedded workbench differs from source");
        }

        var names = new HashSet<string>();
        var materials = new Dictionary<string, SceneBatch>();
        int triangles = 0, maps = 0;
        var groups = new Dictionary<string, SightBounds[]>();
        foreach (var batch in SceneBatch.Read(new MemoryStream(packed)))
        {
            if (!names.Add(batch.Name) || !batch.Vertices.All(float.IsFinite)
                || !(batch.Metallic >= 0 && batch.Metallic <= 1 && batch.Smoothness >= 0 && batch.Smoothness <= 1)
                || !float.IsFinite(batch.Emission) || batch.Emission < 0)
            {
                throw new InvalidDataException($"Invalid scene batch {batch.Name}");
            }

            for (int i = 3; i < batch.Vertices.Length; i += 8)
            {
                var v = batch.Vertices;
                float norm = v[i] * v[i] + v[i + 1] * v[i + 1] + v[i + 2] * v[i + 2];
                if (MathF.Abs(norm - 1) > 0.001f)
                {
                    throw new InvalidDataException($"Invalid normal in {batch.Name}");
                }
            }

            if (!materials.TryAdd(batch.MaterialKey, batch))
            {
                var m = materials[batch.MaterialKey];
                if ((m.R, m.G, m.B, m.Metallic, m.Smoothness, m.Emission) !=
                    (batch.R, batch.G, batch.B, batch.Metallic, batch.Smoothness, batch.Emission)
                    || !m.Image.AsSpan().SequenceEqual(batch.Image))
                    throw new InvalidDataException($"Conflicting shared material {batch.MaterialKey}");
            }
            groups.Add(batch.Name, SightBounds.Cluster(batch));
            triangles += batch.Indices.Length / 3;
            if (batch.Image.Length != 0)
            {
                if (batch.Image is not [0xff, 0xd8, .., 0xff, 0xd9])
                {
                    throw new InvalidDataException($"Invalid JPEG in {batch.Name}");
                }

                maps++;
            }
        }

        if (!names.IsSupersetOf(new[] { "wall/wall", "desk/planks", "desk/mat", "wall/chart", "lamp/bulb",
                "lamp/enamel", "wall/enamel", "lamp/rubber", "desk/rubber", "tools/rubber", "vise/vise" })
            || materials.Count != 20 || materials.Values.Count(m => m.Image.Length > 0) != 8 || triangles != 14504)
        {
            throw new InvalidDataException("Incomplete workshop");
        }

        ExpectBadData(new MemoryStream(packed, 0, packed.Length - 1));
        ExpectBadData(new MemoryStream(packed.Concat(new byte[] { 1 }).ToArray()));
        packed[0] = 0;
        ExpectBadData(new MemoryStream(packed));
        Console.WriteLine($"PASS: embedded workshop: {names.Count} batches, {materials.Count} materials, {maps} texture entries / 8 unique, {triangles} triangles; corrupt streams rejected");
        CheckOrbit();
        CheckSightLines(groups);
        CheckLighting(Path.Combine(AppContext.BaseDirectory, "room-lights.csv"));

        int cases = 0;
        foreach (float fov in new[] { 15f, 22f, 35f, 50f })
        foreach (float ortho in new[] { 0f, 0.45f })
        foreach (float support in new[] { 0.33f, 0.8f, 1.25f, 2.65f })
        {
            var (depth, scale) = WorkshopFrame.Fit(support, fov, ortho);
            float gap = (depth * WorkshopFrame.SinPitch - support) / scale;
            float halfHeight = ortho > 0 ? ortho : depth * MathF.Tan(fov * MathF.PI / 360);
            if (MathF.Abs(gap - WorkshopFrame.Clearance) > 0.00001f
                || MathF.Abs(halfHeight / scale - WorkshopFrame.HalfHeight) > 0.00001f)
            {
                throw new InvalidDataException($"Work surface drift at {fov}/{ortho}/{support}");
            }

            cases++;
        }

        Console.WriteLine($"PASS: {cases} projection fits: constant framing and normal clearance");
        CheckNative(Path.Combine(AppContext.BaseDirectory, "native-poses.csv"));
        CheckTabletop(AppContext.BaseDirectory);
    }

    private static void CheckLighting(string report)
    {
        foreach (var (choice, maximum, dark, expected) in new (int, int?, bool, LightGroup)[]
        {
            (0, 3, false, LightGroup.Off), (1, 3, true, LightGroup.Candles), (2, 3, false, LightGroup.Bulbs),
            (3, 3, false, LightGroup.Fluorescent), (2, 3, true, LightGroup.Off), (3, 3, true, LightGroup.Off),
            (3, 1, false, LightGroup.Candles), (2, 0, false, LightGroup.Off), (-1, 3, false, LightGroup.Fluorescent),
            (1, null, false, LightGroup.Candles), (-1, null, false, LightGroup.Bulbs), (10, 3, false, LightGroup.Off),
            (20, 3, true, LightGroup.Off), (99, 2, false, LightGroup.Bulbs)
        })
            if (LightingPlan.Follow(choice, maximum, dark) != expected)
                throw new InvalidDataException($"Lighting selection {choice}/{maximum}/{dark}");

        using var sink = new StreamWriter(report);
        sink.WriteLine("tier,path,x,y,z,r,g,b,energy,range,outer,inner");
        int count = 0;
        for (int tier = 1; tier <= 3; tier++)
        {
            var lamps = RoomEmitter.Layout(tier);
            if (lamps.Select(l => l.Path).Distinct().Count() != 7 || lamps.Any(l => l.Path.Contains("table_lamp")))
                throw new InvalidDataException("Duplicate room or desk light");
            foreach (var l in lamps)
            {
                var p = l.Position;
                var c = l.Tint;
                if (!l.Path.StartsWith($"{(int)l.Group}light/") || !(l.Energy > 0 && l.Range > 0 && l.Outer >= l.Inner)
                    || (l.Group == LightGroup.Fluorescent ? c.Z <= c.X : c.X <= c.Z))
                    throw new InvalidDataException("Light calibration: " + l.Path);
                sink.WriteLine(FormattableString.Invariant($"{tier},{l.Path},{p.X},{p.Y},{p.Z},{c.X},{c.Y},{c.Z},{l.Energy},{l.Range},{l.Outer},{l.Inner}"));
            }
            var cone = lamps.Single(l => l.Outer > 0);
            foreach (var target in new[] { new Vector3(0, TabletopFrame.FocusHeight, TabletopFrame.FocusX - NativeFrame.X), new Vector3(0, NativeFrame.Height, 0) })
            {
                var ray = target - cone.Position;
                if (ray.Length() >= cone.Range || -Vector3.Normalize(ray).Y < MathF.Cos(cone.Inner * MathF.PI / 360f))
                    throw new InvalidDataException("Downlight misses work area");
            }
            foreach (var (mode, n) in new[] { (LightGroup.Off, 0), (LightGroup.Candles, 4), (LightGroup.Bulbs, 1),
                (LightGroup.Fluorescent, 2), (LightGroup.Classic, 0) })
            foreach (float desk in new[] { 0f, .75f, 1f, 2.5f })
            foreach (float room in new[] { 0f, .25f, .5f, 1f, 1.75f, 3f })
            {
                var plan = new LightingPlan(mode, desk, room, true);
                if (plan.Intensity(LightGroup.Task, 4.6f) != 4.6f * desk
                    || plan.Intensity(LightGroup.Classic, .4f) != (mode == LightGroup.Classic ? .4f * room : 0)
                    || lamps.Count(l => plan.Intensity(l.Group, l.Energy) > 0) != (room > 0 ? n : 0)
                    || lamps.Any(l => plan.Intensity(l.Group, l.Energy) != (l.Group == mode ? l.Energy * room : 0)))
                    throw new InvalidDataException($"Lighting isolation: {tier}/{mode}/{desk}/{room}");
                count++;
            }
        }
        var bad = new LightingPlan(LightGroup.Bulbs, float.NaN, float.PositiveInfinity, false);
        if (bad.Intensity(LightGroup.Task, 5) != 5 || bad.Intensity(LightGroup.Bulbs, 7) != 7)
            throw new InvalidDataException("Invalid brightness fallback");
        Console.WriteLine($"PASS: 21 room anchors, auto/unlocked/power, {count} lighting combinations, task isolation and cone coverage");
    }

    private static void CheckNative(string report)
    {
        foreach (bool installed in new[] { false, true })
        foreach (bool snapshot in new[] { false, true })
        {
            var expected = new List<BackgroundMode> { BackgroundMode.Original };
            if (snapshot) expected.Add(BackgroundMode.Still);
            if (installed) expected.AddRange(new[] { BackgroundMode.Native, BackgroundMode.Workshop });
            for (int i = 0; i < expected.Count; i++)
            {
                if (BackgroundCycle.Next(expected[i], installed, snapshot) != expected[(i+1) % expected.Count])
                    throw new InvalidDataException("Incorrect background cycle");
            }
        }

        if (BackgroundCycle.Start(true, true, true) != BackgroundMode.Native
            || BackgroundCycle.Start(true, true, false) != BackgroundMode.Workshop
            || BackgroundCycle.Start(false, true, true) != BackgroundMode.Original
            || BackgroundCycle.Start(true, false, true) != BackgroundMode.Original
            || !NativeFrame.Visible("lamp1") || !NativeFrame.Visible("Vise_LOD0")
            || NativeFrame.Visible("glass_crush") || NativeFrame.Visible("Vise_Shadow_LOD0")
            || NativeFrame.Visible("model_lod") || NativeFrame.Visible("Vise_LOD1"))
            throw new InvalidDataException("Invalid native initial mode or mesh selection");

        foreach (float aspect in new[] { 4f/3, 16f/9, 21f/9, 32f/9 })
        {
            float slope = MathF.Tan(NativeFrame.FieldOfView(aspect) * MathF.PI / 360);
            if (MathF.Abs(2 * slope * aspect - MathF.Max(1.36f, .765f * aspect)) > 1e-5f)
                throw new InvalidDataException("Native projection is not metric");

            foreach (var (x, y, z) in new[] { (.11f, .08f, .95f), (-.9f, .17f, .91f), (.14f, -.35f, .65f), (0f, 0f, -.2f) })
            {
                float move = NativeFrame.Retreat(x, y, z, slope, aspect, .30f);
                float height = (z + move) * slope * .94f;
                if (MathF.Abs(x) > height * aspect + 1e-5f || MathF.Abs(y) > height + 1e-5f
                    || z + move < .31499f || move < 0 || (x == .11f && move != 0))
                    throw new InvalidDataException("Incorrect native camera adjustment");
            }
        }

        using var sink = new StreamWriter(report);
        sink.WriteLine("tier,width,height,depth,yaw,tilt,offset");
        int cases = 0;
        double angle = NativeFrame.Pitch * Math.PI / 180;
        double sin = Math.Sin(angle), cos = Math.Cos(angle);
        foreach (int tier in new[] { 1, 2, 3 })
        foreach (var (w, h, d) in new[] { (.22, .16, .05), (.59, .25, .08), (.94, .26, .09), (1.20, .36, .14), (1.46, .37, .17) })
        for (int yaw = -180; yaw < 180; yaw += 5)
        for (int tilt = -30; tilt <= 30; tilt += 15)
        {
            // Quaternion.Euler(tilt, yaw, 0) applies pitch before yaw in Unity.
            var (sy, cy) = Math.SinCos(yaw * Math.PI / 180);
            var (st, ct) = Math.SinCos(tilt * Math.PI / 180);
            double dx = (Math.Abs(cy) * w + Math.Abs(sy * st) * h + Math.Abs(sy * ct) * d) / 2;
            double dy = (Math.Abs(sin * sy) * w + Math.Abs(cos * ct - sin * cy * st) * h
                + Math.Abs(cos * st + sin * cy * ct) * d) / 2;
            double back = (Math.Abs(cos * sy) * w + Math.Abs(sin * ct + cos * cy * st) * h
                + Math.Abs(cos * cy * ct - sin * st) * d) / 2;
            float offset = NativeFrame.Separation(tier, (float)-dx, (float)dx, (float)-dy, (float)back);
            double bottom = NativeFrame.Height - dy + sin * offset;
            double x = NativeFrame.X + back - cos * offset;
            if (offset < 0 || bottom < .08499 || x > 1.18001 || (dx >= .245 && x > .91001)
                || (tier > 1 && x > .92001) || (tier > 1 && dx >= .245 && x > .82001)
                || (tier == 2 && dx >= .32 && bottom < .22999) || (tier == 3 && dx >= .515 && bottom < .22999)
                || (tier == 3 && dx >= .665 && bottom < .34999) || (w < .23 && offset != 0))
                throw new InvalidDataException($"Native clearance failed for {tier}/{w}/{yaw}/{tilt}");
            sink.WriteLine(FormattableString.Invariant($"{tier},{w},{h},{d},{yaw},{tilt},{offset:R}"));
            cases++;
        }
        Console.WriteLine($"PASS: native 1:1 projection, 4 mode cycles, LOD selection and {cases} clearance cases");
    }

    private static void CheckTabletop(string output)
    {
        File.WriteAllLines(Path.Combine(output, "table-stowed.txt"), TabletopFrame.Stowed.OrderBy(n => n));
        using var sink = new StreamWriter(Path.Combine(output, "table-poses.csv"));
        sink.WriteLine("tier,width,height,depth,roll,swing,axis,lift,fit");
        var offset = new Vector3(.037f, -.024f, .018f);
        int cases = 0;
        foreach (int tier in new[] { 1, 2, 3 })
        foreach (var (w, h, d) in new[] { (.22f, .16f, .05f), (.59f, .25f, .08f), (.96f, .31f, .25f),
            (1.31f, .32f, .10f), (1.46f, .37f, .17f) })
        {
            var box = new PartBox(offset, Vector3.UnitX * (w / 2), Vector3.UnitY * (h / 2), Vector3.UnitZ * (d / 2));
            var frame = new TabletopFrame(tier, new() { box });
            if (Vector3.Distance(frame.Centre, offset) > 1e-6f || frame.Swing <= 0 || frame.Swing > 15)
                throw new InvalidDataException("Incorrect rotation axis or travel");
            foreach (float aspect in new[] { 4f / 3, 16f / 9, 21f / 9, 32f / 9 })
            for (int yaw = -180; yaw < 180; yaw += 5)
            for (int tilt = -30; tilt <= 30; tilt += 15)
            {
                var (roll, swing, lift, fit) = frame.Solve(yaw, tilt, aspect, .3f);
                if (roll != 90 + yaw || MathF.Abs(swing - frame.Swing * tilt / 30) > 1e-5f
                    || !(fit >= .45f && fit <= 2.7f)) throw new InvalidDataException("Incorrect tabletop controls");
                var (sr, cr) = Math.SinCos(roll * Math.PI / 180);
                var (ss, cs) = Math.SinCos(swing * Math.PI / 180);
                var (sp, cp) = Math.SinCos(NativeFrame.Pitch * Math.PI / 180);
                double slope = Math.Max(.3825, .68 / aspect) * .94;
                double lowest = double.MaxValue;
                for (int i = 0; i < 8; i++)
                {
                    double x = ((i & 1) == 0 ? -w : w) / 2, y = ((i & 2) == 0 ? -h : h) / 2, z = ((i & 4) == 0 ? -d : d) / 2;
                    double cross = y * sr + z * cr;
                    double right = x * cs + cross * ss, up = lift + y * cr - z * sr, back = frame.CentreX - x * ss + cross * cs;
                    lowest = Math.Min(lowest, up);
                    double screenY = (up - TabletopFrame.FocusHeight) * cp + (back - TabletopFrame.FocusX) * sp;
                    double depth = fit - (up - TabletopFrame.FocusHeight) * sp + (back - TabletopFrame.FocusX) * cp;
                    if (back > TabletopFrame.RearLimit + 1e-5 || depth < .31499 || Math.Abs(right) > depth * slope * aspect + 1e-5
                        || Math.Abs(screenY) > depth * slope + 1e-5) throw new InvalidDataException($"Tabletop clip {tier}/{w}/{yaw}/{tilt}/{aspect}");
                }
                if (Math.Abs(lowest - TabletopFrame.Gap) > 1e-5) throw new InvalidDataException("Contact drift");
                if (aspect == 16f / 9) sink.WriteLine(FormattableString.Invariant($"{tier},{w:R},{h:R},{d:R},{roll:R},{swing:R},{frame.CentreX:R},{lift:R},{fit:R}"));
                cases++;
            }
        }

        // An asymmetric, angled side attachment should lift just one side on a full flip.
        var body = new PartBox(Vector3.Zero, new(.4f, 0, 0), new(0, .1f, 0), new(0, 0, .03f));
        var side = new PartBox(new(.24f, .09f, .08f), new(.04f, 0, .02f), new(0, .03f, 0), new(-.01f, 0, .02f));
        var rig = new TabletopFrame(2, new() { body, side });
        var a = rig.Solve(0, 0, 16f / 9, .3f);
        var b = rig.Solve(180, 0, 16f / 9, .3f);
        if (Math.Abs(a.height + rig.Centre.Z - .12f - TabletopFrame.Gap) > 1e-5f
            || Math.Abs(b.height - rig.Centre.Z - .03f - TabletopFrame.Gap) > 1e-5f
            || a != rig.Solve(0, 0, 16f / 9, .3f)) throw new InvalidDataException("Attachment contact or return drift");
        if (OrbitFrame.InitialDistance != 1f || TabletopFrame.Zoom(OrbitFrame.InitialDistance, 1.4f, 1f, 0) != 1.4f)
            throw new InvalidDataException("Reset must restore automatic framing and respect long-item clearance");
        float distance = TabletopFrame.Zoom(.85f, 1.5f, 1f, 0);
        if (distance != 1.5f) throw new InvalidDataException("Camera must retreat immediately");
        for (int i = 0; i < 60; i++)
        {
            float next = TabletopFrame.Zoom(.85f, .5f, distance, 1f / 60);
            if (next > distance || next < .85f) throw new InvalidDataException("Unexpected camera easing");
            distance = next;
        }
        if (distance > .85001f) throw new InvalidDataException("Lost wheel request");
        try
        {
            _ = new TabletopFrame(2, new() { new PartBox(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ) });
            throw new InvalidOperationException("Accepted an oversized model");
        }
        catch (InvalidDataException) { }
        Console.WriteLine($"PASS: {cases} tabletop poses: 1.5 mm contact, rear clearance, frustum, off-axis part, zoom recovery and oversize rejection");
    }

    private static void CheckOrbit()
    {
        const float rad = MathF.PI / 180;
        var home = default(OrbitAngles);
        var right = home.Drag(540, 0, 1080, true);
        if (right != home.Drag(720, 0, 1440, true) || right.Drag(-540, 0, 1080, true) != home
            || home.Drag(2160, 0, 1080, true) != home || home.Drag(float.NaN, 1, 100, true) != home
            || home.Drag(30, 40, 0, true) != home || home.Drag(0, 1080, 1080, true).Pitch + NativeFrame.Pitch != 86
            || home.Drag(0, -1080, 1080, true).Pitch + NativeFrame.Pitch != -38
            || home.Drag(0, 1080, 1080, false).Pitch != 84 || home.Drag(0, -1080, 1080, false).Pitch != -84
            || Vector3.Transform(-Vector3.UnitZ, right.Rotation(true)).X <= .69f)
            throw new InvalidDataException("Camera drag direction, wrap, pitch clamp or scaling");

        float target = OrbitFrame.Scroll(0, 1f, 2);
        if (target != .8f || OrbitFrame.Scroll(target, 1.5f, -1) != 1.6f
            || OrbitFrame.Scroll(target, 1, 1) != .7f || OrbitFrame.Scroll(0, 1, .5f) != .95f
            || OrbitFrame.Scroll(target, 1, float.NaN) != target || OrbitFrame.Scroll(0, 1, 0) != 0
            || OrbitFrame.Scroll(0, 1, 120) != .6f || OrbitFrame.Scroll(.65f, .85f, 4) != .45f
            || OrbitFrame.Scroll(2.65f, 2.65f, -1) != 2.7f)
            throw new InvalidDataException("Wheel direction, fractional input, accumulation, reversal or travel limits");
        float distance = OrbitFrame.Distance(.6f, 1.8f, 1, 0);
        if (distance != 1.8f || OrbitFrame.Distance(2, .6f, distance, .1f) != 2)
            throw new InvalidDataException("Unsafe orbit retreat");
        for (int i = 0; i < 60; i++)
        {
            float next = OrbitFrame.Distance(.6f, .45f, distance, 1f / 60);
            if (next < .6f || next > distance) throw new InvalidDataException("Unstable orbit easing");
            distance = next;
        }
        if (distance != .6f) throw new InvalidDataException("Orbit did not settle");

        var body = new PartBox(new(.03f, .04f, 0), new(.58f, 0, 0), new(0, .125f, 0), new(0, 0, .04f));
        var optic = new PartBox(new(.12f, .21f, .06f), new(.08f, 0, .02f), new(0, .04f, 0), new(-.01f, 0, .03f));
        var parts = new List<PartBox> { body, optic };
        var frame = new TabletopFrame(2, parts);
        var samples = new List<Vector3>();
        int cases = 0;
        foreach (bool desk in new[] { true, false })
        foreach (float aspect in new[] { 4f / 3, 16f / 9, 21f / 9, 32f / 9 })
        foreach (float near in new[] { .03f, .3f })
        foreach (float roll in new[] { -180f, -90f, 0, 55, 105 })
        {
            var pose = frame.Solve(roll, 22, aspect, near);
            var baseTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -NativeFrame.Pitch * rad);
            var pivot = desk ? Vector3.Transform(new Vector3(0, pose.height - TabletopFrame.FocusHeight,
                frame.CentreX - TabletopFrame.FocusX), baseTurn) : new Vector3(.03f, -.02f, 0);
            var turn = desk ? baseTurn * Quaternion.CreateFromYawPitchRoll(pose.swing * rad, pose.roll * rad, 0)
                : Quaternion.CreateFromYawPitchRoll(roll * rad, .3f, 0);
            var centre = desk ? frame.Centre : default;
            float fov = desk ? NativeFrame.FieldOfView(aspect) : 22;
            float slope = MathF.Tan(fov * rad / 2) * .94f;
            for (int azimuth = -180; azimuth < 180; azimuth += 15)
            foreach (float pitch in new[] { -84f, -46, -12, 0, 40 })
            {
                var view = new OrbitAngles(azimuth, pitch).Rotation(desk);
                float fit = OrbitFrame.Project(parts, centre, pivot, turn, view, fov, aspect, near, samples, out float close);
                if (samples.Count != parts.Count * 15 || !float.IsFinite(fit) || !(close >= .45f && close <= fit)
                    || (desk && pitch == 0 && azimuth == 0 && MathF.Abs(fit - pose.zoom) > 1e-5f))
                    throw new InvalidDataException("Incorrect orbit sampling or home projection");
                var forward = Vector3.Transform(Vector3.UnitZ, view);
                var up = Vector3.Transform(Vector3.UnitY, view);
                var across = Vector3.Transform(Vector3.UnitX, view);
                var axis = desk ? Vector3.Transform(Vector3.UnitY, baseTurn) : Vector3.UnitY;
                if (MathF.Abs(Vector3.Dot(forward, axis) + MathF.Sin((pitch + (desk ? NativeFrame.Pitch : 0)) * rad)) > 1e-5f
                    || MathF.Abs(Vector3.Dot(axis, across)) > 1e-5f)
                    throw new InvalidDataException("Unexpected camera roll or elevation");
                float nearest = samples.Min(p => Vector3.Dot(p, forward));
                if (MathF.Abs(close - MathF.Max(.45f, near + .015f - nearest)) > 1e-5f)
                    throw new InvalidDataException("Unexpected close-up limit");
                float manual = OrbitFrame.Distance(.45f, close, 0, 0);
                if (manual + nearest < near + .01499f || manual > fit + 1e-5f)
                    throw new InvalidDataException("Manual zoom crossed the near plane");
                foreach (var p in samples)
                {
                    float z = fit + Vector3.Dot(p, forward);
                    if (z < near + .01499f || MathF.Abs(Vector3.Dot(p, up)) > z * slope + 1e-5f
                        || MathF.Abs(Vector3.Dot(p, across)) > z * slope * aspect + 1e-5f)
                        throw new InvalidDataException("Orbit clipped a part");
                }
                cases++;
            }
        }
        Console.WriteLine($"PASS: {cases} camera poses, wheel steps and limits, drag, full framing, close-up clearance and easing");
    }

    private static void CheckSightLines(Dictionary<string, SightBounds[]> groups)
    {
        // 48982 bunker_2 in the desk-local frame. Include the previously faded
        // state to prove the exit margin cannot keep the table transparent.
        var desk = new SightBounds(new(-.6039f, -.894f, -.0161f), new(.6188f, 0, .6077f));
        var lamp = new SightBounds(new(-.6446f, -.0051f, .2705f), new(-.2452f, .4521f, .6664f));
        var target = new Vector3(0, TabletopFrame.Gap, .055f);
        var underneath = new Vector3(0, -.48f, -.15f);
        var behindLamp = new Vector3(-.87f, .67f, .87f);
        var normal = new Vector3(0, .78f, -.64f);
        bool Block(SightBounds box, Vector3 eye, bool active, bool table) => box.Blocks(
            new() { new SightLine(eye, target, .25f) }, Vector3.Min(eye, target), Vector3.Max(eye, target), active, table,
            table ? null : SightBounds.NativeLamp);
        bool AcrossLamp(float x, float y)
        {
            var a = new Vector3(x, y, .1f);
            var b = new Vector3(x, y, .72f);
            return lamp.Blocks(new() { new SightLine(a, b, .12f) }, a, b, true, false, SightBounds.NativeLamp);
        }
        if (!Block(desk, underneath, false, true) || Block(desk, normal, true, true)
            || !Block(lamp, behindLamp, false, false) || Block(lamp, normal, true, false)
            || AcrossLamp(-.42f, .12f) || !AcrossLamp(-.54f, .12f) || !AcrossLamp(-.42f, .02f)
            || Block(desk, behindLamp, false, true) || Block(lamp, underneath, false, false))
            throw new InvalidDataException("Native desk/lamp isolation or restoration");

        var sight = new SightLine(new(0, 0, -1), Vector3.Zero, .3f);
        if (sight.Hits(new(-1, -1, -.92f), new(1, 1, -.8f)) || sight.Hits(new(-1, -1, .01f), Vector3.One)
            || sight.Hits(new(.01f, -1, -.8f), Vector3.One) || !sight.Hits(new(-1, -1, -.5f), new(1, 1, -.5f))
            || !sight.Hits(new(-1, -1, -.9f), new(1, 1, -.65f)))
            throw new InvalidDataException("Sight line near plane, end point, parallel or flat surface");

        bool Bay(string name, Vector3 eye, Vector3 end)
        {
            var cells = groups[name];
            var bounds = new SightBounds(cells.Select(c => c.Min).Aggregate(Vector3.Min),
                cells.Select(c => c.Max).Aggregate(Vector3.Max));
            return bounds.Blocks(new() { new SightLine(eye, end, .15f) }, Vector3.Min(eye, end),
                Vector3.Max(eye, end), false, name.StartsWith("desk/"), cells);
        }
        var high = new Vector3(0, .2f, 0);
        var low = new Vector3(0, -.3f, 0);
        var lampEye = new Vector3(-1.49f, 1.14f, .06f);
        if (!Bay("desk/mat", low, high) || !Bay("desk/planks", low, high) || Bay("trays/steel", low, high)
            || !Bay("trays/steel", low - Vector3.UnitX * .975f, high - Vector3.UnitX * .975f)
            || !Bay("lamp/bulb", lampEye, high) || Bay("desk/rubber", lampEye, high)
            || Bay("lamp/enamel", normal, high) || Bay("wall/wall", normal, high)
            || !Bay("wall/wall", new(0, .2f, 1), high))
            throw new InvalidDataException("Grouped Bay 06 obstruction or false positive through a gap");
        Console.WriteLine("PASS: foreground desk, lamp, wall, tray gap, near and rear rejection, recovery at 1.5 mm");
    }

    private static void ExpectBadData(Stream data)
    {
        try
        {
            SceneBatch.Read(data).ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            return;
        }

        throw new InvalidDataException("Accepted a corrupt scene");
    }
}
