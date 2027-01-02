using Reacao.Codes.Seismic;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Lajes, paredes e radiers como o programa os calcula (placa do modelo → malha de cascas do <see cref="AnalysisModel"/>)
/// dentro de uma estrutura com pilares e vigas, contra o OpenSees.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class PlatesBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private static readonly Material Concrete = new("concreto", 28e6, 25, 28e6 / 2.4, 0, 2.5);
    private static readonly Section Column = new("pilar", 0.16, 2.13e-3, 2.13e-3, 3.6e-3, 0.133, 0.133);
    private static readonly Section Beam = new("viga", 0.10, 2.08e-3, 3.33e-4, 1.0e-3, 0.083, 0.083);
    private static readonly ModalRequest Modal = new(6, new ModalOptions { Mass = MassFormulation.Lumped });

    private static Vector3[] Box(double x0, double y0, double x1, double y1, double z) => new Vector3[] { new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z) };

    /// <summary>Pavimento de 8 × 6 m sobre quatro pilares de 3 m e vigas de borda, com a laje dada, sobrecarga e vento.</summary>
    internal static (StructuralModel Model, LoadCase Load) Floor(Func<Plate, Plate> slab)
    {
        var model = new StructuralModel();
        var top = Box(0, 0, 8, 6, 3).Select((p, i) => model.AddNode(i + 1, p.X, p.Y, p.Z)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            var foot = model.AddNode(i + 5, top[i].X, top[i].Y, 0);
            model.AddMember(new Member(i + 1, foot, top[i], Column, Concrete));
            model.AddSupport(Support.Fixed(foot));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], Beam, Concrete));
        }

        model.SetPlate(slab(new Plate(1, Box(0, 0, 8, 6, 3), 0.12, Concrete, 0.5)));
        model.AddLoadCase(new LoadCase("q", includeSelfWeight: true).Add(new PlatePressure(1, -5, ShellLoadDirection.GlobalZ)).Add(new NodalLoad(top[0], Fx: 30, Fy: 12)));
        var columns = model.AddLoadCase(new LoadCase("pilares"));
        foreach (var n in top)
        {
            columns.Add(new NodalLoad(n, Fx: 10, Fy: 5, Fz: -2000));
        }

        var analysis = AnalysisModel.Build(model).Model;
        return (analysis, analysis.LoadCases[0]);
    }

    [Theory]
    [InlineData("maciça")]
    [InlineData("nervurada nas duas direções")]
    [InlineData("nervurada numa direção")]
    [InlineData("torção reduzida")]
    [InlineData("alveolar")]
    [InlineData("fator de rigidez")]
    [InlineData("capitel e região maciça")]
    [InlineData("abertura")]
    [InlineData("rebaixo")]
    public async Task Laje(string kind)
    {
        var ribs = new SlabSystem(SlabType.Ribbed) { RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        var (model, load) = Floor(p => kind switch
        {
            "nervurada nas duas direções" => p with { Thickness = 0.30, System = ribs with { TwoWay = true } },
            "nervurada numa direção" => p with { Thickness = 0.30, System = ribs with { Direction = new Vector3(0, 1, 0) } },
            "torção reduzida" => p with { TwistFactor = 0.15 },
            "alveolar" => p with { Thickness = 0.20, System = new SlabSystem(SlabType.HollowCore) { Product = "painel", Direction = new Vector3(0, 1, 0), InertiaPerMeter = 5e-4, SelfWeight = 2.8, StripWidth = 1.0 } },
            "fator de rigidez" => p with { StiffnessFactor = 0.3 },
            "capitel e região maciça" => p with { Regions = new[] { new SlabRegion(SlabRegionKind.Solid, Box(0, 0, 2, 2, 3)) { Thickness = 0.2 }, new SlabRegion(SlabRegionKind.Drop, Box(3, 2, 5, 4, 3)) { Thickness = 0.25 } } },
            "abertura" => p with { Openings = new[] { Box(2, 2, 4, 5, 3) } },
            "rebaixo" => p with { Regions = new[] { new SlabRegion(SlabRegionKind.Recess, Box(3, 2, 5, 4, 3)) { Offset = -0.10 } } },
            _ => p,
        });
        // 1ª ordem e modal: só a diferença da casca (catálogo, "casca"), que aqui fica na rotação em torno da normal.
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, 1e-3);
        await AssertAgreesAsync(model, new[] { Modal }, 1e-4);

        // 2ª ordem com os pilares carregados. Com a carga na laje, o OpenSees acrescenta a membrana da laje fletida
        // (flecha não desprezível diante da espessura), que o P-Delta do Reação não tem (docs/limitacoes.md).
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(model.LoadCases[1], SecondOrder: true) }, 1e-3);
    }

    /// <summary>
    /// Placa livre aquecida, presa só contra o movimento de corpo rígido: cresce α·ΔT em todas as direções e curva α·g, sem reação
    /// (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 14). Malha distorcida, empenada ou de triângulos.
    /// </summary>
    [Theory]
    [InlineData(false, 0.0)]
    [InlineData(false, 0.1)]
    [InlineData(true, 0.0)]
    public async Task Placa_livre_aquecida(bool triangles, double warp)
    {
        const double heat = 30, gradient = 50, alpha = 1e-5;
        var hot = Concrete with { ThermalExpansion = alpha };
        var model = new StructuralModel();
        var n = new Node[3, 3];
        for (var i = 0; i < 9; i++)
        {
            var (x, y) = (i % 3, i / 3);
            var (px, py) = i == 4 ? (1.15, 0.9) : (x, y);
            n[x, y] = model.AddNode(i + 1, px, py, warp * x * y);
        }

        var id = 0;
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = (i % 2, i / 2);
            var q = new[] { n[x, y], n[x + 1, y], n[x + 1, y + 1], n[x, y + 1] };
            foreach (var nodes in triangles ? new[] { new[] { q[0], q[1], q[2] }, new[] { q[0], q[2], q[3] } } : new[] { q })
            {
                model.AddShell(triangles ? new ShellElement(++id, nodes[0], nodes[1], nodes[2], 0.2, hot) : new ShellElement(++id, nodes[0], nodes[1], nodes[2], nodes[3], 0.2, hot));
            }
        }

        // Isostática: nada impede a dilatação.
        model.AddSupport(Support.Pinned(n[0, 0]));
        model.AddSupport(new Support(n[2, 0], new[] { false, true, true, false, false, false }));
        model.AddSupport(Support.RollerZ(n[0, 2]));
        var uniform = model.AddLoadCase(new LoadCase("aquecida"));
        var curved = model.AddLoadCase(new LoadCase("gradiente"));
        foreach (var s in model.Shells)
        {
            uniform.Add(new ShellTemperature(s, heat));
            curved.Add(new ShellTemperature(s, 0, gradient));
        }

        var cases = warp == 0 ? new[] { uniform, curved } : [uniform];
        var (_, program, opensees) = await CompareAsync(model, cases.Select(c => (EngineAnalysis)new StaticAnalysis(c)).ToArray());
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        // O elemento plano aproxima a malha empenada: até 5% do maior deslocamento.
        var tolerance = warp == 0 ? 1e-9 : 3e-5;
        foreach (var engine in new[] { program, opensees.Results })
        {
            foreach (var node in model.Nodes)
            {
                var u = engine.Statics[0].Displacements[node.Id];
                Assert.Equal(alpha * heat * node.X, u.Ux, tolerance);
                Assert.Equal(alpha * heat * node.Y, u.Uy, tolerance);
                Assert.Equal(alpha * heat * node.Z, u.Uz, tolerance);
                if (warp == 0)
                {
                    var w = engine.Statics[1].Displacements[node.Id];
                    Assert.Equal(alpha * gradient * (node.X * (2 - node.X) + node.Y * (2 - node.Y)) / 2, w.Uz, 1e-9);
                    Assert.Equal(alpha * gradient * (node.X - 1), w.Ry, 1e-9);
                }
            }
        }
    }

    /// <summary>Laje do pavimento aquecida na média e na espessura: vigas e pilares impedem a dilatação.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Laje_aquecida(bool ribbed)
    {
        var ribs = new SlabSystem(SlabType.Ribbed) { RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05, TwoWay = true };
        var (model, _) = Floor(p => p with { Material = p.Material with { ThermalExpansion = 1e-5 }, Thickness = ribbed ? 0.30 : 0.12, System = ribbed ? ribs : null });
        var heat = model.AddLoadCase(new LoadCase("calor"));
        foreach (var s in model.Shells)
        {
            heat.Add(new ShellTemperature(s, 20, 40));
        }

        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(heat) }, 5e-3);
    }

    /// <summary>
    /// Chapa em balanço com momento na ponta que a curva em 90°: a ponta vai a x = L·sen θ/θ e z = L·(1 − cos θ)/θ, com θ = M·L/EI
    /// (elástica circular; Timoshenko e Gere, Mecânica dos sólidos, flexão pura).
    /// </summary>
    [Fact]
    public async Task Chapa_enrolada_em_grandes_deslocamentos()
    {
        const double length = 2, width = 0.25, t = 0.01, theta = Math.PI / 2;
        const int count = 16;
        var steel = new Material("aço", 200e6, 0, 100e6, 0, 0);
        var model = new StructuralModel();
        for (var i = 0; i <= count; i++)
        {
            for (var k = 0; k < 2; k++)
            {
                var node = model.AddNode(2 * i + k + 1, length * i / count, width * k, 0);
                if (i == 0)
                {
                    model.AddSupport(Support.Fixed(node));
                }
            }

            if (i > 0)
            {
                model.AddShell(new ShellElement(i, model.GetNode(2 * i - 1), model.GetNode(2 * i + 1), model.GetNode(2 * i + 2), model.GetNode(2 * i), t, steel));
            }
        }

        var moment = theta / length * 200e6 * width * t * t * t / 12;
        var load = model.AddLoadCase(new LoadCase("momento"));
        load.Add(new NodalLoad(model.GetNode(2 * count + 1), My: -moment / 2)).Add(new NodalLoad(model.GetNode(2 * count + 2), My: -moment / 2));
        var (_, program, opensees) = await CompareAsync(model, new EngineAnalysis[] { new LargeDisplacementRequest(load, 20) }, 2e-3);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        foreach (var engine in new[] { program, opensees.Results })
        {
            var tip = engine.Statics[0].Displacements[2 * count + 1];
            Assert.Equal(length * (Math.Sin(theta) / theta - 1), tip.Ux, 2e-3 * length);
            Assert.Equal(length * (1 - Math.Cos(theta)) / theta, tip.Uz, 2e-3 * length);
        }
    }

    /// <summary>Laje fina do pavimento com flecha maior que a espessura: o efeito de membrana está nos dois motores.</summary>
    [Fact]
    public async Task Laje_fina_em_grandes_deslocamentos()
    {
        var (model, load) = Floor(p => p with { Thickness = 0.06 });
        await AssertAgreesAsync(model, new EngineAnalysis[] { new LargeDisplacementRequest(load, 10) }, 1e-3);
    }

    /// <summary>
    /// Cargas dos formatos 60 a 62: parede em linha oblíqua à malha, escada entre a laje e o terreno e empuxo de água numa parede em
    /// balanço. Além de os programas concordarem, as reações do OpenSees somam as resultantes de mão.
    /// </summary>
    [Fact]
    public async Task Carga_em_linha_escada_e_empuxo()
    {
        const double wall = 9, water = 10, height = 3, width = 4;
        var stair = new StairRun(1, new(3, -3.4, 0), new(3, 1, 3), 1.2, 17, 0.12) { OnGround = true };
        var model = new StructuralModel();
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = (i is 1 or 2 ? 8.0 : 0, i > 1 ? 6.0 : 0);
            var (foot, head) = (model.AddNode(i + 1, x, y, 0), model.AddNode(i + 5, x, y, 3));
            model.AddMember(new Member(i + 1, foot, head, Column, Concrete));
            model.AddSupport(Support.Fixed(foot));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 5, model.GetNode(i + 5), model.GetNode((i + 1) % 4 + 5), Beam, Concrete));
        }

        model.SetPlate(new Plate(1, Box(0, 0, 8, 6, 3), 0.12, Concrete, 0.5));
        model.SetPlate(new Plate(2, new Vector3[] { new(20, 0, 0), new(20, width, 0), new(20, width, height), new(20, 0, height) }, 0.25, Concrete, 0.5) { Kind = PlateKind.Wall });
        model.Stairs = [stair];
        model.AddLoadCase(new LoadCase("linha").Add(new PlateLineLoad(1, new(1, 1.2, 3), new(6.3, 4.7, 3), -wall)));
        model.AddLoadCase(new LoadCase("escada").Add(new StairLoad(1, 1, 1)));
        model.AddLoadCase(new LoadCase("água").Add(new PlatePressure(2, 0, ShellLoadDirection.GlobalX) { Gradient = water, Surface = height }));
        var analysis = AnalysisModel.Build(model).Model;
        foreach (var n in analysis.Nodes.Where(n => n.X > 15 && n.Z == 0))
        {
            analysis.AddSupport(Support.Fixed(n));
        }

        var requests = analysis.LoadCases.Select(c => (EngineAnalysis)new StaticAnalysis(c)).ToArray();
        var (report, _, opensees) = await CompareAsync(analysis, requests, 1e-2);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Analysis} {s.Quantity} {s.MaxRelativeDifference:E2}")));

        var z = opensees.Results.Statics.Select(r => r.Reactions.Values.Sum(f => f.Fz)).ToArray();
        Output.WriteLine($"{z[0]} {z[1]}");
        Assert.Equal(wall * Math.Sqrt(5.3 * 5.3 + 3.5 * 3.5), z[0], 1e-6);
        Assert.Equal(stair.Reactions(1, 1).End * stair.Width, z[1], 1e-6);
        var push = opensees.Results.Statics[2].Reactions.Values;
        Assert.Equal(-water * height * height / 2 * width, push.Sum(f => f.Fx), 1e-6);
        // Momento no pé: o dos nós mais o binário das reações verticais (nulo, a parede está toda em x = 20).
        Assert.Equal(-water * Math.Pow(height, 3) / 6 * width, push.Sum(f => f.My), 1e-6);
    }

    /// <summary>Casca ortotrópica na torção em malha distorcida: os eixos locais, de que a redução depende, são os mesmos nos dois programas.</summary>
    [Theory]
    [InlineData(0.1, false)]
    [InlineData(0.3, true)]
    [InlineData(0.1, true, 30.0)]
    public async Task Torcao_reduzida_em_malha_distorcida(double twist, bool ribbed, double? angle = null)
    {
        var model = new StructuralModel();
        var nodes = new Node[9, 9];
        for (var i = 0; i < 9; i++)
        {
            for (var j = 0; j < 9; j++)
            {
                var n = nodes[i, j] = model.AddNode(9 * i + j + 1, 0.5 * i + 0.03 * j + 0.06 * Math.Sin(3 * i + j), 0.5 * j + 0.05 * i + 0.05 * Math.Cos(i + 2 * j), 0);
                if (i == 0)
                {
                    model.AddSupport(Support.Fixed(n));
                }

                if (i > 0 && j > 0)
                {
                    // Numeração girada de casca para casca: o eixo x local muda de lado.
                    var ring = new[] { nodes[i - 1, j - 1], nodes[i, j - 1], n, nodes[i - 1, j] };
                    var turn = (i + j) % 4;
                    model.AddShell(new ShellElement(model.Shells.Count + 1, ring[turn], ring[(turn + 1) % 4], ring[(turn + 2) % 4], ring[(turn + 3) % 4], 0.15, Concrete)
                    {
                        Modifiers = new ShellModifiers(0.7, 0.4, 0.9) { Twist = twist, Ribbed = ribbed, Direction = angle is { } a ? new Vector3(Math.Cos(a * Math.PI / 180), Math.Sin(a * Math.PI / 180), 0) : null },
                    });
                }
            }
        }

        var load = model.AddLoadCase(new LoadCase("q", includeSelfWeight: true).Add(new NodalLoad(nodes[8, 8], Fx: 20, Fz: 15)));
        // Deslocamentos em 3·10⁻⁴; a tolerância é da divisão da reação entre os nós do engaste.
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, angle is null ? 3e-2 : 6e-2);
    }

    /// <summary>
    /// Pórtico de dois andares com uma parede de 4 m com porta e lajes, sob o espectro da NBR 15421 (zona 4, terreno D) nas duas
    /// direções, além da estática com vento e da 2ª ordem.
    /// </summary>
    [Fact]
    public async Task Parede_com_porta_e_sismo()
    {
        var model = new StructuralModel();
        var node = new Node[2, 2, 3];
        for (var k = 0; k < 3; k++)
        {
            for (var j = 0; j < 2; j++)
            {
                for (var i = 0; i < 2; i++)
                {
                    var n = node[i, j, k] = model.AddNode(4 * k + 2 * j + i + 1, 4 * i, 5 * j, 3 * k);
                    if (k == 0)
                    {
                        model.AddSupport(Support.Fixed(n));
                        continue;
                    }

                    model.AddMember(new Member(model.Members.Count + 1, node[i, j, k - 1], n, Column, Concrete));
                    if (i == 1)
                    {
                        model.AddMember(new Member(model.Members.Count + 1, node[0, j, k], n, Beam, Concrete));
                    }

                    if (j == 1)
                    {
                        model.AddMember(new Member(model.Members.Count + 1, node[i, 0, k], n, Beam, Concrete));
                    }
                }
            }
        }

        // Parede no eixo y = 0, da base à cobertura, com a porta no térreo.
        model.SetPlate(new Plate(1, new Vector3[] { new(0, 0, 0), new(4, 0, 0), new(4, 0, 6), new(0, 0, 6) }, 0.15, Concrete, 0.5)
        {
            Kind = PlateKind.Wall,
            Openings = new[] { new Vector3[] { new(1.5, 0, 0.5), new(2.5, 0, 0.5), new(2.5, 0, 2.5), new(1.5, 0, 2.5) } },
        });
        model.SetPlate(new Plate(2, Box(0, 0, 4, 5, 3), 0.12, Concrete, 0.5));
        model.SetPlate(new Plate(3, Box(0, 0, 4, 5, 6), 0.12, Concrete, 0.5));
        model.AddLoadCase(new LoadCase("vento", includeSelfWeight: true)
            .Add(new NodalLoad(node[0, 0, 2], Fx: 80, Fz: -600)).Add(new NodalLoad(node[0, 1, 2], Fx: 30, Fy: 40, Fz: -600)).Add(new NodalLoad(node[1, 1, 1], Fy: 20)));
        var analysis = AnalysisModel.Build(model).Model;
        // Base da parede engastada em toda a largura.
        foreach (var n in analysis.Nodes.Where(n => Math.Abs(n.Z) < 1e-9 && Math.Abs(n.Y) < 1e-9 && analysis.Supports.All(s => s.Node.Id != n.Id)).ToArray())
        {
            analysis.AddSupport(Support.Fixed(n));
        }

        var spectrum = TabulatedSpectrum.From(new Nbr15421Spectrum(0.15, SiteClass.D));
        var points = new ResponseSpectrum(spectrum.Periods, spectrum.Accelerations, spectrum.Scale);
        foreach (var a in new EngineAnalysis[] { new StaticAnalysis(analysis.LoadCases[0]), new StaticAnalysis(analysis.LoadCases[0], SecondOrder: true), new SpectrumRequest(12, points, GroundDirection.X, Options: Modal.Options), new SpectrumRequest(12, points, GroundDirection.Y, Options: Modal.Options) })
        {
            await AssertAgreesExceptDrillingAsync(analysis, a, 2e-3);
        }
    }

    /// <summary>
    /// Compara com a tolerância dada; a rotação dos nós só entra a 3%, porque a rotação em torno da normal da casca é
    /// fictícia e cada elemento a trata de um jeito (catálogo, "casca").
    /// </summary>
    private async Task AssertAgreesExceptDrillingAsync(StructuralModel model, EngineAnalysis analysis, double tolerance)
    {
        var (report, _, opensees) = await CompareAsync(model, new[] { analysis }, tolerance);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.NotEmpty(report.Summaries);
        Assert.All(report.Summaries, s => Assert.True(s.MaxRelativeDifference < (s.Quantity == ComparedQuantity.Rotation ? 0.03 : tolerance), $"{s.Analysis} {s.Quantity} {s.MaxRelativeDifference:E2}"));
    }

    /// <summary>
    /// Pavimento sobre radier de 9 × 7 m em base de Winkler, com baldrame também na base elástica (barra com deformação
    /// por cortante): a estrutura e a fundação no mesmo modelo.
    /// </summary>
    [Fact]
    public async Task Radier_e_baldrame_com_a_estrutura()
    {
        var model = new StructuralModel();
        var foot = Box(0, 0, 8, 6, 0).Select((p, i) => model.AddNode(i + 1, p.X, p.Y, p.Z)).ToArray();
        var top = Box(0, 0, 8, 6, 3).Select((p, i) => model.AddNode(i + 5, p.X, p.Y, p.Z)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, foot[i], top[i], Column, Concrete));
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], Beam, Concrete));
        }

        var soil = new Node[] { model.AddNode(9, 14, 0, 0), model.AddNode(10, 14, 0, 3) };
        model.AddMember(new Member(9, foot[1], soil[0], Beam, Concrete) { Foundation = new ElasticFoundation(Ky: 6000, Kz: 12000) });
        model.AddMember(new Member(10, soil[0], soil[1], Column, Concrete));
        model.AddMember(new Member(11, top[1], soil[1], Beam, Concrete));
        var raft = Box(-0.5, -0.5, 8.5, 6.5, 0);
        PanelMesher.Quadrilateral(model, raft[0], raft[1], raft[2], raft[3], 18, 14, new PanelProperties(0.3, Concrete) { FoundationModulus = 20000 });
        var load = model.AddLoadCase(new LoadCase("q", includeSelfWeight: true)
            .Add(new NodalLoad(top[0], Fx: 30, Fy: 12, Fz: -400)).Add(new NodalLoad(top[2], Fz: -600)).Add(new NodalLoad(soil[1], Fz: -200)));
        model.AddSupport(new Support(foot[0], new[] { true, true, false, false, false, false }));
        model.AddSupport(new Support(foot[1], new[] { false, true, false, false, false, false }));
        await AssertAgreesExceptDrillingAsync(model, new StaticAnalysis(load), 1e-3);
        await AssertAgreesExceptDrillingAsync(model, new StaticAnalysis(load, SecondOrder: true), 3e-3);
        await AssertAgreesExceptDrillingAsync(model, Modal, 1e-3);
    }

    /// <summary>
    /// Radier como o desenhado na tela (base que só empurra e mola horizontal de metade do coeficiente), com pilares, vento e uma parte
    /// da base descolada, em quadriláteros e em triângulos: o Reação e o OpenSees acham as mesmas cascas fora do solo.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Radier_que_descola_do_solo(bool triangles)
    {
        var drawn = new StructuralModel();
        var outline = triangles ? new Vector3[] { new(0, 0, 0), new(6, 0, 0), new(7, 4, 0), new(3, 6, 0), new(0, 4, 0) } : [.. Box(0, 0, 6, 4, 0)];
        drawn.SetPlate(new Plate(1, outline, 0.4, Concrete, 0.5) { FoundationModulus = 20000 });
        var q = drawn.AddLoadCase(new LoadCase("q", includeSelfWeight: true));
        foreach (var (id, x) in new[] { (1, 1.0), (2, 4.0) })
        {
            var (foot, top) = (drawn.AddNode(id, x, 2, 0), drawn.AddNode(10 + id, x, 2, 4));
            drawn.AddMember(new Member(id, foot, top, Column, Concrete));
            q.Add(new NodalLoad(top, Fx: triangles ? -120 : 60, Fy: 20, Fz: -150));
        }

        var model = AnalysisModel.Build(drawn).Model;
        var load = model.LoadCases.Single();
        var notes = LinearStaticAnalysis.Run(model, load).Diagnostics;
        Assert.Contains(notes, d => d.Code == "CASCAS_DESCOLADAS");
        Assert.Equal(triangles, model.Shells.Any(s => s.IsTriangle));
        await AssertAgreesExceptDrillingAsync(model, new StaticAnalysis(load), 1e-3);
        await AssertAgreesExceptDrillingAsync(model, new StaticAnalysis(load, SecondOrder: true), 3e-3);
        await AssertAgreesExceptDrillingAsync(model, Modal, 1e-3);
        if (!triangles)
        {
            await AssertAgreesExceptDrillingAsync(model, new BucklingRequest(load, 2), 1e-2);
        }

        var tcl = await OpenSeesBridge.RunAsync(model, [new StaticAnalysis(load)], OpenSeesAvailability.RequireTcl(), cancellationToken: Token);
        var python = await OpenSeesBridge.RunAsync(model, [new StaticAnalysis(load)], OpenSeesAvailability.Require(), cancellationToken: Token);
        Assert.All(model.Nodes, n => Assert.Equal(python.Results.Statics[0].Displacements[n.Id].Uz, tcl.Results.Statics[0].Displacements[n.Id].Uz, 1e-9));
    }

    /// <summary>
    /// Laje de contorno torto, toda em triângulos, com pressão, peso próprio e força concentrada: com o cortante estabilizado, o
    /// triângulo do Reação e o ASDShellT3 dão o mesmo resultado com qualquer malha.
    /// </summary>
    [Fact]
    public async Task Laje_de_contorno_torto_em_triangulos()
    {
        async Task<Dictionary<ComparedQuantity, double>> Differences(double size)
        {
            var model = new StructuralModel();
            PanelMesher.Polygon(model, new Vector3[] { new(0, 0, 0), new(6, 0, 0), new(7, 4, 0), new(3, 6, 0), new(0, 4, 0) }, size, new PanelProperties(0.15, Concrete));
            Assert.All(model.Shells, s => Assert.True(s.IsTriangle));
            foreach (var n in model.Nodes.Where(n => n.X < 1e-9 || n.Y < 1e-9))
            {
                model.AddSupport(Support.Pinned(n));
            }

            model.AddSupport(new Support(model.Nodes.MaxBy(n => n.X)!, new[] { false, false, true, false, false, false }));
            var load = new LoadCase("q", includeSelfWeight: true);
            foreach (var s in model.Shells)
            {
                load.Add(new ShellPressure(s, -5));
            }

            var near = model.Shells.MinBy(s => (s.LocalAxes().Center - new Vector3(3, 3, 0)).Length)!;
            load.Add(new ShellPointLoad(near, near.LocalAxes().Center, new Vector3(10, 0, -50)));
            model.AddLoadCase(load);
            var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), Modal });
            Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
            return report.Summaries.ToDictionary(s => s.Quantity, s => s.MaxRelativeDifference);
        }

        var (coarse, fine) = (await Differences(0.5), await Differences(0.25));
        Assert.All(new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation, ComparedQuantity.Period }, q =>
        {
            // O mesmo elemento nos dois motores: MITC3 com o cortante estabilizado.
            Assert.True(coarse[q] < 2e-4, $"{q}: {coarse[q]:E2}");
            Assert.True(fine[q] < 2e-4, $"{q}: {fine[q]:E2}");
        });
    }

    /// <summary>
    /// Parede esbelta em triângulos perto da flambagem: a distância entre os motores é pequena já na malha grossa. As reações nó a nó do engaste ficam fora: cada elemento divide a resultante de um jeito.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Triangulos_em_segunda_ordem_e_grandes_deslocamentos(bool large)
    {
        async Task<Dictionary<ComparedQuantity, double>> Differences(int n)
        {
            // Parede de 0,6 × 3 m e 3 cm engastada no pé: carga de 60% da de Euler e empurrão fora do plano no topo.
            var model = new StructuralModel();
            Node At(int k, int i) => model.GetNode((n + 1) * k + i + 1);
            var levels = 5 * n;
            for (var k = 0; k <= levels; k++)
            {
                for (var i = 0; i <= n; i++)
                {
                    model.AddNode((n + 1) * k + i + 1, 0.6 / n * i, 0, 3.0 / levels * k);
                }
            }

            for (var k = 0; k < levels; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    model.AddShell(new ShellElement(2 * (n * k + i) + 1, At(k, i), At(k, i + 1), At(k + 1, i + 1), 0.03, Concrete));
                    model.AddShell(new ShellElement(2 * (n * k + i) + 2, At(k, i), At(k + 1, i + 1), At(k + 1, i), 0.03, Concrete));
                }
            }

            var load = model.AddLoadCase(new LoadCase("q"));
            for (var i = 0; i <= n; i++)
            {
                model.AddSupport(Support.Fixed(At(0, i)));
                var share = (i == 0 || i == n ? 0.5 : 1.0) / n;
                load.Add(new NodalLoad(At(levels, i), Fy: 0.1 * share, Fz: -0.6 * Math.PI * Math.PI * 28e6 * 0.6 * 0.03 * 0.03 * 0.03 / 12 / 36 * share));
            }

            var (report, _, opensees) = await CompareAsync(model, [large ? new LargeDisplacementRequest(load, 5) : new StaticAnalysis(load, SecondOrder: true)]);
            Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
            return report.Summaries.ToDictionary(s => s.Quantity, s => s.MaxRelativeDifference);
        }

        var (coarse, fine) = (await Differences(2), await Differences(4));
        Assert.All(new[] { ComparedQuantity.Translation, ComparedQuantity.Rotation }, q =>
        {
            // O elemento é o mesmo na 1ª ordem: o que resta é da 2ª ordem de cada motor e não depende da malha.
            Assert.True(coarse[q] < 0.015, $"{q}: {coarse[q]:E2}");
            Assert.True(fine[q] < 0.015, $"{q}: {fine[q]:E2}");
        });
    }

    /// <summary>Pilar-parede de 3 m com o topo num corpo rígido e a carga no nó mestre, 0,30 m acima e fora do eixo.</summary>
    internal static (StructuralModel Model, LoadCase Load) RigidHead(int levels = 8, int across = 2)
    {
        var model = new StructuralModel();
        var node = new Node[levels + 1, across + 1];
        for (var k = 0; k <= levels; k++)
        {
            for (var i = 0; i <= across; i++)
            {
                node[k, i] = model.AddNode((across + 1) * k + i + 1, 0.6 / across * i, 0, 3.0 / levels * k);
            }
        }

        for (var k = 0; k < levels; k++)
        {
            for (var i = 0; i < across; i++)
            {
                model.AddShell(new ShellElement(across * k + i + 1, node[k, i], node[k, i + 1], node[k + 1, i + 1], node[k + 1, i], 0.03, Concrete));
            }
        }

        for (var i = 0; i <= across; i++)
        {
            model.AddSupport(Support.Fixed(node[0, i]));
        }

        var head = model.AddNode(1000, 0.35, 0.05, 3.3);
        model.AddRigidBody("topo", Enumerable.Range(0, across + 1).Select(i => node[levels, i]).Prepend(head).ToArray());
        return (model, model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(head, Fx: 5, Fz: -100))));
    }

    [Fact]
    public async Task Flambagem_de_casca_presa_a_corpo_rigido()
    {
        var (model, load) = RigidHead(30, 6);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 3) }, 5e-3);
    }

    /// <summary>
    /// Pós-tração da laje (formato 35): as cargas equivalentes do Reação contra o cabo de verdade no OpenSees, uma barra sem flexão por
    /// trecho, presa por braço rígido aos nós da laje e encurtada até a força do trecho. O cabo quase não tem rigidez, para a
    /// força não cair com a deformação da laje. Laje hiperestática (pilares e vigas), com três cabos: dois se cruzam e um
    /// faz curva em planta. A força do trecho sai daqui pela fórmula de atrito P0·exp(−μ·α − k·s) (NBR 6118:2023, 9.6.3.3.2.2)
    /// e pela conta à mão da cravação (9.6.3.3.2.3): no cabo x o recuo chega à outra ponta, no y para no caminho, e o curvo
    /// tem macaco nas duas pontas.
    /// </summary>
    [Fact]
    public async Task Cabos_de_pos_tracao_na_laje()
    {
        const double friction = 0.19, wobble = 0.0019, shortening = 0.02;
        SlabTendon Tendon(string name, double force, params (double X, double Y, double E)[] points) =>
            new(name, points.Select(p => new Vector3(p.X, p.Y, 3)).ToList(), points.Select(p => p.E).ToList(), force, "q")
            {
                Friction = friction, Wobble = wobble, ElasticShortening = shortening,
            };
        var tendons = new[]
        {
            Tendon("x", 600, Enumerable.Range(0, 17).Select(i => (i * 0.5, 2.0, -0.04 * i * (16 - i) / 64)).ToArray()) with { AnchorSlip = 0.006, Area = 5.6e-4 },
            Tendon("y", 400, Enumerable.Range(0, 13).Select(i => (4.0, i * 0.5, 0.01 - 0.03 * i * (12 - i) / 36)).ToArray()) with { AnchorSlip = 0.0005, Area = 2.8e-4 },
            Tendon("curvo", 500, (0, 3, 0), (2, 3.5, -0.03), (4, 4, -0.04), (6, 3.5, -0.03), (8, 3, 0)) with { BothEnds = true },
        };
        var (equivalent, load) = Floor(p => p with { Tendons = tendons });
        var (bare, bareLoad) = Floor(p => p);
        var (model, tendonLoad) = Floor(p => p with { Tendons = tendons.Select(x => x with { LoadCase = "pilares" }).ToArray() }); // mesma malha, cabos fora do caso q

        var wire = new Material("cabo", 1, 0, 1);
        var section = new Section("cabo", 1, 1e-6, 1e-6, 1e-6);
        var (nextNode, nextMember) = (model.Nodes.Max(n => n.Id), model.Members.Max(m => m.Id));
        var arms = new Dictionary<Node, List<Node>>();
        foreach (var tendon in tendons)
        {
            var points = tendon.Path.Select((p, i) => p + new Vector3(0, 0, tendon.Eccentricities[i])).ToList();
            var ends = points.Select((p, i) =>
            {
                var slab = model.Nodes.MinBy(n => (new Vector3(n.X, n.Y, n.Z) - tendon.Path[i]).Length)!;
                if (tendon.Eccentricities[i] == 0)
                {
                    return slab;
                }

                var end = model.AddNode(++nextNode, p.X, p.Y, p.Z);
                (arms.TryGetValue(slab, out var list) ? list : arms[slab] = new List<Node>()).Add(end);
                return end;
            }).ToList();
            // Atrito de cada ancoragem ativa, no meio do trecho.
            var spans = points.Zip(points.Skip(1), (a, b) => b - a).ToList();
            var total = spans.Sum(d => d.Length);
            double Bend(int i) => Math.Atan2(Vector3.Cross(spans[i - 1], spans[i]).Length, Vector3.Dot(spans[i - 1], spans[i]));
            double Middle(int i) => spans.Take(i).Sum(d => d.Length) + spans[i].Length / 2;
            double Friction(double angle, double s) => tendon.JackingForce * Math.Exp(-friction * angle - wobble * s);
            var forces = spans.Select((_, i) =>
            {
                var first = Friction(Enumerable.Range(1, i).Sum(Bend), Middle(i));
                return tendon.BothEnds ? Math.Max(first, Friction(Enumerable.Range(i + 1, spans.Count - 1 - i).Sum(Bend), total - Middle(i))) : first;
            }).ToArray();
            if (tendon.AnchorSlip > 0)
            {
                // Parábola: desvio constante por metro, P(s) = P0·e^(−c·s). O recuo w sai de Ep·Ap·δ = 2·∫₀ʷ (P(s) − P(w))·ds;
                // se passa da outra ponta, a sobra se reparte por igual.
                var c = friction * Bend(1) / spans[1].Length + wobble;
                double P(double s) => tendon.JackingForce * Math.Exp(-c * s);
                double Area(double w) => 2 * ((tendon.JackingForce - P(w)) / c - w * P(w));
                var slip = tendon.Ep * tendon.Area!.Value * tendon.AnchorSlip;
                var (w, over) = (total, 0.0);
                if (Area(total) < slip)
                {
                    over = (slip - Area(total)) / total;
                }
                else
                {
                    for (var (lo, hi) = (0.0, total); hi - lo > 1e-9;)
                    {
                        w = (lo + hi) / 2;
                        if (Area(w) < slip) lo = w; else hi = w;
                    }
                }

                Output.WriteLine($"cabo {tendon.Name}: recuo da cravação {w:F2} m de {total:F2} m, sobra {over:F2} kN; ancoragem {forces[0]:F1} → {2 * P(w) - P(Middle(0)) - over:F1} kN");
                forces = forces.Select((f, i) => Middle(i) < w ? 2 * P(w) - P(Middle(i)) - over : f).ToArray();
            }

            for (var i = 0; i < spans.Count; i++)
            {
                var member = model.AddMember(new Member(++nextMember, ends[i], ends[i + 1], section, wire));
                tendonLoad.Add(new MemberElongation(member, -forces[i] * (1 - shortening) * spans[i].Length)); // EA = 1
            }
        }

        foreach (var (slab, ends) in arms)
        {
            model.AddRigidBody($"cabo {slab.Id}", ends.Prepend(slab).ToArray());
        }

        var (_, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(tendonLoad) }, 1e-6);
        Assert.True(opensees.Export.Supported, "Exportação bloqueada: " + string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        var cable = opensees.Results.Statics.Single().Displacements;
        var expected = LinearStaticAnalysis.Run(equivalent, load);
        var without = LinearStaticAnalysis.Run(bare, bareLoad);

        // O caso tem peso próprio e sobrecarga: a protensão precisa mudar a flecha para o teste valer.
        var scale = equivalent.Nodes.Max(n => Math.Abs(expected.Displacement(n.Id).Uz));
        var middle = equivalent.Nodes.MinBy(n => Math.Abs(n.X - 4) + Math.Abs(n.Y - 3) + Math.Abs(n.Z - 3))!;
        var middleBare = bare.Nodes.MinBy(n => Math.Abs(n.X - 4) + Math.Abs(n.Y - 3) + Math.Abs(n.Z - 3))!;
        Output.WriteLine($"meio da laje: {without.Displacement(middleBare.Id).Uz * 1000:F3} mm sem cabos, {expected.Displacement(middle.Id).Uz * 1000:F3} mm com cabos, OpenSees {cable[middle.Id].Uz * 1000:F3} mm");
        Assert.True(Math.Abs(without.Displacement(middleBare.Id).Uz - expected.Displacement(middle.Id).Uz) > 0.1 * Math.Abs(without.Displacement(middleBare.Id).Uz));
        var worst = equivalent.Nodes.Max(n =>
        {
            var (a, b) = (expected.Displacement(n.Id), cable[n.Id]);
            return Math.Max(Math.Abs(a.Ux - b.Ux), Math.Max(Math.Abs(a.Uy - b.Uy), Math.Abs(a.Uz - b.Uz))) / scale;
        });
        Output.WriteLine($"maior diferença: {worst:E2}");
        Assert.True(worst < 1e-3, $"diferença {worst:E2}");
    }
}
