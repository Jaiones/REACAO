using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Stability;
using Reacao.Codes.Design;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// O prédio de <see cref="EdificioAraujoTests"/> modelado inteiro e calculado pelo caminho do usuário: J. M. de Araújo, <i>Projeto
/// Estrutural de Edifícios de Concreto Armado</i>, 4. ed., Editora Dunas, 2021. Formas da fig. 1.3.4 (p. 11), cargas dos cap. 3 e 5
/// (p. 38 a 75). Nós nos eixos das vigas: a excentricidade dos pilares fica fora.
/// </summary>
public sealed class EdificioAraujoInteiroTests(ITestOutputHelper output)
{
    // Eixos em cm; o prédio é simétrico em y (em torno de 995).
    private static readonly (string Name, double X, double Y, double Bx, double By)[] Half =
    [
        ("P1", 250, 1840, .5, .2), ("P2", 690, 1840, .5, .2), ("P3", 1078, 1840, .5, .2), ("P4", 250, 1550, .5, .2), ("P5", 690, 1550, .5, .2),
        ("P6", 1078, 1550, .5, .2), ("P7", 1218, 1395, .2, .2), ("P8", 250, 1126, .2, .7), ("P9", 690, 1126, .7, .2), ("P10", 1078, 1126, .2, .7),
    ];

    // Viga: (x1, y1, x2, y2, bw, h, parede kN/m), na metade de cima.
    private static readonly (double X1, double Y1, double X2, double Y2, double B, double H, double Wall)[] Beams =
    [
        (110, 1840, 250, 1840, .12, .4, 1.95), (250, 1840, 690, 1840, .2, .6, 7.48), (690, 1840, 1078, 1840, .2, .6, 7.48), (1078, 1840, 1218, 1840, .12, .4, 1.95),
        (110, 1550, 250, 1550, .12, .4, 1.95), (250, 1550, 690, 1550, .12, .4, 3.87), (690, 1550, 1078, 1550, .12, .4, 4.80), (1078, 1550, 1218, 1550, .12, .4, 1.95),
        (1078, 1395, 1218, 1395, .12, .4, 4.80),
        (110, 1126, 250, 1126, .12, .4, 4.80), (250, 1126, 450, 1126, .2, .6, 4.29), (450, 1126, 690, 1126, .2, .6, 2.75), (690, 1126, 736.5, 1126, .2, .6, 5.94), (736.5, 1126, 1078, 1126, .2, .6, 5.94),
        (1078, 1126, 1218, 1126, .12, .4, 4.80), (110, 1095, 250, 1095, .12, .4, 4.80), (1078, 1095, 1218, 1095, .12, .4, 4.80),
        (110, 1095, 110, 1126, .12, .4, 1.95), (110, 1126, 110, 1550, .12, .4, 1.95), (110, 1550, 110, 1840, .12, .4, 1.95),
        (250, 1095, 250, 1126, .2, .6, 3.71), (250, 1126, 250, 1550, .2, .6, 4.90), (250, 1550, 250, 1840, .2, .6, 3.71),
        (690, 1126, 690, 1550, .12, .4, 2.68), (690, 1550, 690, 1840, .12, .4, 3.67),
        (1078, 1095, 1078, 1126, .2, .6, 3.90), (1078, 1126, 1078, 1395, .2, .6, 4.90), (1078, 1395, 1078, 1550, .2, .6, 4.90), (1078, 1550, 1078, 1840, .2, .6, 3.71),
        (1218, 1095, 1218, 1126, .12, .4, 3.77), (1218, 1126, 1218, 1395, .12, .4, 3.77), (1218, 1550, 1218, 1840, .12, .4, 1.95),
    ];

    // Vigas do miolo, que cruzam o eixo de simetria (y1 e y2 sem espelho).
    private static readonly (double X1, double Y1, double X2, double Y2, double B, double H, double Wall)[] Core =
    [
        (250, 895, 250, 1055, .2, .6, 7.48), (250, 1055, 250, 1095, .2, .6, 7.48), (1078, 895, 1078, 1095, .2, .6, 3.90),
        (450, 864, 450, 1055, .12, .6, 4.49), (450, 1055, 450, 1126, .12, .6, 4.49), (736.5, 864, 736.5, 1126, .12, .4, 0), (250, 1055, 450, 1055, .12, .4, 4.80),
    ];

