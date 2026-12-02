// Estudo comparativo Reação × OpenSeesPy: lado do Reação. Os mesmos casos de ../os_casos.py, com os mesmos dados.
// Uso: dotnet run -c Release -- <registro_el_centro_m_s2.txt> [saida.json] [--grandes] (lê os.json da pasta atual)
using System.Diagnostics;
using System.Text.Json;
using Reacao.Core.Model;
using Reacao.Solver;

var record = File.ReadAllText(args[0]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).ToArray();
var output = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : "reacao.json";
const double G = 1.0; // o registro já está em m/s² (pico 3,13 m/s² = 0,319 g)
var res = new Dictionary<string, object?>();

double Seconds(Stopwatch sw)
{
    var s = sw.Elapsed.TotalSeconds;
    sw.Restart();
    return s;
}

// --------------------------------------------------------------------------------------------------------------
// Grelha 3D (ver os_casos.py).
(StructuralModel Model, Func<int, int, int, int> Tag, List<NodalMass> Masses) Grid(int nb, int ns, bool lumped = false)
{
    var model = new StructuralModel();
    int Tag(int i, int j, int k) => 1 + i + (nb + 1) * (j + (nb + 1) * k);
    var masses = new List<NodalMass>();
    for (var k = 0; k <= ns; k++)
    {
        for (var j = 0; j <= nb; j++)
        {
            for (var i = 0; i <= nb; i++)
            {
                var n = model.AddNode(Tag(i, j, k), 6.0 * i, 6.0 * j, 3.0 * k);
                if (k == 0)
                {
                    model.AddSupport(Support.Fixed(n));
                }
                else if (!lumped || (i == 0 && j == 0))
                {
                    masses.Add(new NodalMass(n, 10) { X = 10, Y = 10, Z = lumped ? 0 : 10 });
                }
            }
        }
    }

    var section = new Section("grelha", 0.16, 0.002, 0.002, 0.004);
    var material = new Material("grelha", 2.5e7, 0, 1.0e7);
    var id = 0;
    void Bar(int a, int b) => model.AddMember(new Member(++id, model.GetNode(a), model.GetNode(b), section, material));
    for (var k = 0; k < ns; k++)
    {
        for (var j = 0; j <= nb; j++)
        {
            for (var i = 0; i <= nb; i++)
            {
                Bar(Tag(i, j, k), Tag(i, j, k + 1));
            }
        }
    }

    for (var k = 1; k <= ns; k++)
    {
        for (var j = 0; j <= nb; j++)
        {
            for (var i = 0; i < nb; i++)
            {
                Bar(Tag(i, j, k), Tag(i + 1, j, k));
            }
        }

        for (var j = 0; j < nb; j++)
        {
            for (var i = 0; i <= nb; i++)
            {
                Bar(Tag(i, j, k), Tag(i, j + 1, k));
            }
        }
    }

    return (model, Tag, masses);
}

void CaseGrid(int nb, int ns, int modes = 12, bool lumped = false)
{
    var key = $"grelha_{nb}x{nb}x{ns}" + (lumped ? "_concentrada" : string.Empty);
    var sw = Stopwatch.StartNew();
    var (model, tag, masses) = Grid(nb, ns, lumped);
    var r = new Dictionary<string, object?> { ["gl"] = 6 * (nb + 1) * (nb + 1) * ns, ["montagem"] = Seconds(sw) };
    var load = new LoadCase("H");
    for (var j = 0; j <= nb; j++)
    {
        for (var i = 0; i <= nb; i++)
        {
            load.Add(new NodalLoad(model.GetNode(tag(i, j, ns)), Fx: 1));
        }
    }

    var s = LinearStaticAnalysis.Run(model, load);
    r["estatico"] = Seconds(sw);
    r["ux_topo"] = s.Displacement(tag(0, 0, ns)).Ux;
    r["my_base"] = s.Reaction(tag(0, 0, 0)).My;
    try
    {
        var m = ModalAnalysis.Run(model, modes, new ModalOptions { NodalMasses = masses, MaterialMass = false });
        r["modal"] = Seconds(sw);
        r["periodos"] = m.Modes.Select(x => x.Period).ToArray();
    }
    catch (Exception ex)
    {
        r["modal"] = null;
        r["erro_modal"] = $"{ex.Message} ({Seconds(sw):F1} s)";
    }

    res[key] = r;
    Console.WriteLine($"{key}: {JsonSerializer.Serialize(r.Where(p => p.Key != "periodos").ToDictionary(p => p.Key, p => p.Value))}");
}

