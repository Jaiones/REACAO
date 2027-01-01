using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Recursos que entraram na ponte depois da primeira versão (roteiro da v0.2): rótula com carga concentrada ou em
/// trecho, apoio inclinado, barra só de tração ou só de compressão, flambagem, cascas e sólidos. Cada um resolvido nos
/// dois motores e comparado.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class PendingFeaturesBridgeTests : BridgeTestBase
{
    internal static readonly Material Steel = new("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
    internal static readonly Material Concrete = new("concreto", 2.5e7, 25, 2.5e7 / 2.4, 1.0e-5, 2.5);
    internal static readonly Section Profile = new("perfil", 0.008, 1.2e-4, 4.0e-5, 6.0e-7);

    public PendingFeaturesBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    // ----------------------------------------------------------------------------------------------------------------
    // Rótula com carga concentrada ou em trecho

    /// <summary>
    /// Viga com rótula numa ponta e carga concentrada e em trecho na barra rotulada; treliça com carga concentrada:
    /// a rótula vai por nó duplicado e os dois motores coincidem.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) HingedPlane()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 3);
        var n2 = model.AddPlaneNode(2, 5, 3);
        var n3 = model.AddPlaneNode(3, 9, 3);
        var n4 = model.AddPlaneNode(4, 5, 0);
        var n5 = model.AddPlaneNode(5, 0, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var b1 = model.AddMember(new Member(1, n1, n2, section, Steel) { ConnectionAtEnd = EndConnection.Pinned });
        var b2 = model.AddMember(new Member(2, n2, n3, section, Steel) { ConnectionAtStart = EndConnection.Pinned });
        var b3 = model.AddMember(new Member(3, n4, n2, section, Steel));
        var b4 = model.AddMember(new Member(4, n5, n2, Section.Plane("barra", 0.002, 1.0e-6), Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.RollerZ(n3));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Pinned(n5));
        var load = model.AddLoadCase(new LoadCase("cargas")
            .Add(new MemberPointLoad(b1, LoadDirection.GlobalZ, -30, 3.5))
            .Add(new MemberDistributedLoad(b1, LoadDirection.GlobalZ, -10, -10, 0.5, 2.5))
            .Add(new MemberPointLoad(b2, LoadDirection.GlobalZ, -18, 1.0))
            .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -6))
            .Add(new MemberPointLoad(b3, LoadDirection.GlobalX, 12, 1.0))
            .Add(new MemberPointLoad(b4, LoadDirection.GlobalZ, -4, 2.0))
            .Add(new NodalLoad(n2, Fx: 15)));
        return (model, load);
    }

    [Fact]
    public async Task Rotula_com_carga_concentrada_e_em_trecho_no_plano()
    {
        var (model, load) = HingedPlane();
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.True(report.Agrees);
        Assert.Contains("rótula por nó duplicado no nó 2", opensees.Export.Script);
        Assert.DoesNotContain("-releasey", opensees.Export.Script);
    }

    /// <summary>Pórtico espacial ortogonal com rótulas de My e de Mz e cargas concentradas e em trecho nas barras rotuladas; inclinado, o eixo da rótula não é global.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Rotula_com_carga_concentrada_no_espaco(double tilt)
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 5, tilt, 3 + tilt / 2);
        var n4 = model.AddNode(4, 5, 0, 0);
        var n5 = model.AddNode(5, 5 + tilt, 4, 3 - tilt);
        var n6 = model.AddNode(6, 5, 4, 0);
        model.AddMember(new Member(1, n1, n2, Profile, Steel));
        var beam = model.AddMember(new Member(2, n2, n3, Profile, Steel) { ConnectionAtStart = new EndConnection(My: 0), ConnectionAtEnd = new EndConnection(Mz: 0) });
        model.AddMember(new Member(3, n4, n3, Profile, Steel));
        var cross = model.AddMember(new Member(4, n3, n5, Profile, Steel) { ConnectionAtStart = new EndConnection(My: 0, Mz: 0) });
        model.AddMember(new Member(5, n6, n5, Profile, Steel));
        foreach (var n in new[] { n1, n4, n6 })
        {
            model.AddSupport(Support.Fixed(n));
        }

        var load = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -25, 1.5))
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalY, 8, 3.0))
            .Add(new MemberDistributedLoad(cross, LoadDirection.GlobalZ, -12, -12, 1.0, 3.0))
            .Add(new NodalLoad(n5, Fx: 6)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
    }

    // ----------------------------------------------------------------------------------------------------------------
    // Apoio inclinado

    /// <summary>
    /// Pórtico plano sobre apoio móvel inclinado de 30° (rolamento) e engaste, com recalque normal ao plano de
    /// rolamento; e apoio inclinado com mola. A penalidade (10¹⁰ vezes a maior rigidez) fica abaixo de 10⁻⁸.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load, LoadCase Settlement) InclinedPlane()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 4);
        var n3 = model.AddPlaneNode(3, 6, 4);
        var n4 = model.AddPlaneNode(4, 6, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var beam = model.AddMember(new Member(1, n1, n2, section, Steel));
        model.AddMember(new Member(2, n2, n3, section, Steel));
        model.AddMember(new Member(3, n3, n4, section, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(new Support(n4, new[] { false, false, true, false, false, false }, new[] { 2000.0, 0, 0, 0, 0, 0 }) { Axes = Support.AxesInclinedInPlaneXZ(Math.PI / 6) });
        var load = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalX, 5)).Add(new NodalLoad(n3, Fz: -40, Fx: 10)));
        var settlement = model.AddLoadCase(new LoadCase("recalque").Add(new SupportDisplacement(n4, Ux: 0.004, Uz: -0.01)));
        return (model, load, settlement);
    }

    [Fact]
    public async Task Apoio_inclinado_no_plano()
    {
        var (model, load, settlement) = InclinedPlane();
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new StaticAnalysis(settlement) }, tolerance: 1e-8);
        Assert.True(report.Agrees, string.Join(" | ", report.LargestDeviations.Take(3).Select(i => $"{i.Analysis} {i.Location} {i.Reference} {i.Other}")));
        var note = Assert.Single(opensees.Export.Notes, d => d.Code == BridgeDiagnostics.InclinedSupportPenalty);
        Assert.Equal(new[] { 4 }, (int[])note["nos"]!);
    }

    /// <summary>Apoio inclinado no espaço (eixos girados em torno de Z e de X), com rotação impedida nos eixos do apoio.</summary>
    [Fact]
    public async Task Apoio_inclinado_no_espaco()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 4, 2, 3);
        model.AddMember(new Member(1, n1, n2, Profile, Steel));
        model.AddMember(new Member(2, n2, n3, Profile, Steel) { RollAngle = 0.4 });
        model.AddSupport(Support.Fixed(n1));
        double a = 0.5, b = 0.3;
        var rz = new[,] { { Math.Cos(a), Math.Sin(a), 0 }, { -Math.Sin(a), Math.Cos(a), 0 }, { 0, 0, 1 } };
        var rx = new[,] { { 1, 0, 0 }, { 0, Math.Cos(b), Math.Sin(b) }, { 0, -Math.Sin(b), Math.Cos(b) } };
        var axes = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var k = 0; k < 3; k++)
                {
                    axes[i, j] += rx[i, k] * rz[k, j];
                }
            }
        }

        model.AddSupport(new Support(n3, new[] { false, true, true, true, false, false }, new[] { 0, 0, 0, 0, 500.0, 0 }) { Axes = axes });
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n3, Fx: 5, Fy: -8, Fz: -20, Mz: 2)).Add(new SupportDisplacement(n3, Uz: -0.003)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-8);
    }

    // ----------------------------------------------------------------------------------------------------------------
    // Barra só de tração ou só de compressão

    /// <summary>
    /// Pórtico contraventado em X com diagonais só de tração (uma fica frouxa) e escora só de compressão: o Reação
    /// itera o conjunto ativo; o OpenSees resolve a treliça de material bilinear por Newton. Os dois acham o mesmo estado.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) Braced()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        var n3 = model.AddPlaneNode(3, 0, 3);
        var n4 = model.AddPlaneNode(4, 5, 3);
        var n5 = model.AddPlaneNode(5, 2.5, -1.5);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var bar = Section.Plane("barra", 0.0008, 1e-8);
        model.AddMember(new Member(1, n1, n3, section, Steel));
        model.AddMember(new Member(2, n2, n4, section, Steel));
        model.AddMember(new Member(3, n3, n4, section, Steel));
        model.AddMember(new Member(4, n1, n4, bar, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n2, n3, bar, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(6, n5, n1, bar, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.CompressionOnly });
        model.AddMember(new Member(7, n5, n2, bar, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.CompressionOnly });
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        model.AddSupport(Support.Pinned(n5));
        var load = model.AddLoadCase(new LoadCase("vento").Add(new NodalLoad(n3, Fx: 30, Fz: -20)).Add(new NodalLoad(n4, Fz: -20)));
        return (model, load);
    }

    [Fact]
    public async Task Barras_so_de_tracao_e_so_de_compressao()
    {
        var (model, load) = Braced();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.True(report.Agrees);
        var forces = reacao.Statics[0].EndForces;
        Assert.Equal(0, forces[5].FxJ, 9);
        Assert.True(forces[4].FxJ > 0);
        Assert.Contains(reacao.Diagnostics, d => d.Code == "BARRAS_DESLIGADAS");
        Assert.Contains("só de tração", opensees.Export.Script);
    }

    // ----------------------------------------------------------------------------------------------------------------
    // Flambagem

    /// <summary>
    /// Treliça plana (só barras biarticuladas): a rigidez geométrica da barra de treliça é N/L na corda nos dois
    /// motores, e os fatores de flambagem coincidem.
    /// </summary>
    [Fact]
    public async Task Flambagem_de_trelica_coincide()
    {
        var model = StructuralModel.Plane();
        var bar = Section.Plane("barra", 0.0012, 1e-7);
        var bottom = Enumerable.Range(0, 4).Select(i => model.AddPlaneNode(i + 1, 3.0 * i, 0)).ToArray();
        var top = Enumerable.Range(0, 3).Select(i => model.AddPlaneNode(i + 11, 1.5 + 3.0 * i, 1.0)).ToArray();
        var id = 0;
        for (var i = 0; i < 3; i++)
        {
            model.AddMember(new Member(++id, bottom[i], bottom[i + 1], bar, Steel, MemberBehavior.Truss));
            model.AddMember(new Member(++id, bottom[i], top[i], bar, Steel, MemberBehavior.Truss));
            model.AddMember(new Member(++id, top[i], bottom[i + 1], bar, Steel, MemberBehavior.Truss));
        }

        model.AddMember(new Member(++id, top[0], top[1], bar, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(++id, top[1], top[2], bar, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(bottom[0]));
        model.AddSupport(Support.RollerZ(bottom[3]));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(top[1], Fz: -100)).Add(new NodalLoad(top[0], Fz: -50)).Add(new NodalLoad(top[2], Fz: -50)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 3) }, tolerance: 1e-8);
        Assert.True(report.Agrees, string.Join(" | ", report.Diagnostics.Select(d => d.Message)));
        Assert.Equal(3, opensees.Results.Bucklings[0].Factors.Count);
        Output.WriteLine($"Fatores: Reação {string.Join(", ", reacao.Bucklings[0].Factors)}; OpenSees {string.Join(", ", opensees.Results.Bucklings[0].Factors)}");
    }

    /// <summary>
    /// Pilar em balanço (Euler: Pcr = π²·E·I/(4·L²); Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 2).
    /// Na matriz com carga a ponte usa o ElasticTimoshenkoBeam com -geomNonlinear, que tem o P-δ dentro da barra: a
    /// rigidez geométrica consistente, a mesma do Reação. Com 1 elemento os dois erram +0,75%; com 8, 2·10⁻⁶. Antes
    /// (Kg só da corda, transformação P-Delta) o OpenSees errava +21,6% com 1 elemento.
    /// </summary>
    [Theory]
    [InlineData(1, 0.008)]
    [InlineData(8, 0.00001)]
    public async Task Flambagem_de_pilar_em_balanco(int elements, double error)
    {
        const double length = 4.0, e = 2.0e8, inertia = 1e-4;
        var euler = Math.PI * Math.PI * e * inertia / (4 * length * length);
        var model = StructuralModel.Plane();
        var section = Section.Plane("pilar", 0.01, inertia);
        var material = new Material("elástico", e);
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, 0, length * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -1)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new BucklingRequest(load) }, tolerance: 1e-8);
        var a = reacao.Bucklings[0].Factors[0];
        var b = opensees.Results.Bucklings[0].Factors[0];
        Output.WriteLine($"{elements} elemento(s): Reação {a / euler - 1:P4}, OpenSees {b / euler - 1:P4}");
        Assert.InRange(Math.Abs(a / euler - 1), 0, error);
        Assert.True(report.Agrees, string.Join(" | ", report.Diagnostics.Select(d => d.Message)));
    }

    /// <summary>
    /// Pórtico espacial com barras inclinadas e giro de seção, uma barra por lado: os três fatores coincidem, mesmo com
    /// as barras fletidas antes da flambagem.
    /// </summary>
    [Fact]
    public async Task Flambagem_de_portico_espacial()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.2, 0.1, 4);
        var n3 = model.AddNode(3, 5, 0.1, 4.4);
        var n4 = model.AddNode(4, 5, 0, 0);
        model.AddMember(new Member(1, n1, n2, Profile, Steel));
        model.AddMember(new Member(2, n2, n3, Profile, Steel) { RollAngle = 0.3 });
        model.AddMember(new Member(3, n4, n3, Profile, Steel) { RollAngle = -0.2 });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n4));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n2, Fz: -100, Fx: 3)).Add(new NodalLoad(n3, Fz: -100)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 3) }, tolerance: 1e-8);
        Assert.True(opensees.Export.Supported);
        Assert.Contains(FormulationCatalog.Buckling, report.Explanations);
        Assert.Equal(3, reacao.Bucklings[0].Factors.Count);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// Pilar em balanço com cortante, H e P no topo, em 2ª ordem. Solução fechada da viga-coluna de Euler-Bernoulli
    /// u = H·(tan(kL) − kL)/(P·k), k² = P/EI (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 1); com a área
    /// de cisalhamento muito grande os dois motores a dão. Com cortante de verdade, os dois passam da 1ª ordem e
    /// coincidem: o OpenSees ficava na 1ª ordem, sem aviso.
    /// </summary>
    [Theory]
    [InlineData(1e6)]
    [InlineData(0.004)]
    public async Task Segunda_ordem_com_area_de_cisalhamento(double shearArea)
    {
        const double length = 4, h = 10, p = 1000, inertia = 1e-4;
        var model = new StructuralModel();
        var steel = new Material("aço", 2e8, 0, 7.7e7);
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddNode(i + 1, 0, 0, length * i / 4)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], new Section("pilar", 0.01, inertia, inertia, 2e-4, shearArea, shearArea), steel));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = model.AddLoadCase(new LoadCase("H e P").Add(new NodalLoad(nodes[4], Fx: h, Fz: -p)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new StaticAnalysis(load, SecondOrder: true) }, tolerance: 2e-3);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
        var first = opensees.Results.Statics[0].Displacements[5].Ux;
        var second = opensees.Results.Statics[1].Displacements[5].Ux;
        Assert.InRange(second / first, 1.2, 2);
        if (shearArea > 1)
        {
            var k = Math.Sqrt(p / (steel.ElasticModulus * inertia));
            var exact = h * (Math.Tan(k * length) - k * length) / (p * k);
            Assert.Equal(exact, reacao.Statics[1].Displacements[5].Ux, exact * 1e-4);
            Assert.Equal(exact, second, exact * 1e-4);
        }
    }

    /// <summary>
    /// Galpão de exemplo com as diagonais como treliça comum: os fatores de flambagem de uma combinação de gravidade e de
    /// uma de vento coincidem. Antes a ponte dava fatores espúrios nas barras fletidas (0,438 antes do primeiro, 0,720).
    /// </summary>
    [Fact]
    public async Task Flambagem_do_galpao_de_exemplo()
    {
        var shed = ModelFile.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Modelos", "galpao-20x18.reacao")).Replace("\"TensionOnly\"", "\"None\"").Replace("\"bracingPairs\"", "\"semPares\""));
        var analyses = shed.Combinations.Where(c => c.Name.StartsWith("ELU 01", StringComparison.Ordinal) || c.Name.StartsWith("ELU 03", StringComparison.Ordinal))
            .Select(c => (EngineAnalysis)new BucklingRequest(LoadCase.FromCombination(c), 6)).ToArray();
        var (report, _, _) = await CompareAsync(shed, analyses, tolerance: 1e-6);
        Assert.Equal(2, report.Summaries.Count);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Analysis} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// Trecho rígido nas pontas com carga concentrada: a ElasticTimoshenkoBeam ignora o -jntOffset sem aviso (as rotações
    /// saíam até 30% erradas), então o trecho vai por nó e rigidLink. Com a mola de rotação (formulado em forças), as
    /// forças de engastamento levam ao nó o momento r × F. Na 2ª ordem a parte do trecho ao longo da barra tem o momento do
    /// esforço normal (PR #1629), sem peso próprio: com ele, o OpenSees usa o normal da ponta e o Reação o médio da barra (0,1%).
    /// </summary>
    [Theory]
    [InlineData(false, false, 1e-4)]
    [InlineData(true, false, 1e-3)]
    [InlineData(false, true, 5e-3)]
    public async Task Trecho_rigido_em_1a_e_2a_ordem(bool shear, bool spring, double secondOrder)
    {
        var model = new StructuralModel();
        var steel = new Material("aço", 2e8, 78.5, 7.7e7);
        var section = shear ? new Section("s", 0.01, 1e-4, 6e-5, 2e-4, 0.004, 0.005) : new Section("s", 0.01, 1e-4, 6e-5, 2e-4);
        Node a = model.AddNode(1, 0, 0, 0), b = model.AddNode(2, 0, 0, 4), c = model.AddNode(3, 6, 1, 4), d = model.AddNode(4, 6, 1, 0);
        model.AddMember(new Member(1, a, b, section, steel));
        var top = model.AddMember(new Member(2, b, c, section, steel)
        {
            OffsetAtStart = new Vector3(0.3, 0, -0.25), OffsetAtEnd = new Vector3(-0.3, 0, -0.25),
            ConnectionAtStart = spring ? new EndConnection(My: 5000) : EndConnection.Rigid,
        });
        model.AddMember(new Member(3, d, c, section, steel) { OffsetAtEnd = new Vector3(0, 0, -0.4) });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(d));
        LoadCase Case(bool selfWeight) => new LoadCase("q", selfWeight)
            .Add(new MemberUniformLoad(top, LoadDirection.GlobalZ, -30))
            .Add(new MemberPointLoad(top, LoadDirection.GlobalZ, -20, 1.5))
            .Add(new NodalLoad(b, Fx: 10, Fy: 4, Fz: -300));
        var load = Case(true);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        load = Case(false);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, secondOrder);
        if (!shear && !spring)
        {
            await AssertAgreesAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 3) }, secondOrder);
        }
    }

    // ----------------------------------------------------------------------------------------------------------------
    // Cascas e sólidos

    /// <summary>
    /// Parede em balanço de 1,5 × 3 m, e = 0,12 m, com 400 kN de compressão no topo e forças laterais nas duas direções
    /// (<paramref name="n"/> cascas na largura, o dobro na altura).
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) Wall(int n)
    {
        var model = new StructuralModel();
        var concrete = new Material("concreto", 28e6, 0, 28e6 / 2.4);
        var grid = new Node[n + 1, 2 * n + 1];
        for (var j = 0; j <= 2 * n; j++)
        {
            for (var i = 0; i <= n; i++)
            {
                grid[i, j] = model.AddNode(j * (n + 1) + i + 1, 1.5 * i / n, 0, 1.5 * j / n);
            }
        }

        for (var j = 0; j < 2 * n; j++)
        {
            for (var i = 0; i < n; i++)
            {
                model.AddShell(new ShellElement(j * n + i + 1, grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1], 0.12, concrete));
            }
        }

        var load = model.AddLoadCase(new LoadCase("P + H"));
        for (var i = 0; i <= n; i++)
        {
            model.AddSupport(Support.Fixed(grid[i, 0]));
            var share = (i == 0 || i == n ? 0.5 : 1.0) / n;
            load.Add(new NodalLoad(grid[i, 2 * n], Fx: 5 * share, Fy: 2 * share, Fz: -400 * share));
        }

        return (model, load);
    }

    /// <summary>
    /// Casca comprimida: 2ª ordem e flambagem. O primeiro fator fica entre o do pilar em balanço, π²·E·I/(4·L²·P), e o da
    /// faixa de placa, com E/(1 − ν²) (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., caps. 2 e 9), e os dois
    /// motores coincidem. A tangente do ASDShellQ4 -corotational (3.8) não tem a rigidez geométrica: ela sai da força interna.
    /// </summary>
    [Fact]
    public async Task Parede_comprimida_em_segunda_ordem_e_flambagem()
    {
        var (model, load) = Wall(8);
        var (second, _, _) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 3e-3);
        Assert.True(second.Agrees);

        var (_, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 2) });
        var column = Math.PI * Math.PI * 28e6 * 1.5 * Math.Pow(0.12, 3) / 12 / (4 * 9 * 400);
        var own = reacao.Bucklings[0].Factors;
        var other = opensees.Results.Bucklings[0].Factors;
        Assert.InRange(other[0], column, column / (1 - 0.04));
        Assert.Equal(1, other[0] / own[0], 5e-4);
        Assert.Equal(1, other[1] / own[1], 5e-3);
    }

    /// <summary>
    /// Chapa dobrada em L (dois painéis de 2 × 2 quadriláteros, um deles inclinado e com malha irregular) engastada numa
    /// borda: flexão, membrana e torção juntas, com pressão normal uniforme, pressão variável entre os nós, carga global
    /// por área e peso próprio. O quadrilátero do Reação e o ShellMITC4 têm a mesma rigidez.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) FoldedPlate()
    {
        var model = new StructuralModel();
        var id = 0;
        var grid = new Node[3, 5];
        for (var j = 0; j < 3; j++)
        {
            for (var i = 0; i < 5; i++)
            {
                // Painel 1 horizontal (x de 0 a 2), painel 2 subindo inclinado (x de 2 a 3, z de 0 a 2).
                var x = i <= 2 ? i * 1.0 + (i == 1 && j == 1 ? 0.15 : 0) : 2 + (i - 2) * 0.5;
                var z = i <= 2 ? 0 : (i - 2) * 1.0;
                var y = j * 1.0 + (i == 3 && j == 1 ? 0.1 : 0);
                grid[j, i] = model.AddNode(++id, x, y, z);
            }
        }

        var shell = 0;
        var shells = new List<ShellElement>();
        for (var j = 0; j < 2; j++)
        {
            for (var i = 0; i < 4; i++)
            {
                shells.Add(model.AddShell(new ShellElement(++shell, grid[j, i], grid[j, i + 1], grid[j + 1, i + 1], grid[j + 1, i], 0.12, Concrete)));
            }
        }

        for (var j = 0; j < 3; j++)
        {
            model.AddSupport(Support.Fixed(grid[j, 0]));
        }

        var load = new LoadCase("cargas", includeSelfWeight: true)
            .Add(new ShellPressure(shells[0], -8))
            .Add(new ShellPressure(shells[3], 5, ShellLoadDirection.GlobalX))
            .Add(new ShellPressure(shells[6], 0) { NodeValues = new[] { 1.0, 4.0, 2.0, -3.0 } })
            .Add(new NodalLoad(grid[2, 4], Fy: 3));
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>Placa plana de malha irregular, apoiada no contorno, com pressão e peso próprio: só flexão.</summary>
    internal static (StructuralModel Model, LoadCase Load) FlatPlate()
    {
        var model = new StructuralModel();
        var grid = new Node[4, 4];
        var id = 0;
        for (var j = 0; j < 4; j++)
        {
            for (var i = 0; i < 4; i++)
            {
                var interior = i is 1 or 2 && j is 1 or 2;
                grid[j, i] = model.AddNode(++id, i * 1.2 + (interior ? 0.13 * (j - 1.5) : 0), j * 1.0 + (interior ? 0.08 * (i - 1.5) : 0), 0);
            }
        }

        var shells = new List<ShellElement>();
        for (var j = 0; j < 3; j++)
        {
            for (var i = 0; i < 3; i++)
            {
                shells.Add(model.AddShell(new ShellElement(shells.Count + 1, grid[j, i], grid[j, i + 1], grid[j + 1, i + 1], grid[j + 1, i], 0.10, Concrete)));
            }
        }

        for (var j = 0; j < 4; j++)
        {
            for (var i = 0; i < 4; i++)
            {
                if (i is 0 or 3 || j is 0 or 3)
                {
                    var fixes = new[] { i == 0 && j == 0, i == 0 && j == 0 || i == 3 && j == 0, true, false, false, false };
                    model.AddSupport(new Support(grid[j, i], fixes));
                }
            }
        }

        var load = new LoadCase("q", includeSelfWeight: true).Add(new ShellPressure(shells[4], -12)).Add(new ShellPressure(shells[2], 0) { NodeValues = new[] { 1.0, 3.0, -2.0, 0.5 } });
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>A chapa dobrada com forças concentradas dentro dos elementos e cargas uniforme e linear nos lados.</summary>
    internal static (StructuralModel Model, LoadCase Load) PlateWithPointAndEdgeLoads()
    {
        var (model, _) = FoldedPlate();
        var shells = model.Shells.OrderBy(s => s.Id).ToArray();
        var load = new LoadCase("concentradas e de borda")
            .Add(new ShellPointLoad(shells[1], new Vector3(1.6, 0.3, 0), new Vector3(4, -2, -15)))
            .Add(new ShellPointLoad(shells[7], new Vector3(2.8, 1.7, 1.6), new Vector3(3, 6, -5)))
            .Add(new ShellEdgeLoad(shells[3], 1, new Vector3(2, 0, -10)))
            .Add(new ShellEdgeLoad(shells[5], 2, new Vector3(0, 0, -3)) { ForceAtEnd = new Vector3(0, 5, -9) });
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>Radier em malha distorcida sobre base elástica (com dois módulos e aba inclinada), com um pilar carregado.</summary>
    internal static (StructuralModel Model, LoadCase Load) RaftOnSoil()
    {
        var model = new StructuralModel();
        var grid = new Node[4, 5];
        for (var j = 0; j < 4; j++)
        {
            for (var i = 0; i < 5; i++)
            {
                var inner = i is 1 or 2 && j is 1 or 2;
                grid[j, i] = model.AddNode(5 * j + i + 1, i + (inner ? 0.15 * j : 0), j - (inner ? 0.1 * i : 0), i == 4 ? 0.5 : 0);
            }
        }

        var shells = new List<ShellElement>();
        for (var j = 0; j < 3; j++)
        {
            for (var i = 0; i < 4; i++)
            {
                shells.Add(model.AddShell(new ShellElement(shells.Count + 1, grid[j, i], grid[j, i + 1], grid[j + 1, i + 1], grid[j + 1, i], 0.3, Concrete) { FoundationModulus = i == 0 ? 20000 : 8000 }));
            }
        }

        // O que a base não segura (translações no plano e giro na vertical) e um recalque impedido, para conferir a reação de apoio num nó com base.
        model.AddSupport(new Support(grid[0, 0], new[] { true, true, false, false, false, false }));
        model.AddSupport(new Support(grid[3, 0], new[] { true, false, true, false, false, false }));
        var top = model.AddNode(100, 2.3, 1.8, 3);
        model.AddMember(new Member(1, grid[2, 2], top, new Section("pilar", 0.09, 6.75e-4, 6.75e-4, 1.14e-3), Concrete));
        var load = new LoadCase("radier", includeSelfWeight: true)
            .Add(new NodalLoad(top, Fx: 20, Fz: -300))
            .Add(new ShellPressure(shells[5], -10));
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>Balanço de quadriláteros empenados (paraboloide hiperbólico) com pressão e força concentrada.</summary>
    internal static (StructuralModel Model, LoadCase Load) WarpedPlate()
    {
        var model = new StructuralModel();
        var grid = new Node[3, 4];
        for (var j = 0; j < 3; j++)
        {
            for (var i = 0; i < 4; i++)
            {
                grid[j, i] = model.AddNode(4 * j + i + 1, i, j, 0.15 * i * j);
            }
        }

        var shells = new List<ShellElement>();
        for (var j = 0; j < 2; j++)
        {
            for (var i = 0; i < 3; i++)
            {
                shells.Add(model.AddShell(new ShellElement(shells.Count + 1, grid[j, i], grid[j, i + 1], grid[j + 1, i + 1], grid[j + 1, i], 0.12, Concrete)));
            }

            model.AddSupport(Support.Fixed(grid[j, 0]));
        }

        model.AddSupport(Support.Fixed(grid[2, 0]));
        var load = new LoadCase("empenada")
            .Add(new ShellPressure(shells[1], -8))
            .Add(new ShellPointLoad(shells[5], new Vector3(2.4, 1.3, 0.15 * 2.4 * 1.3), new Vector3(10, 5, -6)));
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>
    /// Cascas: o quadrilátero do Reação (membrana QM6, flexão MITC4, rotação em torno da normal de Hughes–Brezzi) e o
    /// ASDShellQ4 do OpenSees não são o mesmo elemento. Em malha distorcida, deslocamentos, rotações e períodos diferem
    /// na quarta casa; nas chapas dobradas engastadas, a divisão da reação entre os nós do engaste chega a 2%, com a
    /// mesma resultante. A comparação mostra a diferença e a explica pelo catálogo ("casca").
    /// </summary>
    [Theory]
    [InlineData("placa plana", 1e-3, 1e-3)]
    [InlineData("chapa dobrada", 1e-3, 3e-2)]
    [InlineData("concentradas e de borda", 1e-3, 3e-2)]
    [InlineData("empenada", 3e-2, 3e-2)]
    [InlineData("radier", 1e-2, 3e-2)]
    public async Task Cascas_diferenca_pequena_e_explicada(string caso, double field, double reactions)
    {
        var (model, load) = caso switch { "placa plana" => FlatPlate(), "chapa dobrada" => FoldedPlate(), "empenada" => WarpedPlate(), "radier" => RaftOnSoil(), _ => PlateWithPointAndEdgeLoads() };
        var masses = new ModalOptions { Mass = MassFormulation.Lumped };
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(3, masses) }, tolerance: 1e-9);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains("ASDShellQ4", opensees.Export.Script);
        Assert.Contains(FormulationCatalog.Shell, report.Explanations);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared or BridgeDiagnostics.ProcessMessages);
        foreach (var s in report.Summaries)
        {
            var isReaction = s.Quantity is ComparedQuantity.ReactionForce or ComparedQuantity.ReactionMoment;
            Assert.InRange(s.MaxRelativeDifference, 0, isReaction ? reactions : field);
        }
    }

    /// <summary>
    /// Placa livre sobre base de Winkler com pressão uniforme: recalque igual a q/k em todos os nós, sem flexão
    /// (Timoshenko e Woinowsky-Krieger, 2ª ed., cap. 8), também com os elementos distorcidos.
    /// </summary>
    [Fact]
    public async Task Placa_livre_sobre_base_elastica_recalca_q_sobre_k()
    {
        var model = new StructuralModel();
        var n = new[] { (0.0, 0.0), (1.3, 0.0), (3.0, 0.0), (0.0, 2.0), (1.8, 2.0), (3.0, 2.0) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        var shells = new[] { new[] { 0, 1, 4, 3 }, new[] { 1, 2, 5, 4 } }.Select((q, i) => model.AddShell(new ShellElement(i + 1, n[q[0]], n[q[1]], n[q[2]], n[q[3]], 0.2, Concrete) { FoundationModulus = 5000 })).ToArray();
        model.AddSupport(new Support(n[0], new[] { true, true, false, false, false, false }));
        model.AddSupport(new Support(n[3], new[] { true, false, false, false, false, false }));
        var load = new LoadCase("q").Add(new ShellPressure(shells[0], -20)).Add(new ShellPressure(shells[1], -20));
        model.AddLoadCase(load);
        var run = await OpenSeesBridge.RunAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, OpenSeesAvailability.Require(), cancellationToken: Token);
        Assert.All(n, node => Assert.Equal(-20.0 / 5000, run.Results.Statics[0].Displacements[node.Id].Uz, 1e-12));

        var lifted = new StructuralModel();
        var c = new[] { (0, 0), (1, 0), (1, 1), (0, 1) }.Select((p, i) => lifted.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        lifted.AddShell(new ShellElement(1, c[0], c[1], c[2], c[3], 0.2, Concrete) { FoundationModulus = 5000, FoundationContact = FoundationContact.BelowOnly });
        lifted.AddSupport(Support.Fixed(c[0]));
        var blocked = OpenSeesExporter.Export(lifted, new EngineAnalysis[] { new StaticAnalysis(new LoadCase("q", includeSelfWeight: true)) });
        Assert.Contains(blocked.Blocking, d => (string?)d["recurso"] == "casca sobre base elástica de um só sentido");
    }

    /// <summary>
    /// Bloco de tetraedros de 4 nós (cubo de 1 m dividido em 6) e de 10 nós, engastado na base, com peso próprio,
    /// força numa face e pressão; e a modal com a massa concentrada dos sólidos. Um pilar sai do topo do bloco (nó
    /// compartilhado entre sólido e barra).
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) SolidBlock(bool quadratic)
    {
        var model = new StructuralModel();
        var corners = new Node[8];
        var coords = new[] { (0.0, 0.0, 0.0), (1.0, 0.0, 0.0), (1.0, 1.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0), (1.0, 0.0, 1.0), (1.0, 1.0, 1.0), (0.0, 1.0, 1.0) };
        for (var k = 0; k < 8; k++)
        {
            corners[k] = model.AddNode(k + 1, coords[k].Item1, coords[k].Item2, coords[k].Item3);
        }

        var tets = new[] { (0, 1, 2, 6), (0, 2, 3, 6), (0, 3, 7, 6), (0, 7, 4, 6), (0, 4, 5, 6), (0, 5, 1, 6) };
        var mids = new Dictionary<(int, int), Node>();
        var next = 100;
        Node Mid(Node a, Node b)
        {
            var key = a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);
            if (!mids.TryGetValue(key, out var n))
            {
                mids[key] = n = model.AddNode(++next, (a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
            }

            return n;
        }

        var id = 0;
        var solids = new List<SolidElement>();
        foreach (var (a, b, c, d) in tets)
        {
            var n = new[] { corners[a], corners[b], corners[c], corners[d] };
            var v = SignedVolume(n);
            if (v < 0)
            {
                n = new[] { n[0], n[2], n[1], n[3] };
            }

            var nodes = quadratic
                ? n.Concat(new[] { Mid(n[0], n[1]), Mid(n[1], n[2]), Mid(n[2], n[0]), Mid(n[0], n[3]), Mid(n[1], n[3]), Mid(n[2], n[3]) }).ToArray()
                : n;
            solids.Add(model.AddSolid(new SolidElement(++id, nodes, Concrete)));
        }

        foreach (var n in model.Nodes.Where(n => n.Z == 0).ToArray())
        {
            model.AddSupport(Support.Pinned(n));
        }

        // Pilar sobre o bloco: o nó do topo do bloco é compartilhado entre sólido e barra; o sólido não tem rotação,
        // então as rotações desse nó são impedidas por um apoio só de rotações.
        var top = model.AddNode(50, 1, 1, 3);
        model.AddMember(new Member(1, corners[6], top, Profile, Steel));
        model.AddSupport(new Support(corners[6], new[] { false, false, false, true, true, true }));

        // Face de cima de um tetraedro que tenha três nós em z = 1, para a pressão e a força de face.
        var (loaded, face) = solids.SelectMany(s => Enumerable.Range(0, 4).Select(f => (s, f)))
            .First(x => x.s.Faces[x.f].Take(3).All(k => x.s.Nodes[k].Z == 1.0));
        var load = new LoadCase("cargas", includeSelfWeight: true)
            .Add(new SolidPressure(loaded, face, 15))
            .Add(new SolidFaceLoad(solids[0], 0, new Vector3(2, -1, 0)))
            .Add(new NodalLoad(top, Fx: 10, Fy: 4, Mz: 1));
        model.AddLoadCase(load);
        return (model, load);
    }

    private static double SignedVolume(Node[] p)
    {
        double X(int i) => p[i].X - p[0].X;
        double Y(int i) => p[i].Y - p[0].Y;
        double Z(int i) => p[i].Z - p[0].Z;
        return X(1) * (Y(2) * Z(3) - Z(2) * Y(3)) - Y(1) * (X(2) * Z(3) - Z(2) * X(3)) + Z(1) * (X(2) * Y(3) - Y(2) * X(3));
    }

    [Fact]
    public async Task Solidos_tetraedricos()
    {
        var (model, load) = SolidBlock(quadratic: false);
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(3, new ModalOptions { Mass = MassFormulation.Lumped }) });
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains("FourNodeTetrahedron", opensees.Export.Script);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.True(report.Agrees, string.Join(" | ", report.LargestDeviations.Take(4).Select(i => $"{i.Analysis} {i.Location} {i.Reference:G9} {i.Other:G9}")));
    }
}