    private static readonly (string Name, string Mirror, double X1, double Y1, double X2, double Y2, double G, double Q)[] Slabs =
    [
        ("L201", "L214", 110, 1550, 250, 1840, 3.30, 2.5), ("L202", "L215", 250, 1550, 690, 1840, 3.93, 1.5), ("L203", "L216", 690, 1550, 1078, 1840, 3.30, 1.5),
        ("L204", "L217", 1078, 1550, 1218, 1840, 3.30, 2.5), ("L205", "L210", 110, 1126, 250, 1550, 3.30, 2.5), ("L206", "L211", 250, 1126, 690, 1550, 3.30, 1.5),
        ("L207", "L212", 690, 1126, 1078, 1550, 4.73, 1.5), ("L208", "L213", 1078, 1126, 1218, 1395, 3.30, 2.0),
    ];

    // Outro apoio da escada: viga do patamar entre P10 e P13 (15,43 kN/m, p. 65, mais o peso dela).
    private const double StairLanding = 15.43 * 2.62 / 2 + 1.6;

    private static (double X1, double Y1, double X2, double Y2, double B, double H, double Wall) Mirror((double X1, double Y1, double X2, double Y2, double B, double H, double Wall) b) =>
        b with { Y1 = 1990 - b.Y1, Y2 = 1990 - b.Y2 };