void CaseGridHistory(double a0, double a1, int nb = 5, int ns = 20, int steps = 1500)
{
    var (model, tag, masses) = Grid(nb, ns);
    var sw = Stopwatch.StartNew();
    var h = TimeHistoryAnalysis.RunDirect(
        model,
        new TimeHistoryOptions
        {
            TimeStep = 0.01,
            Duration = steps * 0.01,
            GroundAcceleration = TimeFunction.Uniform(0.01, record.Select(a => G * a).ToArray()),
            MassProportional = a0,
            StiffnessProportional = a1,
        },
        new ModalOptions { NodalMasses = masses, MaterialMass = false });
    var t = Seconds(sw);
    var u = h.History(x => x.Displacement(tag(0, 0, ns)).Ux).Skip(1).Take(steps).ToArray();
    res["historico_grelha"] = new Dictionary<string, object?> { ["tempo"] = t, ["ux_topo"] = u };
    Console.WriteLine($"historico_grelha {t:F2}s pico {u.Max(Math.Abs):E4}");
}

// --------------------------------------------------------------------------------------------------------------
// Pilar em balanço com P = 0,5·Pcr e H = 10: P-Delta, flambagem e grandes deslocamentos.
const double colL = 6.0, colE = 2.0e8, colA = 0.01, colI = 1.0e-4;
var pcr = Math.PI * Math.PI * colE * colI / (4 * colL * colL);

(StructuralModel Model, Node Top) Column(int n, double length = colL, double area = colA, double e = colE, double inertia = colI, bool vertical = true)
{
    var model = StructuralModel.Plane();
    var section = Section.Plane("pilar", area, inertia);
    var material = new Material("aço", e);
    var nodes = Enumerable.Range(0, n + 1)
        .Select(k => vertical ? model.AddPlaneNode(k + 1, 0, length * k / n) : model.AddPlaneNode(k + 1, length * k / n, 0))
        .ToArray();
    for (var k = 0; k < n; k++)
    {
        model.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, material));
    }

    model.AddSupport(Support.Fixed(nodes[0]));
    return (model, nodes[^1]);
}

void CasePDelta()
{
    var outp = new Dictionary<string, object?>();
    foreach (var n in new[] { 1, 2, 4, 8 })
    {
        var (model, top) = Column(n);
        var load = new LoadCase("P").Add(new NodalLoad(top, Fx: 10, Fz: -0.5 * pcr));
        var r = PDeltaAnalysis.Run(model, load);
        var b = BucklingAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(top, Fz: -1)), 1);
        var large = LargeDisplacementAnalysis.Run(model, load, steps: 10, tolerance: 1e-12)[^1];
        outp[$"PDelta_{n}"] = new { ux = r.Displacement(top.Id).Ux, m_base = r.Reaction(1).My, pcr = b.Modes[0].Factor, ux_grandes = large.Displacements[top.Id].Ux };
    }

    res["pdelta"] = outp;
    Console.WriteLine($"pdelta {JsonSerializer.Serialize(outp)}");
}

void CaseLarge()
{
    var outp = new Dictionary<string, object?>();
    foreach (var (name, moment, force) in new[] { ("momento", 2 * Math.PI, 0.0), ("forca", 0.0, -2.0) })
    {
        foreach (var n in new[] { 4, 8, 16, 32 })
        {
            var (model, tip) = Column(n, length: 1, area: 1e4, e: 1, inertia: 1, vertical: false);
            // No plano XZ do Reação o giro positivo em torno de Y é o oposto do giro em torno de Z do OpenSees no
            // plano XY; a força vertical é Fz.
            var load = new LoadCase("ponta").Add(new NodalLoad(tip, Fz: force, My: -moment));
            foreach (var tolerance in new[] { 1e-12, 1e-9 })
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    var last = LargeDisplacementAnalysis.Run(model, load, steps: 40, tolerance: tolerance, maxIterations: 100)[^1];
                    outp[$"{name}_{n}_tol{tolerance:0e0}"] = new { ux = last.Displacements[tip.Id].Ux, uy = last.Displacements[tip.Id].Uz, tempo = Seconds(sw), ok = 0 };
                }
                catch (Exception ex)
                {
                    outp[$"{name}_{n}_tol{tolerance:0e0}"] = new { erro = ex.Message, tempo = Seconds(sw), ok = -1 };
                }
            }
        }
    }

    res["grandes"] = outp;
    Console.WriteLine($"grandes {JsonSerializer.Serialize(outp)}");
}

