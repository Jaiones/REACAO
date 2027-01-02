using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 7 (ADR 0050): propriedades de projeto da barra, disposição da seção, configurações de análise, placas,
/// panos de carga e o modelo de análise. Unidades kN e m. Os valores esperados são soluções fechadas indicadas em
/// cada teste.
/// </summary>
public class Format7Tests
{
    private const double E = 200e6;
    private static readonly Material Steel = new("aço", E, 0.0, 77e6) { Kind = MaterialKind.Steel };

    /// <summary>Perfil I genérico de 400 × 200 mm: retângulo envolvente de ±0,10 m em y e ±0,20 m em z.</summary>
    private static readonly Section Beam = new Section("I 400", 8e-3, 2e-4, 2e-5, 1e-6)
    {
        Bounds = new SectionBounds(-0.10, 0.10, -0.20, 0.20),
    };

    [Fact]
    public void MemberDesignValuesAndChecks()
    {
        // Comprimento de flambagem = K·L, ou o informado; K = 1 quando nada é informado.
        Assert.Equal(8.0, BucklingAxis.WithFactor(2.0).EffectiveLength(4.0), 12);
        Assert.Equal(3.0, BucklingAxis.WithLength(3.0).EffectiveLength(4.0), 12);
        Assert.Equal(4.0, new BucklingAxis().EffectiveLength(4.0), 12);

        // Travamentos em 2 m e 5 m numa barra de 6 m: trechos de 2, 3 e 1 m; Lb informado: um trecho só.
        Assert.Equal(new[] { 2.0, 3.0, 1.0 }, new FlangeBracing { BracePositions = new[] { 5.0, 2.0 } }.Segments(6.0));
        Assert.Equal(new[] { 1.5 }, new FlangeBracing { UnbracedLength = 1.5 }.Segments(6.0));
        Assert.Equal(new[] { 6.0 }, new FlangeBracing().Segments(6.0));

        // Flecha limite: L/250 de 6 m = 24 mm; com 20 mm absolutos, vale a menor.
        Assert.Equal(0.024, new DeflectionLimit(250).Allowed(6.0)!.Value, 12);
        Assert.Equal(0.020, new DeflectionLimit(250, 0.020).Allowed(6.0)!.Value, 12);
        Assert.Null(new DeflectionLimit().Allowed(6.0));

        Assert.True(MemberDesign.Default.IsDefault);
        var design = new MemberDesign
        {
            Role = MemberRole.Beam,
            BucklingY = new BucklingAxis { Factor = 1.0, Length = 2.0 },
            LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = new[] { 7.0 } }, Cb = 0 },
            Deflection = new DeflectionLimits { Total = new DeflectionLimit(0) },
        };
        var errors = design.Validate(6.0);
        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, e => e.Contains("K ou o comprimento", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("dentro da barra", StringComparison.Ordinal));
        Assert.Empty(new MemberDesign { Role = MemberRole.Column, SkipBuckling = true }.Validate(3.0));
    }

    /// <summary>
    /// Ponto de inserção: viga ao longo de X (y local = Y, z local = Z). Com o ponto 8 (em cima, no centro) sobre o
    /// nó, o eixo fica 0,20 m abaixo; com o 7 (em cima, à esquerda = lado do y positivo), também 0,10 m para −Y. Os
    /// deslocamentos locais e globais se somam. No pilar (x local = Z), o z local é −X.
    /// </summary>
    [Fact]
    public void InsertionPointGivesAxisOffsets()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        var c = model.AddNode(3, 0, 0, 3);
        var beam = new Member(1, a, b, Beam, Steel);
        var column = new Member(2, a, c, Beam, Steel);

        var top = new SectionPlacement { Point = InsertionPoint.TopCenter };
        Assert.Equal((new Vector3(0, 0, -0.2), new Vector3(0, 0, -0.2)), top.AxisOffsets(beam, Beam.Bounds));

        var (s, e) = (top with
        {
            Point = InsertionPoint.TopLeft,
            LocalOffsetAtEnd = new Vector3(0, 0, 0.05),
            GlobalOffsetAtStart = new Vector3(0, 0.3, 0),
        }).AxisOffsets(beam, Beam.Bounds);
        AssertVector(new Vector3(0, 0.2, -0.2), s);
        AssertVector(new Vector3(0, -0.1, -0.15), e);

        var (cs, _) = top.AxisOffsets(column, Beam.Bounds);
        AssertVector(new Vector3(0.2, 0, 0), cs);

        // Centroide não precisa das dimensões; o ponto 1 a 9 sem elas é erro.
        Assert.Equal((Vector3.Zero, Vector3.Zero), new SectionPlacement().AxisOffsets(beam, null));
        Assert.Throws<InvalidOperationException>(() => top.AxisOffsets(beam, null));
        Assert.Equal((0.10, -0.20), Beam.Bounds!.PointOf(InsertionPoint.BottomLeft));
        Assert.Equal((0.0, 0.0), Beam.Bounds.PointOf(InsertionPoint.MiddleCenter));
    }

    /// <summary>
    /// Pilar de 3 m em balanço com o topo deslocado 1 mm: o eixo deixa de ser vertical, mas a seção segue virada como foi
    /// desenhada. H = 10 kN em X flete a inércia em torno do y local: δ = H·L³/(3EI) = 10·27/(3·200e6·Iy). O pilar já
    /// desenhado com 1 cm de inclinação em Y tem o y local em −X, e a mesma força flete Iz, também quando o deslocamento o põe a prumo.
    /// </summary>
    [Theory]
    [InlineData(0, 0.001, 0, 3.6e-3)]
    [InlineData(0, 0, 0.001, 3.6e-3)]
    [InlineData(0, -0.001, -0.001, 3.6e-3)]
    [InlineData(0.01, 0, -0.01, 4e-4)]
    [InlineData(0.01, 0.01, -0.005, 4e-4)]
    public void ColumnWithDifferentEndOffsetsKeepsItsSectionTurned(double lean, double x, double y, double inertia)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, lean, 3);
        model.AddMember(new Member(1, a, b, new Section("20x60", 0.12, 3.6e-3, 4e-4, 1e-3), Steel)
        {
            Placement = new SectionPlacement { GlobalOffsetAtEnd = new Vector3(x, y, 0), AffectsAnalysis = true },
        });
        model.AddSupport(Support.Fixed(a));
        model.AddLoadCase(new LoadCase("H")).Add(new NodalLoad(b, 10, 0, 0, 0, 0, 0));
        var analysis = AnalysisModel.Build(model);
        var ux = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]).Displacement(2).Ux;
        var expected = 10 * 27 / (3 * 200e6 * inertia);
        Assert.Equal(expected, ux, 0.02 * expected);
    }

    /// <summary>
    /// "Considerar no cálculo": balanço de 4 m engastado, força horizontal H = 10 kN no nó da ponta e perfil com o
    /// topo no nível dos nós (ponto 8). O eixo fica e = 0,20 m abaixo dos nós, e a força excêntrica dá o momento
    /// constante M = H·e = 2 kN·m. Flecha da ponta de balanço com momento na ponta (solução fechada): δ = M·L²/(2EI)
    /// = 2·16/(2·200e6·2e-4) = 4,0e-4 m. Sem considerar no cálculo, a força passa pelo eixo e não há flecha.
    /// </summary>
    [Fact]
    public void ConsideredPlacementBecomesRigidOffsetInTheAnalysisModel()
    {
        (StructuralModel Model, LoadCase Case) Cantilever(bool affects)
        {
            var model = new StructuralModel();
            var a = model.AddNode(1, 0, 0, 0);
            var b = model.AddNode(2, 4, 0, 0);
            model.AddMember(new Member(1, a, b, Beam, Steel)
            {
                Placement = new SectionPlacement { Point = InsertionPoint.TopCenter, AffectsAnalysis = affects },
            });
            model.AddSupport(Support.Fixed(a));
            var lc = model.AddLoadCase(new LoadCase("H"));
            lc.Add(new NodalLoad(b, 10, 0, 0, 0, 0, 0));
            return (model, lc);
        }

        var (considered, _) = Cantilever(true);
        Assert.True(AnalysisModel.IsNeeded(considered));
        var analysis = AnalysisModel.Build(considered);
        Assert.Equal(new Vector3(0, 0, -0.2), analysis.Model.GetMember(1).OffsetAtStart);
        Assert.Equal(Vector3.Zero, considered.GetMember(1).OffsetAtStart); // o modelo do usuário não muda
        var uz = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]).Displacement(2).Uz;
        // H em +X aplicada 0,2 m acima do eixo: M = +2 kN·m em torno de Y (r × F) e a ponta desce, uz = −M·L²/(2EI).
        Assert.Equal(-4.0e-4, uz, 9);

        var (drawing, _) = Cantilever(false);
        Assert.False(AnalysisModel.IsNeeded(drawing));
        var flat = AnalysisModel.Build(drawing);
        Assert.Equal(0.0, LinearStaticAnalysis.Run(flat.Model, flat.Model.LoadCases[0]).Displacement(2).Uz, 12);
    }

    /// <summary>Retângulo de 6 × 4 m com uma barra em cada lado, no plano z = 0.</summary>
    private static StructuralModel Frame(bool supports)
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 6, 0, 0);
        var n3 = model.AddNode(3, 6, 4, 0);
        var n4 = model.AddNode(4, 0, 4, 0);
        model.AddMember(new Member(1, n1, n2, Beam, Steel)); // y = 0, 6 m
        model.AddMember(new Member(2, n2, n3, Beam, Steel)); // x = 6, 4 m
        model.AddMember(new Member(3, n3, n4, Beam, Steel)); // y = 4, 6 m
        model.AddMember(new Member(4, n4, n1, Beam, Steel)); // x = 0, 4 m
        if (supports)
        {
            model.AddSupport(Support.Fixed(n1));
            model.AddSupport(Support.Pinned(n2));
            model.AddSupport(Support.Pinned(n3));
            model.AddSupport(Support.Pinned(n4));
        }

        return model;
    }

    private static readonly IReadOnlyList<Vector3> Rectangle = new[]
    {
        new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(6, 4, 0), new Vector3(0, 4, 0),
    };

    private static double Total(IEnumerable<MemberDistributedLoad> loads, int member) =>
        loads.Where(l => l.Member.Id == member).Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));

    private static double Peak(IEnumerable<MemberDistributedLoad> loads, int member) =>
        loads.Where(l => l.Member.Id == member).Min(l => l.StartValue);

    /// <summary>
    /// Pano em duas direções num retângulo de 6 × 4 m apoiado nos quatro lados, q = −5 kN/m². Pelas áreas de
    /// influência com linhas a 45° (NBR 6118:2023, 14.7.6.1): cada lado de 4 m recebe um triângulo de 4 × 2 / 2 = 4 m²
    /// (20 kN) e cada lado de 6 m um trapézio de (6 + 2)/2 × 2 = 8 m² (40 kN), com pico de q·2 = 10 kN/m. A soma é
    /// q·A = 120 kN, exata.
    /// </summary>
    [Fact]
    public void TwoWayPanelFollowsTheFortyFiveDegreeLines()
    {
        var model = Frame(false);
        var panel = new LoadPanel(1, Rectangle);
        var result = PanelLoadDistribution.Distribute(model, panel, new PanelLoad(1, -5.0));
        Assert.Equal(0.0, result.Unassigned, 9);
        Assert.Equal(-120.0, result.Loads.Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)), 9);
        Assert.Equal(-40.0, Total(result.Loads, 1), 0);
        Assert.Equal(-20.0, Total(result.Loads, 2), 0);
        Assert.Equal(-40.0, Total(result.Loads, 3), 0);
        Assert.Equal(-20.0, Total(result.Loads, 4), 0);
        Assert.InRange(Peak(result.Loads, 1), -10.2, -9.8);
        Assert.InRange(Peak(result.Loads, 2), -10.2, -9.8);
        Assert.All(result.Loads, l => Assert.Equal(LoadDirection.GlobalZ, l.Direction));
    }

    /// <summary>
    /// Laje-objeto de quatro cantos malhada com quadriláteros no modelo de análise (issue #98). O retângulo de
    /// 6 × 4 m passa pelo nó de um pilar dentro da laje e pelo nó no meio de uma viga de borda. O quadrilátero
    /// convexo qualquer também sai em quadriláteros; com um nó dentro dele, que a malha mapeada não alcança, fica a
    /// malha de triângulos, que passa pelo nó.
    /// </summary>
    [Fact]
    public void FourCornerPlateIsMeshedWithQuadrilaterals()
    {
        var concrete = new Material("C30", 30e6, 0, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var model = Frame(true);
        var column = model.AddNode(10, 2.5, 1.7, 0);
        var edge = model.AddNode(11, 3.3, 0, 0);
        model.AddSupport(Support.Pinned(column));
        model.SetPlate(new Plate(1, Rectangle, 0.12, concrete, 1.0));
        var analysis = AnalysisModel.Build(model);
        var shells = analysis.PlateShells[1].Select(analysis.Model.GetShell).ToList();
        Assert.All(shells, s => Assert.Equal(4, s.Nodes.Count));
        Assert.Equal(24.0, shells.Sum(s => s.Area), 9);
        Assert.Contains(shells, s => s.Nodes.Any(n => n.Id == column.Id));
        Assert.Contains(shells, s => s.Nodes.Any(n => n.Id == edge.Id));
        Assert.Contains(analysis.MemberPieces[1], p => Math.Abs(p.End - 3.3 / 6) < 1e-9);

        var trapezoid = new[] { new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 4, 0), new Vector3(1, 4, 0) };
        var free = new StructuralModel();
        free.SetPlate(new Plate(1, trapezoid, 0.12, concrete, 1.0));
        var mapped = AnalysisModel.Build(free);
        Assert.All(mapped.PlateShells[1], id => Assert.Equal(4, mapped.Model.GetShell(id).Nodes.Count));
        Assert.Equal(20.0, mapped.PlateShells[1].Sum(id => mapped.Model.GetShell(id).Area), 9);

        var inside = free.AddNode(1, 3, 2.2, 0);
        var mixed = AnalysisModel.Build(free);
        Assert.All(mixed.PlateShells[1], id => Assert.Equal(3, mixed.Model.GetShell(id).Nodes.Count));
        Assert.Contains(mixed.PlateShells[1], id => mixed.Model.GetShell(id).Nodes.Any(n => n.Id == inside.Id));
    }

    /// <summary>
    /// A laje quadrada de 4 m simplesmente apoiada, lançada como objeto, dá a flecha no centro
    /// w = 0,00406·q·a⁴/D para ν = 0,3 (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 30,
    /// tabela 8), com a malha de quadriláteros de 0,25 m.
    /// </summary>
    [Fact]
    public void SquarePlateObjectMatchesTheSimplySupportedPlate()
    {
        const double a = 4, t = 0.1, e = 30e6, nu = 0.3, q = 10;
        var model = new StructuralModel();
        var corners = new[] { new Vector3(0, 0, 0), new Vector3(a, 0, 0), new Vector3(a, a, 0), new Vector3(0, a, 0) };
        model.SetPlate(new Plate(1, corners, t, new Material("isotrópico", e, 0, e / (2 * (1 + nu))), 0.25));
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -q, ShellLoadDirection.GlobalZ));
        var analysis = AnalysisModel.Build(model).Model;
        Assert.Equal(256, analysis.Shells.Count);
        foreach (var n in analysis.Nodes.Where(n => n.X < 1e-9 || n.Y < 1e-9 || n.X > a - 1e-9 || n.Y > a - 1e-9))
        {
            var origin = n.X < 1e-9 && n.Y < 1e-9;
            // Apoio simples "rígido" de Kirchhoff: flecha e giro em torno da normal à borda impedidos.
            bool alongX = n.Y < 1e-9 || n.Y > a - 1e-9, alongY = n.X < 1e-9 || n.X > a - 1e-9;
            analysis.AddSupport(new Support(n, new[] { origin, origin || (n.X > a - 1e-9 && n.Y < 1e-9), true, alongY, alongX, origin }));
        }

        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        var centre = analysis.Nodes.Single(n => Math.Abs(n.X - a / 2) < 1e-9 && Math.Abs(n.Y - a / 2) < 1e-9);
        var expected = 0.00406 * q * Math.Pow(a, 4) / (e * t * t * t / (12 * (1 - nu * nu)));
        Assert.Equal(expected, -r.Displacement(centre.Id).Uz, expected * 0.01);
    }

    /// <summary>
    /// Diagonais de contraventamento no plano do pano (treliça e tirante só de tração) não recebem carga do pano,
    /// só esforço normal pelos nós (issue #101): a distribuição é a mesma do retângulo sem elas. Escolhidas à mão na
    /// lista de barras do pano, voltam a receber.
    /// </summary>
    [Fact]
    public void PanelSkipsTrussAndOneWayMembers()
    {
        var model = Frame(false);
        var a = model.Members.First(m => m.Id == 1).Start;
        var c = model.Members.First(m => m.Id == 2).End;
        var b = model.Members.First(m => m.Id == 1).End;
        var d = model.Members.First(m => m.Id == 3).End;
        var bar = model.Members.First();
        model.AddMember(new Member(20, a, c, bar.Section, bar.Material, MemberBehavior.Truss));
        model.AddMember(new Member(21, b, d, bar.Section, bar.Material) { AxialLimit = AxialLimit.TensionOnly });

        var result = PanelLoadDistribution.Distribute(model, new LoadPanel(1, Rectangle), new PanelLoad(1, -5.0));
        Assert.DoesNotContain(result.Loads, l => l.Member.Id is 20 or 21);
        Assert.Equal(-40.0, Total(result.Loads, 1), 0);
        Assert.Equal(-20.0, Total(result.Loads, 2), 0);
        Assert.Equal(0.0, result.Unassigned, 9);

        var chosen = PanelLoadDistribution.Distribute(model, new LoadPanel(2, Rectangle) { Members = new[] { 1, 3, 20 } }, new PanelLoad(2, -5.0));
        Assert.Contains(chosen.Loads, l => l.Member.Id == 20);
    }

    /// <summary>
    /// Pano numa direção (vão em Y) no mesmo retângulo: cada viga de 6 m recebe metade da faixa de 4 m, q·2 = 10 kN/m
    /// uniforme (60 kN); as barras paralelas ao vão não recebem nada. Só com as vigas até x = 3 m, a metade do pano
    /// além delas fica sem barra (60 kN) e é informada.
    /// </summary>
    [Fact]
    public void OneWayPanelGoesAlongTheSpan()
    {
        var model = Frame(false);
        var panel = new LoadPanel(1, Rectangle, PanelDistribution.OneWay) { SpanDirection = new Vector3(0, 1, 0) };
        Assert.Empty(panel.Validate());
        var result = PanelLoadDistribution.Distribute(model, panel, new PanelLoad(1, -5.0));
        Assert.Equal(-60.0, Total(result.Loads, 1), 9);
        Assert.Equal(-60.0, Total(result.Loads, 3), 9);
        Assert.Equal(0.0, Total(result.Loads, 2), 12);
        Assert.All(result.Loads, l => Assert.Equal(-10.0, l.StartValue, 9));

        var half = new StructuralModel();
        var a = half.AddNode(1, 0, 0, 0);
        var b = half.AddNode(2, 3, 0, 0);
        var c = half.AddNode(3, 3, 4, 0);
        var d = half.AddNode(4, 0, 4, 0);
        half.AddMember(new Member(1, a, b, Beam, Steel));
        half.AddMember(new Member(3, c, d, Beam, Steel));
        var partial = PanelLoadDistribution.Distribute(half, panel, new PanelLoad(1, -5.0));
        Assert.Equal(-60.0, partial.Unassigned, 9);
        Assert.Equal(-60.0, partial.Loads.Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)), 9);

        Assert.NotEmpty(new LoadPanel(2, Rectangle, PanelDistribution.OneWay).Validate());
        Assert.NotEmpty(new LoadPanel(3, Rectangle, PanelDistribution.OneWay) { SpanDirection = new Vector3(0, 0, 1) }.Validate());
    }

    /// <summary>
    /// Terças em posições quaisquer (0; 1,37; 4 m) com o pano de 6 × 4 m: as faixas vão até o meio da distância, 0,685,
    /// 2,0 e 1,315 m, e a carga é uma só por terça, com o contorno começado em qualquer canto.
    /// </summary>
    [Fact]
    public void OneWayPanelSplitsExactlyHalfwayBetweenBars()
    {
        var model = new StructuralModel();
        foreach (var (y, i) in new[] { 0, 1.37, 4 }.Select((y, i) => (y, i)))
            model.AddMember(new Member(i + 1, model.AddNode(2 * i + 1, 0, y, 0), model.AddNode(2 * i + 2, 6, y, 0), Beam, Steel));
        for (var turn = 0; turn < 4; turn++)
        {
            var panel = new LoadPanel(1, [.. Rectangle.Skip(turn), .. Rectangle.Take(turn)], PanelDistribution.OneWay) { SpanDirection = new Vector3(0, 1, 0) };
            var loads = PanelLoadDistribution.Distribute(model, panel, new PanelLoad(1, -5.0)).Loads;
            Assert.Equal(3, loads.Count);
            foreach (var (width, i) in new[] { 0.685, 2.0, 1.315 }.Select((w, i) => (w, i)))
                Assert.Equal(-5 * width, loads.Single(l => l.Member.Id == i + 1).StartValue, 6);
        }
    }

    /// <summary>
    /// O pano no modelo de análise: as reações verticais somam a carga do pano (120 kN) mais a carga de 2 kN/m
    /// lançada numa viga de 6 m (12 kN), por equilíbrio.
    /// </summary>
    [Fact]
    public void PanelLoadsReachTheSolverThroughTheAnalysisModel()
    {
        var model = Frame(true);
        model.SetLoadPanel(new LoadPanel(1, Rectangle));
        var lc = model.AddLoadCase(new LoadCase("SC"));
        lc.Add(new PanelLoad(1, -5.0));
        lc.Add(new MemberUniformLoad(model.GetMember(1), LoadDirection.GlobalZ, -2.0));
        var analysis = AnalysisModel.Build(model);
        Assert.Empty(analysis.Notes);
        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        Assert.Equal(132.0, result.Reactions.Sum(r => r.Fz), 6);
        Assert.Empty(analysis.Model.LoadCases[0].PanelLoads);
        Assert.Single(model.LoadCases[0].UniformLoads);
        Assert.Single(model.LoadCases[0].PanelLoads);
    }

    /// <summary>
    /// Placa de 6 × 4 m sobre as quatro vigas, pressão de −3 kN/m² e uma carga concentrada de −8 kN a 2 m do início
    /// da viga 1. O modelo de análise malha a placa, divide as vigas nos nós da malha (mantendo a carga concentrada
    /// no mesmo ponto) e as reações somam 3·24 + 8 = 80 kN por equilíbrio. O modelo do usuário fica sem cascas.
    /// </summary>
    [Fact]
    public void PlateIsMeshedAndBeamsAreSplitInTheAnalysisModel()
    {
        var model = Frame(true);
        var plate = model.SetPlate(new Plate(1, Rectangle, 0.12, new Material("C30", 30e6, 0, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete }, 1.0)
        {
            Name = "Laje 1",
            LocalAxisX = new Vector3(1, 0, 0),
        });
        var lc = model.AddLoadCase(new LoadCase("SC"));
        lc.Add(new PlatePressure(plate.Id, -3.0, ShellLoadDirection.GlobalZ));
        lc.Add(new MemberPointLoad(model.GetMember(1), LoadDirection.GlobalZ, -8.0, 2.0));

        var analysis = AnalysisModel.Build(model);
        Assert.Empty(model.Shells);
        Assert.Equal(4, model.Members.Count);
        var shells = analysis.PlateShells[1];
        Assert.True(shells.Count >= 24);
        Assert.Equal(shells.Count, analysis.Model.Shells.Count);
        Assert.Equal(new Vector3(1, 0, 0), analysis.Model.GetShell(shells[0]).MaterialDirection);
        var pieces = analysis.MemberPieces[1];
        Assert.True(pieces.Count >= 6);
        Assert.Equal(1, pieces[0].MemberId);
        Assert.Equal(0.0, pieces[0].Start);
        Assert.Equal(1.0, pieces[^1].End);

        var point = Assert.Single(analysis.Model.LoadCases[0].PointLoads);
        var piece = pieces.Single(p => p.MemberId == point.Member.Id);
        Assert.Equal(2.0, (piece.Start * 6.0) + point.Position, 9);

        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        Assert.Equal(80.0, result.Reactions.Sum(r => r.Fz), 6);
    }

    /// <summary>
    /// Trecho de carga dividido: a carga trapezoidal de 0 a −6 kN/m entre 1 m e 4 m de uma viga de 6 m, cortada em
    /// 2 m, vira 0 → −2 kN/m de 1 a 2 m e −2 → −6 kN/m de 0 a 2 m no segundo trecho; a temperatura linear e o
    /// alongamento seguem a fração de cada trecho. A resultante (9 kN) se conserva.
    /// </summary>
    [Fact]
    public void LoadsAreSplitWithTheMembers()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, Beam, Steel));
        model.AddNode(3, 2, 0, 0);
        model.AddNode(4, 2, 1, 0);
        model.AddNode(5, 0, 1, 0);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(model.GetNode(4)));
        model.AddSupport(Support.Fixed(model.GetNode(5)));
        model.SetPlate(new Plate(1, new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 1, 0), new Vector3(0, 1, 0) }, 0.1, Steel, 2.0));
        var lc = model.AddLoadCase(new LoadCase("T"));
        lc.Add(new MemberDistributedLoad(model.GetMember(1), LoadDirection.GlobalZ, 0, -6, 1, 4));
        lc.Add(new MemberTemperatureLoad(model.GetMember(1), 10, UniformAtEnd: 40));
        lc.Add(new MemberElongation(model.GetMember(1), 0.006));

        var analysis = AnalysisModel.Build(model);
        var c = analysis.Model.LoadCases[0];
        var pieces = analysis.MemberPieces[1];
        var cut = pieces.First(p => p.End > 1.0 / 3 - 1e-9 && p.Start < 1.0 / 3 + 1e-9 && Math.Abs(p.End - 1.0 / 3) < 1e-9);
        Assert.NotNull(cut);
        var resultant = c.DistributedLoads.Sum(l => 0.5 * (l.StartValue + l.EndValue) * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));
        Assert.Equal(-9.0, resultant, 9);
        var first = c.DistributedLoads.Single(l => l.Member.Id == cut.MemberId);
        Assert.Equal((0.0, -2.0, 1.0, 2.0), (first.StartValue, first.EndValue, first.StartPosition, first.EndPosition!.Value), Tuple());
        Assert.Equal(0.006, c.Elongations.Sum(l => l.Value), 12);
        var t = c.TemperatureLoads.Single(l => l.Member.Id == cut.MemberId);
        Assert.Equal((10.0, 20.0), (t.Uniform, t.UniformAtEnd!.Value));
    }

    private static IEqualityComparer<(double, double, double, double)> Tuple() =>
        EqualityComparer<(double, double, double, double)>.Create((x, y) =>
            Math.Abs(x.Item1 - y.Item1) < 1e-9 && Math.Abs(x.Item2 - y.Item2) < 1e-9
            && Math.Abs(x.Item3 - y.Item3) < 1e-9 && Math.Abs(x.Item4 - y.Item4) < 1e-9);

    /// <summary>
    /// Arquivo versão 7: tudo o que é novo vai e volta igual; vínculos com o que saiu do modelo caem na gravação; o
    /// arquivo sem nada novo não muda além do número do formato; a versão 6 é lida.
    /// </summary>
    [Fact]
    public void FormatVersion7RoundTrip()
    {
        var model = Frame(true);
        var plain = ModelFile.ToJson(model);
        foreach (var key in new[] { "design", "placement", "plates", "loadPanels", "deflectionGroups", "analysis" })
        {
            Assert.DoesNotContain($"\"{key}\"", plain);
        }

        var beam = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, beam.Start, beam.End, Beam, Steel)
        {
            Design = new MemberDesign
            {
                Role = MemberRole.Beam,
                BucklingY = BucklingAxis.WithFactor(0.7),
                BucklingZ = BucklingAxis.WithLength(2.0),
                LateralBuckling = new LateralBuckling
                {
                    Top = new FlangeBracing { BracePositions = new[] { 2.0, 4.0 } },
                    Bottom = new FlangeBracing { UnbracedLength = 6.0 },
                    Cb = 1.14,
                },
                Deflection = new DeflectionLimits { Total = new DeflectionLimit(250), Active = new DeflectionLimit(350, 0.015) },
                CheckOnly = true,
            },
            Placement = new SectionPlacement
            {
                Point = InsertionPoint.TopCenter,
                LocalOffsetAtEnd = new Vector3(0, 0, 0.05),
                AffectsAnalysis = true,
            },
        });
        model.SetDeflectionGroup(new DeflectionGroup("Vão A", new[] { 1, 99 }, new DeflectionLimits { Total = new DeflectionLimit(300) }));
        Assert.Throws<ArgumentException>(() => model.SetDeflectionGroup(new DeflectionGroup("Vão B", new[] { 1 }, new DeflectionLimits())));
        model.SetPlate(new Plate(1, Rectangle, 0.12, new Material("C30", 30e6, 25) { Kind = MaterialKind.CastInPlaceConcrete }, 0.5)
        {
            Name = "Laje",
            Openings = new[] { (IReadOnlyList<Vector3>)new[] { new Vector3(1, 1, 0), new Vector3(2, 1, 0), new Vector3(2, 2, 0), new Vector3(1, 2, 0) } },
        });
        model.SetPlate(new Plate(2, Rectangle, 0.10, Steel, 0.5));
        model.SetLoadPanel(new LoadPanel(1, Rectangle, PanelDistribution.OneWay) { SpanDirection = new Vector3(0, 1, 0), Members = new[] { 1, 3 }, Name = "Cobertura" });
        model.AddLayer(new Layer("Lajes"));
        model.SetLayer(LayerTarget.Plate, 1, "Lajes");
        model.SetLayer(LayerTarget.LoadPanel, 1, "Lajes");
        var g = model.AddLoadCase(new LoadCase("G", true));
        var q = model.AddLoadCase(new LoadCase("Q"));
        q.Add(new PanelLoad(1, -1.0));
        q.Add(new PlatePressure(1, -2.0));
        q.Add(new PlatePressure(2, -2.0));
        model.Analysis = model.Analysis with
        {
            PDelta = new PDeltaSettings { Enabled = true, Tolerance = 1e-6 },
            Modal = new ModalSettings { Modes = 6, Mass = ModalMassFormulation.Lumped, MassFromLoads = new[] { new CaseFactor(g, 1.0), new CaseFactor(q, 0.3) }, StiffnessCase = g },
            Buckling = new BucklingSettings { Modes = 3, Case = q },
        };
        Assert.Empty(model.Analysis.Validate());
        model.RemovePlate(2); // a carga da placa 2 cai na gravação

        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.DoesNotMatch(@"\b99\b", json); // número inteiro: o nível das correções passou a ser 199
        var copy = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var m = copy.GetMember(1);
        Assert.Equal(MemberRole.Beam, m.Design!.Role);
        Assert.Equal(1.14, m.Design.LateralBuckling!.Cb);
        Assert.Equal(new[] { 2.0, 4.0 }, m.Design.LateralBuckling.Top!.BracePositions);
        Assert.Equal(0.015, m.Design.Deflection!.Active!.Absolute);
        Assert.Equal(InsertionPoint.TopCenter, m.Placement!.Point);
        Assert.True(m.Placement.AffectsAnalysis);
        Assert.Equal(-0.2, m.Section.Bounds!.ZMin);
        Assert.Equal(new[] { 1 }, copy.DeflectionGroupOf(1)!.Members);
        var p = Assert.Single(copy.Plates);
        Assert.Equal("Laje", p.Name);
        Assert.Equal(4, p.Openings![0].Count);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, p.Material.Kind);
        Assert.Equal(PanelDistribution.OneWay, copy.LoadPanels.Single().Distribution);
        Assert.Equal("Lajes", copy.LayerOf(LayerTarget.Plate, 1));
        Assert.Equal(2, copy.LoadCases[1].PanelLoads.Count + copy.LoadCases[1].PlatePressures.Count);
        Assert.Same(copy.LoadCases[0], copy.Analysis.Modal.StiffnessCase);
        Assert.Same(copy.LoadCases[1], copy.Analysis.Buckling.Case);
        Assert.Equal(0.3, copy.Analysis.Modal.MassFromLoads[1].Factor);
        Assert.Equal(ModalMassFormulation.Lumped, copy.Analysis.Modal.Mass);

        // Versão 6 sem nada novo: lida, e gravada igual (fora os critérios de projeto que a migração do 14 cria para as
        // barras de aço, ADR 0058).
        var root = JsonNode.Parse(plain)!.AsObject();
        root["format"] = 6;
        var v6 = ModelFile.FromJson(root.ToJsonString(), out var fromV6);
        Assert.Equal((6, ModelFile.FormatVersion), (fromV6!.FromVersion, fromV6.ToVersion));
        var saved = JsonNode.Parse(ModelFile.ToJson(v6))!.AsObject();
        saved.Remove("designCriteria");
        foreach (var member in saved["members"]!.AsArray())
            member!.AsObject().Remove("criterion");
        Assert.Equal(JsonNode.Parse(plain)!.ToJsonString(), saved.ToJsonString());

        // Referência de caso inválida no arquivo é recusada com mensagem.
        var bad = JsonNode.Parse(json)!.AsObject();
        bad["analysis"]!["buckling"]!["case"] = 7;
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad.ToJsonString()));
    }

    private static void AssertVector(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 12);
        Assert.Equal(expected.Y, actual.Y, 12);
        Assert.Equal(expected.Z, actual.Z, 12);
    }
}