    private static StructuralModel Building(int floors, double mesh)
    {
        var m = new StructuralModel();
        var c25 = Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial();
        var (g, q) = (new LoadCase("G") { Nature = LoadNature.Permanent }, new LoadCase("Q") { Nature = LoadNature.Variable });
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        var nodes = new Dictionary<(int, int, int), Node>();
        Node At(double x, double y, int level) => nodes.TryGetValue(((int)(10 * x), (int)(10 * y), level), out var n) ? n
            : nodes[((int)(10 * x), (int)(10 * y), level)] = m.AddNode(nodes.Count + 1, x / 100, y / 100, level == 0 ? 0.45 : 0.55 + 2.8 * level);
        var member = 10000; // pilares: 100·pavimento + ordem em columns
        var columns = Half.Concat(Half.Select((c, i) => c with { Name = $"P{new[] { 18, 19, 20, 15, 16, 17, 14, 11, 12, 13 }[i]}", Y = 1990 - c.Y })).ToList();
        foreach (var c in columns)
            m.AddSupport(Support.Fixed(At(c.X, c.Y, 0)));
        for (var k = 1; k <= floors; k++)
        {
            foreach (var (c, i) in columns.Select((c, i) => (c, i + 1)))
            {
                var section = new RectangleSection(c.By, c.Bx).ToCoreSection(); // altura da seção no x global
                m.AddMember(new Member(100 * k + i, At(c.X, c.Y, k - 1), At(c.X, c.Y, k), section, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
                g.Add(new NodalLoad(At(c.X, c.Y, k), Fz: -25 * c.Bx * c.By * 2.8));
            }

            foreach (var b in Beams.Concat(Beams.Select(Mirror)).Concat(Core))
            {
                var beam = new Member(++member, At(b.X1, b.Y1, k), At(b.X2, b.Y2, k), new RectangleSection(b.B, b.H).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } };
                m.AddMember(beam);
                g.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -b.Wall - 25 * b.B * b.H));
                if (b is { X1: 110 or 1218, X2: 110 or 1218 } && (b.Y1, b.Y2) is not ((1126, 1395) or (864, 595)) || b.X1 == 736.5 && b.X2 == 736.5)
                {
                    var stair = b.X1 == 736.5; // escada na V228 (p. 65 e 76); nas bordas das sacadas, 2 kN/m de sobrecarga no guarda-corpo
                    g.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, stair ? -12.6 : 0));
                    q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, stair ? -7.6 : -2));
                }
            }

            foreach (var y in new[] { 1126, 864 })
                g.Add(new NodalLoad(At(1078, y, k), Fz: -StairLanding));
            var plate = 100 * k;
            foreach (var s in Slabs.SelectMany(s => new[] { s, s with { Name = s.Mirror, Y1 = 1990 - s.Y2, Y2 = 1990 - s.Y1 } }).Append(("L209", "", 450, 864, 736.5, 1126, 5.10, 3.0)))
            {
                var z = 0.55 + 2.8 * k;
                Vector3 V(double x, double y) => new(x / 100, y / 100, z);
                m.SetPlate(new Plate(++plate, [V(s.Item3, s.Item4), V(s.Item5, s.Item4), V(s.Item5, s.Item6), V(s.Item3, s.Item6)], 0.10, c25, mesh) { Name = $"{s.Item1}-{k}", LocalAxisX = new Vector3(1, 0, 0) });
                g.Add(new PlatePressure(plate, -s.Item7));
                q.Add(new PlatePressure(plate, -s.Item8));
            }
        }

        // Forças de arrasto da tabela 6.2.1 (p. 122).
        double[] fx = [40.18, 47.68, 52.73, 56.64, 59.87, 62.66, 65.11, 67.32, 77.17], fy = [21.78, 25.84, 28.57, 30.69, 32.45, 33.96, 35.29, 36.48, 81.23];
        foreach (var (name, f) in new[] { ("VX", fx), ("VY", fy) })
        {
            var lc = new LoadCase(name) { Nature = LoadNature.Wind };
            for (var k = 1; k <= floors; k++)
                foreach (var c in columns)
                    lc.Add(new NodalLoad(At(c.X, c.Y, k), Fx: name == "VX" ? f[k - 1] / 20 : 0, Fy: name == "VY" ? f[k - 1] / 20 : 0));
            m.AddLoadCase(lc);
            m.AddCombination(new LoadCombination("ELU " + name, [(g, 1.4), (q, 1.4), (lc, 0.84)]) { Kind = CombinationKind.UltimateNormal });
            m.AddCombination(new LoadCombination("ELU 1,4" + name, [(g, 1.4), (q, 0.7), (lc, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        }

        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("SERV", [(g, 1), (q, 1)]) { Kind = CombinationKind.ServiceRare });
        m.AddCombination(new LoadCombination("QP", [(g, 1), (q, 0.3)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(g, 1), (q, 0.4)]) { Kind = CombinationKind.ServiceFrequent });
        m.SetDesignCriterion(new DesignCriterion("Concreto", c25.Kind, new MemberDesign())
        {
            Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.Exposure] = "1", [ConcreteCriteriaKeys.SlabCover] = "0.02", [ConcreteCriteriaKeys.Cover] = "0.025" },
        });
        return m;
    }

    // Por pavimento-tipo, da tabela 8.1.2 (p. 188): diferença entre o térreo e o 8º pavimento, dividida por 7 lances.
    private static readonly double[] PerFloor = [67, 76.75, 66.5, 170.6, 118.9, 129.9, 18, 145.4, 139.9, 137];

    /// <summary>
    /// Prédio com vigas, pilares e lajes ligados. A carga total é a do livro; a divisão entre os pilares muda porque lá cada viga
    /// é calculada sozinha sobre apoios fixos, inclusive nas pontas dos balanços (P4 recebe mais e P1 menos).
    /// </summary>
    [Fact]
    public void Predio_inteiro()
    {
        var d = ModelBridge.FromModel(Building(9, 0.5));
        d = ConcreteSettingsEdits.SetPhysicalNonlinearity(true).Apply(ConcreteSettingsEdits.SetReducedBeamTorsion(true).Apply(d));
        var set = LinearStaticAnalysis.Calculate(d);
        Assert.Empty(set.Messages.Where(x => x.Severity != MessageSeverity.Note && x.Code != "CLASSE_PADRAO").Select(x => x.Text)); // G e Q do livro sem classe: o aviso é esperado
        var m = ModelBridge.ToModel(d);

        var service = set.States.Single(x => x.Name == "SERV").State!;
        double N(int column, int floor) => -service.InternalForcesAt(100 * floor + column, 0.1).N;
        var floors = Enumerable.Range(1, 10).Select(i => N(i, 1) - N(i, 2)).ToArray();
        for (var i = 0; i < 10; i++)
        {
            output.WriteLine($"{Half[i].Name}: livro {PerFloor[i]:0.0} | Reação {floors[i]:0.0} kN por pavimento");
            Assert.InRange(floors[i] / PerFloor[i], 0.83, 1.12);
        }

        Assert.Equal(1, floors.Sum() / PerFloor.Sum(), 0.002);

        // γz do livro com 0,5 nas vigas e 0,9 nos pilares: 1,08 e 1,07 (cap. 6).
        foreach (var (axis, name, published) in new[] { (0, "ELU VX", 1.08), (1, "ELU VY", 1.07) })
        {
            var input = StoreyBuilder.Build(set.Model!, set.States.Single(x => x.Name == name).State!, axis)!;
            var gammaZ = GlobalStability.GammaZ(input.Storeys).GammaZ;
            output.WriteLine($"γz {name}: livro {published} | Reação {gammaZ:0.000}");
            Assert.Equal(published, gammaZ, 0.015);
        }

        // Como no livro, todas as peças passam com as seções dele, e as lajes não fissuram na quase permanente.
        Assert.All(SlabChecks.Flexure(m, set), r => Assert.Null(r.Error));
        var slabs = SlabChecks.Serviceability(m, set);
        Assert.All(slabs, r => Assert.True(r.Ok, $"{r.Name}: {r.Error} {r.Deflection}"));

        // A sacada L201 desce com as vigas em balanço de 1,40 m que a levam, fissuradas no apoio: vale o dobro do balanço.
        Assert.All(slabs.Where(r => r.Name.StartsWith("L201-")), r => Assert.Equal(2.8 / 250, r.DeflectionLimit, 1e-6));
        Assert.All(new ConcreteMemberDesigner().Check(m, new ResultDesignForces(set)), c => Assert.Equal(CheckStatus.Ok, c.Status));
    }

    /// <summary>Só as vigas do pavimento, sobre apoios fixos, com as cargas do livro (fig. 5.1.3): a divisão chega perto da dele.</summary>
    [Fact]
    public void Grelha_do_pavimento()
    {
        double[] half = [5.18, 15.61, 14.7, 5.18, 7.21, 15.49, 16.41, 5.18, 7.99, 8.03, 12.58, 16.77, 15.13, 15.13, 7.99, 6, 6, 3.15, 8.53, 8.24, 10.48, 16.43, 13.99, 15.56, 12.72, 6.9, 17.05, 14.43, 13.46, 4.97, 7.59, 8.24];
        double[] core = [10.48, 10.48, 6.9, 11.73, 11.73, 26.88, 6];
        var m = new StructuralModel();
        var c25 = new Material("C25", 24150e3, 0, 24150e3 / 2.4);
        var g = new LoadCase("G");
        var nodes = new Dictionary<(double, double), Node>();
        Node At(double x, double y) => nodes.TryGetValue((x, y), out var n) ? n : nodes[(x, y)] = m.AddNode(nodes.Count + 1, x / 100, y / 100, 0);
        foreach (var ((b, p), i) in Beams.Zip(half).Concat(Beams.Select(Mirror).Zip(half)).Concat(Core.Zip(core)).Select((v, i) => (v, i + 1)))
        {
            m.AddMember(new Member(i, At(b.X1, b.Y1), At(b.X2, b.Y2), new RectangleSection(b.B, b.H).ToCoreSection(), c25).WithModifiers(new StiffnessModifiers(Torsion: 1e-6)));
            g.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -p));
        }

        foreach (var (x, y) in Half.Select(c => (c.X, c.Y)).Append((250, 1095)).Append((1078, 1095)).SelectMany(c => new[] { c, (c.Item1, 1990 - c.Item2) }))
            m.AddSupport(new Support(At(x, y), [true, true, true, false, false, true]));
        var r = LinearStaticAnalysis.Run(m, g);
        var total = 0.0;
        for (var i = 0; i < 10; i++)
        {
            var c = Half[i];
            var v = r.Reaction(At(c.X, c.Y).Id).Fz + 70 * c.Bx * c.By + (i is 7 or 9 ? r.Reaction(At(c.X, 1095).Id).Fz : 0) + (i == 9 ? StairLanding : 0);
            output.WriteLine($"{c.Name}: livro {PerFloor[i]:0.0} | grelha {v:0.0} kN por pavimento");
            Assert.InRange(v / PerFloor[i], 0.88, 1.10);
            total += v;
        }

        Assert.Equal(1, total / PerFloor.Sum(), 0.005);
    }

    /// <summary>Lajes isoladas, apoiadas nas quatro bordas: momentos da fig. 3.4.1 (p. 50) e flechas iniciais da tabela 3.3.1 (p. 45).</summary>
    [Theory]
    [InlineData("L202", 4.40, 2.90, 5.43, 1.93, 3.68, 4.38, 0.10)]
    [InlineData("L203", 3.88, 2.90, 4.80, 1.78, 2.76, 3.75, 0.07)]
    [InlineData("L206", 4.40, 4.24, 4.80, 3.86, 4.17, 3.75, 0)]
    [InlineData("L207", 3.88, 4.24, 6.23, 4.95, 4.22, 5.18, 0.25)]
    [InlineData("L209", 2.865, 2.62, 8.10, 2.50, 2.93, 6.00, 0.06)]
    public void Lajes_isoladas(string name, double lx, double ly, double p, double mx, double my, double quasiPermanent, double w)
    {
        var m = new StructuralModel();
        var c25 = new Material("C25", 27200e3, 0, 27200e3 / 2.4);
        var mesh = PanelMesher.Quadrilateral(m, new(0, 0, 0), new(lx, 0, 0), new(lx, ly, 0), new(0, ly, 0), 16, 16, new PanelProperties(0.10, c25));
        foreach (var n in Enumerable.Range(0, 4).SelectMany(mesh.Edge).DistinctBy(n => n.Id))
            m.AddSupport(new Support(n, [n.X == 0 && n.Y == 0, n.Y == 0, true, false, false, true]));
        var g = new LoadCase("p");
        foreach (var s in mesh.Shells)
            g.Add(new ShellPressure(s, -p, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, g);
        var center = mesh.Grid[8, 8]!.Id;
        var f = r.ShellAverageAtNode(center);
        var deflection = -100 * r.Displacement(center).Uz * quasiPermanent / p;
        output.WriteLine($"{name}: Mx livro {mx} | {f.Mx:0.00}; My livro {my} | {f.My:0.00}; flecha livro {w} | {deflection:0.000} cm");
        Assert.Equal(mx, f.Mx, 0.03 * mx);
        Assert.Equal(my, f.My, 0.03 * my);
        if (w > 0) Assert.Equal(w, deflection, 0.0085); // o livro publica com 2 casas e coeficientes de tabela
    }

    /// <summary>
    /// As lajes dentro do prédio com o apoio sem continuidade (formato 56, ADR 0279), como o livro as calcula: os momentos do meio
    /// voltam aos da fig. 3.4.1 (p. 50): a soma das duas direções fica até 7% acima, porque as vigas do prédio também descem.
    /// Contínuas com as vigas, a soma é a metade.
    /// </summary>
    [Fact]
    public void Lajes_apoiadas_no_predio()
    {
        (string Name, double Mx, double My)[] book = [("L202", 1.93, 3.68), ("L203", 1.78, 2.76), ("L206", 3.86, 4.17), ("L207", 4.95, 4.22), ("L209", 2.50, 2.93)];
        var d = ConcreteSettingsEdits.SetPhysicalNonlinearity(true).Apply(ConcreteSettingsEdits.SetReducedBeamTorsion(true).Apply(ModelBridge.FromModel(Building(1, 0.25))));
        Dictionary<string, (double Mx, double My)> Middle(ModelDocument document)
        {
            var set = LinearStaticAnalysis.Calculate(document);
            Assert.Empty(set.Messages.Where(x => x.Severity != MessageSeverity.Note && x.Code != "CLASSE_PADRAO").Select(x => x.Text)); // G e Q do livro sem classe: o aviso é esperado
            Assert.All(SlabChecks.Flexure(ModelBridge.ToModel(document), set), r => Assert.Null(r.Error));
            Assert.All(SlabChecks.Serviceability(ModelBridge.ToModel(document), set), r => Assert.Null(r.Error));
            var state = set.States.Single(x => x.Name == "SERV").State!;
            return document.Plates.Values.Where(p => p.Name!.EndsWith("-1", StringComparison.Ordinal)).ToDictionary(p => p.Name![..^2], p =>
            {
                var (x, y) = (p.Outline.Average(v => v.X), p.Outline.Average(v => v.Y));
                var f = set.Model!.Shells.Where(s => s.Id / AnalysisModel.PlateShellBlock == p.Id).Select(s => (C: s.LocalAxes().Center, F: state.Shell(s.Id)))
                    .MinBy(s => Math.Pow(s.C.X - x, 2) + Math.Pow(s.C.Y - y, 2)).F;
                return (Math.Abs(f.Mx), Math.Abs(f.My));
            });
        }

        var (continuous, hinged) = (Middle(d), Middle(ConcreteSettingsEdits.SetHingedSlabs(true).Apply(d)));
        foreach (var (name, mx, my) in book)
        {
            output.WriteLine($"{name}: Mx livro {mx:0.00} | apoiada {hinged[name].Mx:0.00} | contínua {continuous[name].Mx:0.00}; My livro {my:0.00} | {hinged[name].My:0.00} | {continuous[name].My:0.00}");
            Assert.InRange((hinged[name].Mx + hinged[name].My) / (mx + my), 1, 1.07);
            Assert.InRange((continuous[name].Mx + continuous[name].My) / (mx + my), 0.4, 0.6);
        }
    }

    /// <summary>Pressão dinâmica do vento, V0 45 m/s, categoria IV, classe B (p. 118 e 119).</summary>
    [Theory]
    [InlineData(14.05)]
    [InlineData(25.25)]
    public void Pressao_do_vento(double z)
    {
        var code = Reacao.Codes.Nbr.Nbr6123.Edition2023;
        var s2 = code.S2(Reacao.Codes.Nbr.TerrainCategory.IV, Reacao.Codes.Nbr.BuildingClass.B, z).Value;
        Assert.Equal(1, code.DynamicPressure(code.CharacteristicSpeed(45, 1, s2, 1.0)) / (0.6442 / 1.33 * Math.Pow(z, 0.25)), 0.005);
    }
}