// --------------------------------------------------------------------------------------------------------------
// Oscilador bilinear sob El Centro (ver os_casos.py).
void CaseSdof()
{
    var model = StructuralModel.Plane();
    var n1 = model.AddPlaneNode(1, 0, 0);
    var n2 = model.AddPlaneNode(2, 1, 0);
    model.AddMember(new Member(1, n1, n2, Section.Plane("fio", 1, 1), new Material("fio", 1e-9), MemberBehavior.Truss));
    model.AddSupport(Support.Fixed(n1));
    model.AddSupport(new Support(n2, new[] { false, true, true, true, true, true }));
    var link = new NonlinearLink(n1, n2, new Vector3(1, 0, 0), LinkLaw.Plastic(400, 4, 0.02));
    var sw = Stopwatch.StartNew();
    var h = NonlinearLinkAnalysis.RunTimeHistory(
        model,
        new TimeHistoryOptions
        {
            TimeStep = 0.01,
            Duration = 20,
            GroundAcceleration = TimeFunction.Uniform(0.01, record.Select(a => G * a).ToArray()),
            MassProportional = 2 * 0.02 * Math.Sqrt(400),
        },
        new[] { link },
        new ModalOptions { NodalMasses = new[] { new NodalMass(n2, 1) { X = 1, Y = 0, Z = 0 } }, MaterialMass = false },
        tolerance: 1e-12);
    var t = Seconds(sw);
    var u = h.Displacement(n2, 0).Skip(1).Take(2000).ToArray();
    var f = h.LinkForces[0].Skip(1).Take(2000).ToArray();
    res["oscilador"] = new Dictionary<string, object?> { ["u"] = u, ["f"] = f, ["tempo"] = t };
    Console.WriteLine($"oscilador {u.Max(Math.Abs):E4} {f.Max(Math.Abs):E4} {t:F3}s");
}

// --------------------------------------------------------------------------------------------------------------
// Pushover com fibras (ver os_casos.py).
void CasePushover()
{
    const double b = 0.40, h = 0.60, l = 3.0, fc = 30.0e3, fy = 500.0e3;
    var bar = Math.PI * 0.025 * 0.025 / 4;
    var outp = new Dictionary<string, object?>();
    foreach (var (name, concrete) in new[] { ("concreto", true), ("aco", false) })
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, l);
        var member = model.AddMember(new Member(1, n1, n2, Section.Plane("pilar", b * h, b * h * h * h / 12), new Material("c", 2.5e7)));
        model.AddSupport(Support.Fixed(n1));
        var steel = UniaxialMaterial.ElasticPlastic(2.0e8, fy, 0.01);
        var layers = 60;
        var fibers = new List<Fiber>();
        for (var k = 0; k < layers; k++)
        {
            var z = -h / 2 + (k + 0.5) * h / layers;
            fibers.Add(new Fiber(z, b * h / layers, concrete ? UniaxialMaterial.Concrete(fc, 0.002, 0.0035) : steel));
        }

        if (concrete)
        {
            fibers.Add(new Fiber(-h / 2 + 0.05, 4 * bar, steel));
            fibers.Add(new Fiber(h / 2 - 0.05, 4 * bar, steel));
        }

        var sw = Stopwatch.StartNew();
        var steps = FiberFrameAnalysis.Run(
            model,
            new LoadCase("H").Add(new NodalLoad(n2, Fx: 1)),
            new Dictionary<Member, FiberSection> { [member] = new FiberSection(fibers) },
            new FiberFrameOptions
            {
                ForceBased = true,
                IntegrationPoints = 5,
                Divisions = 1,
                Steps = 60,
                ControlNode = n2,
                ControlComponent = 0,
                TargetDisplacement = 0.03 * l,
                Tolerance = 1e-10,
                MaxIterations = 100,
            });
        var t = Seconds(sw);
        var curve = steps.Skip(1).Select(s => new[] { s.Displacements[2].Ux, -s.Reactions[1].Fx }).ToArray();
        outp[name] = new { curva = curve, tempo = t };
    }

    res["pushover"] = outp;
    Console.WriteLine("pushover ok");
}

// --------------------------------------------------------------------------------------------------------------
// Placa quadrada simplesmente apoiada (ver os_casos.py).
void CasePlate()
{
    const double a = 4.0, t = 0.10, e = 2.5e7, nu = 0.2, q = 10.0;
    var outp = new Dictionary<string, object?>();
    foreach (var n in new[] { 8, 16, 32 })
    {
        var model = new StructuralModel();
        var material = new Material("concreto", e, 0, e / (2 * (1 + nu)));
        var mesh = Reacao.Core.Meshing.PanelMesher.Quadrilateral(
            model, new Vector3(0, 0, 0), new Vector3(a, 0, 0), new Vector3(a, a, 0), new Vector3(0, a, 0), n, n,
            new Reacao.Core.Meshing.PanelProperties(t, material));
        for (var j = 0; j <= n; j++)
        {
            for (var i = 0; i <= n; i++)
            {
                var node = mesh.Grid[i, j]!;
                var edge = i == 0 || i == n || j == 0 || j == n;
                var restraint = new[] { i == 0 && j == 0, (i == 0 || i == n) && j == 0, edge, false, false, true };
                if (restraint.Any(x => x))
                {
                    model.AddSupport(new Support(node, restraint));
                }
            }
        }

        var load = new LoadCase("q");
        foreach (var shell in mesh.Shells)
        {
            load.Add(new ShellPressure(shell, -q, ShellLoadDirection.GlobalZ));
        }

        var sw = Stopwatch.StartNew();
        var r = LinearStaticAnalysis.Run(model, load);
        outp[n.ToString()] = new { w = r.Displacement(mesh.Grid[n / 2, n / 2]!.Id).Uz, tempo = Seconds(sw) };
    }

    res["placa"] = outp;
    Console.WriteLine($"placa {JsonSerializer.Serialize(outp)}");
}

if (args.Contains("--historico"))
{
    CaseSdof();
    using (var os = JsonDocument.Parse(File.ReadAllText("os.json")))
    {
        var hg = os.RootElement.GetProperty("historico_grelha");
        CaseGridHistory(hg.GetProperty("a0").GetDouble(), hg.GetProperty("a1").GetDouble());
    }

    File.WriteAllText(output, JsonSerializer.Serialize(res));
    return;
}

if (args.Contains("--placa"))
{
    CasePlate();
    File.WriteAllText(output, JsonSerializer.Serialize(res));
    return;
}

if (args.Contains("--grandes"))
{
    // Só as grelhas grandes, para juntar a uma rodada sem a opção.
    foreach (var (nb, ns) in new[] { (12, 40), (16, 50) })
    {
        CaseGrid(nb, ns);
    }

    File.WriteAllText(output, JsonSerializer.Serialize(res));
    return;
}

CasePlate();
CasePDelta();
CaseLarge();
CaseSdof();
CasePushover();
using (var os = JsonDocument.Parse(File.ReadAllText("os.json")))
{
    var hg = os.RootElement.GetProperty("historico_grelha");
    CaseGridHistory(hg.GetProperty("a0").GetDouble(), hg.GetProperty("a1").GetDouble());
}

foreach (var (nb, ns) in new[] { (3, 10), (5, 20), (8, 30) })
{
    CaseGrid(nb, ns);
}

foreach (var (nb, ns) in new[] { (5, 20), (8, 30) })
{
    CaseGrid(nb, ns, modes: 3 * ns / 2, lumped: true);
}

File.WriteAllText(output, JsonSerializer.Serialize(res));
