using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Análise estática pela ponte: o mesmo modelo no Reação e no OpenSees, recurso a recurso da tabela de
/// correspondência (docs/opensees/correspondencia.md). Onde a formulação é a mesma, os dois motores coincidem até o
/// arredondamento (tolerância 10⁻⁹ da maior grandeza da análise).
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class StaticBridgeTests : BridgeTestBase
{
    private static readonly Material Steel = new("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
    private static readonly Section Profile = new("perfil", 0.008, 1.2e-4, 4.0e-5, 6.0e-7);

    public StaticBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>
    /// Pórtico plano de um vão com pilar inclinado: cargas nodais, uniforme global e local, carga projetada,
    /// concentrada, uniforme em trecho da barra e peso próprio com fator.
    /// </summary>
    [Fact]
    public async Task Portico_plano_com_cargas_de_barra()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 1, 4);
        var n3 = model.AddPlaneNode(3, 7, 5);
        var n4 = model.AddPlaneNode(4, 7, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var b1 = model.AddMember(new Member(1, n1, n2, section, Steel));
        var b2 = model.AddMember(new Member(2, n2, n3, section, Steel));
        var b3 = model.AddMember(new Member(3, n4, n3, section, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n4));
        var loads = model.AddLoadCase(new LoadCase("cargas")
            .Add(new NodalLoad(n2, Fx: 12, Fz: -3, My: 4))
            .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -15))
            .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -6, Projected: true))
            .Add(new MemberUniformLoad(b1, LoadDirection.LocalZ, 3.5))
            .Add(new MemberUniformLoad(b3, LoadDirection.GlobalX, 2.0))
            .Add(new MemberPointLoad(b2, LoadDirection.GlobalZ, -20, 2.0))
            .Add(new MemberPointLoad(b1, LoadDirection.LocalX, 5, 1.0))
            .Add(new MemberDistributedLoad(b2, LoadDirection.LocalZ, -4, -4, 1.0, 4.5))
            .Add(new MemberDistributedLoad(b3, LoadDirection.GlobalX, 6, 6, 0.5)));
        var weight = model.AddLoadCase(new LoadCase("peso próprio", includeSelfWeight: true) { SelfWeightFactor = 1.3 });
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(loads), new StaticAnalysis(weight) });
        Assert.Contains(report.Diagnostics, d => d.Code == BridgeDiagnostics.PlaneAsSpace);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code == BridgeDiagnostics.ProcessMessages);
        Assert.Equal(EngineInfo.ReacaoName, report.Reference.Name);
        Assert.Equal(EngineInfo.OpenSeesName, report.Other.Name);
        Assert.Equal(OpenSeesAvailability.Result.Installation!.OpenSeesVersion, report.Other.Version);
    }

    /// <summary>
    /// Viga contínua com rótula numa ponta de barra (com carga uniforme na barra rotulada), escora
    /// biarticulada e diagonal de treliça com peso próprio (que vai como barra liberada nas duas pontas).
    /// </summary>
    [Fact]
    public async Task Rotulas_e_trelica_no_plano()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 3);
        var n2 = model.AddPlaneNode(2, 5, 3);
        var n3 = model.AddPlaneNode(3, 9, 3);
        var n4 = model.AddPlaneNode(4, 5, 0);
        var n5 = model.AddPlaneNode(5, 0, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var b1 = model.AddMember(new Member(1, n1, n2, section, Steel) { ConnectionAtEnd = EndConnection.Pinned });
        var b2 = model.AddMember(new Member(2, n2, n3, section, Steel));
        model.AddMember(new Member(3, n4, n2, section, Steel) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        model.AddMember(new Member(4, n5, n2, Section.Plane("barra", 0.002, 1.0e-6), Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.RollerZ(n3));
        model.AddSupport(Support.Pinned(n4));
        model.AddSupport(Support.Pinned(n5));
        var loads = model.AddLoadCase(new LoadCase("cargas", includeSelfWeight: true)
            .Add(new MemberUniformLoad(b1, LoadDirection.GlobalZ, -12))
            .Add(new MemberPointLoad(b2, LoadDirection.GlobalZ, -30, 1.5))
            .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -8))
            .Add(new NodalLoad(n2, Fx: 25)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(loads) });
    }

    /// <summary>
    /// Treliça espacial só com cargas nodais: elemento Truss do OpenSees e rotações dos nós travadas pela exportação
    /// (como o Reação faz), com o aviso OPENSEES_ROTACOES_TRAVADAS.
    /// </summary>
    [Fact]
    public async Task Trelica_espacial()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var c = model.AddNode(3, 2, 3, 0);
        var top = model.AddNode(4, 2, 1, 5);
        var bar = new Section("barra", 0.0015, 1e-6, 1e-6, 1e-6);
        var id = 0;
        foreach (var n in new[] { a, b, c })
        {
            model.AddMember(new Member(++id, n, top, bar, Steel, MemberBehavior.Truss));
            model.AddSupport(Support.Pinned(n));
        }

        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(top, Fx: 30, Fy: -12, Fz: -80)));
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        var locked = Assert.Single(report.Diagnostics, d => d.Code == BridgeDiagnostics.RotationsLocked);
        Assert.Equal(new[] { 1, 2, 3, 4 }, (int[])locked["nos"]!);
    }

    /// <summary>
    /// Ligações semirrígidas de flexão nas pontas, no plano e no espaço (My e Mz), com carga uniforme na barra: o
    /// elemento formulado em forças com a mola no ponto de integração da ponta reproduz a condensação do Reação.
    /// </summary>
    [Fact]
    public async Task Ligacoes_semirrigidas()
    {
        var plane = StructuralModel.Plane();
        var p1 = plane.AddPlaneNode(1, 0, 0);
        var p2 = plane.AddPlaneNode(2, 0, 4);
        var p3 = plane.AddPlaneNode(3, 6, 4.5);
        var p4 = plane.AddPlaneNode(4, 6, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        plane.AddMember(new Member(1, p1, p2, section, Steel));
        var beam = plane.AddMember(new Member(2, p2, p3, section, Steel) { ConnectionAtStart = new EndConnection(My: 9000), ConnectionAtEnd = new EndConnection(My: 2500) });
        plane.AddMember(new Member(3, p4, p3, section, Steel) { ConnectionAtStart = new EndConnection(My: 40000) });
        plane.AddSupport(Support.Fixed(p1));
        plane.AddSupport(Support.Fixed(p4));
        var load = plane.AddLoadCase(new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -18))
            .Add(new NodalLoad(p2, Fx: 15)));
        var report = await AssertAgreesAsync(plane, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.Contains(FormulationCatalog.SemiRigid, report.Explanations);

        var space = new StructuralModel();
        var s1 = space.AddNode(1, 0, 0, 0);
        var s2 = space.AddNode(2, 0, 0, 3.5);
        var s3 = space.AddNode(3, 4, 3, 4.5);
        var s4 = space.AddNode(4, 4, 3, 0);
        space.AddMember(new Member(1, s1, s2, Profile, Steel));
        var skew = space.AddMember(new Member(2, s2, s3, Profile, Steel)
        {
            RollAngle = 0.3,
            ConnectionAtStart = new EndConnection(My: 7000, Mz: 1500),
            ConnectionAtEnd = new EndConnection(Mz: 3000),
        });
        space.AddMember(new Member(3, s4, s3, Profile, Steel));
        space.AddSupport(Support.Fixed(s1));
        space.AddSupport(Support.Fixed(s4));
        var load3 = space.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(skew, LoadDirection.GlobalZ, -10))
            .Add(new MemberUniformLoad(skew, LoadDirection.LocalY, 4))
            .Add(new NodalLoad(s3, Fx: 8, Fy: -5, Mz: 3)));
        await AssertAgreesAsync(space, new EngineAnalysis[] { new StaticAnalysis(load3) });
    }

    /// <summary>Trechos rígidos nas pontas (no eixo e excêntricos), com carga na barra deformável.</summary>
    [Fact]
    public async Task Trechos_rigidos()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 6, 0, 3);
        var n4 = model.AddNode(4, 6, 0, 0);
        model.AddMember(new Member(1, n1, n2, Profile, Steel) { OffsetAtEnd = new Vector3(0, 0, -0.3) });
        var beam = model.AddMember(new Member(2, n2, n3, Profile, Steel) { OffsetAtStart = new Vector3(0.25, 0, -0.2), OffsetAtEnd = new Vector3(-0.25, 0.1, -0.2) });
        model.AddMember(new Member(3, n4, n3, Profile, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var load = model.AddLoadCase(new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20))
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalY, 6, 2.0))
            .Add(new NodalLoad(n2, Fx: 10, Fy: 4)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
    }

    /// <summary>
    /// Apoios elásticos (molas de translação e de rotação) e recalques: deslocamento imposto num grau fixo e
    /// deslocamento do terreno sob uma mola.
    /// </summary>
    [Fact]
    public async Task Molas_e_recalques()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        var n3 = model.AddPlaneNode(3, 10, 0);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var b1 = model.AddMember(new Member(1, n1, n2, section, Steel));
        model.AddMember(new Member(2, n2, n3, section, Steel));
        model.AddSupport(new Support(n1, new[] { true, false, true, false, false, false }, new[] { 0.0, 0, 0, 0, 6000, 0 }));
        model.AddSupport(new Support(n2, new[] { false, false, false, false, false, false }, new[] { 0.0, 0, 8000, 0, 0, 0 }));
        model.AddSupport(Support.Fixed(n3));
        var load = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(b1, LoadDirection.GlobalZ, -14)));
        var settlement = model.AddLoadCase(new LoadCase("recalques")
            .Add(new SupportDisplacement(n3, Uz: -0.012, Ry: 0.002))
            .Add(new SupportDisplacement(n2, Uz: -0.02))
            .Add(new SupportDisplacement(n1, Ux: 0.003)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new StaticAnalysis(settlement) });
    }

    /// <summary>
    /// Deformação por cortante (viga de Timoshenko) no plano e no espaço, com carga uniforme e cargas nodais: a barra
    /// ElasticTimoshenkoBeam do OpenSees tem a mesma rigidez.
    /// </summary>
    [Fact]
    public async Task Deformacao_por_cortante()
    {
        var plane = StructuralModel.Plane();
        var p1 = plane.AddPlaneNode(1, 0, 0);
        var p2 = plane.AddPlaneNode(2, 1.5, 0);
        var p3 = plane.AddPlaneNode(3, 3.0, 0.4);
        var deep = Section.Plane("viga alta", 0.12, 3.6e-3, 0.10);
        var concrete = new Material("concreto", 2.5e7, 25, 1.04e7);
        var b1 = plane.AddMember(new Member(1, p1, p2, deep, concrete));
        var b2 = plane.AddMember(new Member(2, p2, p3, deep, concrete));
        plane.AddSupport(Support.Fixed(p1));
        plane.AddSupport(Support.RollerZ(p3));
        var load = plane.AddLoadCase(new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(b1, LoadDirection.GlobalZ, -100))
            .Add(new MemberUniformLoad(b2, LoadDirection.LocalZ, -60))
            .Add(new NodalLoad(p2, Fz: -250, My: 30)));
        var report = await AssertAgreesAsync(plane, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.Contains(FormulationCatalog.Shear, report.Explanations);

        var space = new StructuralModel();
        var s1 = space.AddNode(1, 0, 0, 0);
        var s2 = space.AddNode(2, 1.2, 0.5, 0.3);
        var s3 = space.AddNode(3, 2.4, 0.5, 0.3);
        var block = new Section("bloco", 0.12, 3.6e-3, 4.0e-4, 1.2e-3, 0.10, 0.09);
        var m1 = space.AddMember(new Member(1, s1, s2, block, concrete) { RollAngle = -0.4 });
        space.AddMember(new Member(2, s2, s3, block, concrete));
        space.AddSupport(Support.Fixed(s1));
        space.AddSupport(Support.Pinned(s3));
        var load3 = space.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -80))
            .Add(new MemberUniformLoad(m1, LoadDirection.LocalY, 60))
            .Add(new NodalLoad(s2, Fy: 40, Mx: 10)));
        await AssertAgreesAsync(space, new EngineAnalysis[] { new StaticAnalysis(load3) });
    }

    /// <summary>
    /// Pórtico espacial com barras inclinadas, giro de seção, fatores de rigidez, rótulas de My e de Mz em pontas
    /// diferentes e cargas nas direções locais e globais (com carga projetada).
    /// </summary>
    [Fact]
    public async Task Portico_espacial()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.5, 0.3, 3.5);
        var n3 = model.AddNode(3, 5, 1, 4.2);
        var n4 = model.AddNode(4, 5, 1, 0);
        var n5 = model.AddNode(5, 5, 5, 4.2);
        var n6 = model.AddNode(6, 5, 5, 0);
        var b1 = model.AddMember(new Member(1, n1, n2, Profile, Steel) { RollAngle = 0.7 });
        var b2 = model.AddMember(new Member(2, n2, n3, Profile, Steel) { RollAngle = -0.25, Modifiers = new StiffnessModifiers(Axial: 0.9, BendingY: 0.4, BendingZ: 0.6, Torsion: 0.1) });
        model.AddMember(new Member(3, n4, n3, Profile, Steel));
        var b4 = model.AddMember(new Member(4, n3, n5, Profile, Steel) { ConnectionAtStart = new EndConnection(My: 0), ConnectionAtEnd = new EndConnection(Mz: 0) });
        model.AddMember(new Member(5, n6, n5, Profile, Steel) { RollAngle = Math.PI / 2 });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Fixed(n6));
        var load = model.AddLoadCase(new LoadCase("cargas", includeSelfWeight: true)
            .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -12, Projected: true))
            .Add(new MemberUniformLoad(b2, LoadDirection.LocalY, 3))
            .Add(new MemberUniformLoad(b1, LoadDirection.GlobalX, 2.5))
            .Add(new MemberPointLoad(b2, LoadDirection.GlobalY, 9, 1.7))
            .Add(new MemberPointLoad(b1, LoadDirection.GlobalX, -22, 1.0))
            .Add(new MemberUniformLoad(b4, LoadDirection.LocalZ, -6))
            .Add(new MemberDistributedLoad(b1, LoadDirection.LocalZ, 5, 5, 0.5, 2.5))
            .Add(new NodalLoad(n5, Fx: 14, Fy: -6, Mz: 5)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
    }

    /// <summary>Diafragma rígido, igualdade de graus de liberdade e corpo rígido num pórtico espacial de um andar.</summary>
    [Fact]
    public async Task Restricoes_entre_nos()
    {
        var model = new StructuralModel();
        var xy = new[] { (0.0, 0.0), (6.0, 0.0), (6.0, 4.0), (0.0, 4.0) };
        var bases = xy.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        var tops = xy.Select((p, i) => model.AddNode(i + 11, p.Item1, p.Item2, 3)).ToArray();
        var id = 0;
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(++id, bases[i], tops[i], Profile, Steel));
            model.AddSupport(Support.Fixed(bases[i]));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(++id, tops[i], tops[(i + 1) % 4], Profile, Steel));
        }

        model.AddDiaphragm("piso", tops);
        var load = model.AddLoadCase(new LoadCase("vento").Add(new NodalLoad(tops[1], Fx: 30, Fy: 12)).Add(new NodalLoad(tops[3], Fz: -40)));
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.Contains(FormulationCatalog.Constraints, report.Explanations);

        // Igualdade de Uz e corpo rígido num modelo plano.
        var plane = StructuralModel.Plane();
        var p1 = plane.AddPlaneNode(1, 0, 0);
        var p2 = plane.AddPlaneNode(2, 4, 0);
        var p3 = plane.AddPlaneNode(3, 4, 0);
        var p4 = plane.AddPlaneNode(4, 8, 0);
        var p5 = plane.AddPlaneNode(5, 8.6, 0.8);
        var p6 = plane.AddPlaneNode(6, 12, 0.8);
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        plane.AddMember(new Member(1, p1, p2, section, Steel));
        plane.AddMember(new Member(2, p3, p4, section, Steel));
        plane.AddMember(new Member(3, p5, p6, section, Steel));
        plane.AddSupport(Support.Fixed(p1));
        plane.AddSupport(Support.RollerZ(p4));
        plane.AddSupport(Support.Pinned(p6));
        plane.AddEqualConstraint("junta", new[] { false, false, true, false, false, false }, p2, p3);
        plane.AddRigidBody("bloco", p4, p5);
        var load2 = plane.AddLoadCase(new LoadCase("P").Add(new NodalLoad(p2, Fz: -50)).Add(new NodalLoad(p3, Fx: 20)).Add(new NodalLoad(p5, Fz: -10, My: 6)));
        await AssertAgreesAsync(plane, new EngineAnalysis[] { new StaticAnalysis(load2) });
    }

    /// <summary>
    /// 2ª ordem: pilar em balanço com P = 0,5·Pcr e força lateral (docs/estudo-opensees.md; Timoshenko e Gere, Theory
    /// of Elastic Stability, 2ª ed., cap. 1: δ = H·(tg kL − kL)/(P·k) = 0,071506 m). Com um elemento, a transformação
    /// PDelta do OpenSees (só P-Δ) erra −14,5% e o Reação (P-δ incluído) −0,35%: a comparação acusa o desvio e o explica
    /// pelo catálogo. Com o pilar dividido em 8, os dois ficam a 0,3% um do outro.
    /// </summary>
    [Theory]
    [InlineData(1, 0.061145, 0.071259)]
    [InlineData(8, 0.071279, 0.071506)]
    public async Task Segunda_ordem_pilar_em_balanco(int elements, double openSeesTop, double reacaoTop)
    {
        const double length = 6.0, ei = 2.0e4, lateral = 10.0;
        var critical = Math.PI * Math.PI * ei / (4 * length * length);
        var model = StructuralModel.Plane();
        var material = new Material("elástico", 2.0e8);
        var section = Section.Plane("pilar", 1.0, ei / 2.0e8);
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, 0, length * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = model.AddLoadCase(new LoadCase("P + H").Add(new NodalLoad(nodes[^1], Fx: lateral, Fz: -0.5 * critical)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-6);
        var top = nodes[^1].Id;
        var a = reacao.Statics[0].Displacements[top].Ux;
        var b = opensees.Results.Statics[0].Displacements[top].Ux;
        Output.WriteLine($"{elements} elemento(s): Reação {a:F6} m, OpenSees {b:F6} m, exata 0,071506 m");
        Assert.Equal(reacaoTop, a, 5);
        Assert.Equal(openSeesTop, b, 5);
        Assert.Contains(FormulationCatalog.SecondOrder, report.Explanations);
        Assert.False(report.Agrees);
        Assert.Contains(report.Diagnostics, d => d.Code == BridgeDiagnostics.OutOfTolerance);
        var worst = report.Summaries.Single(s => s.Quantity == ComparedQuantity.Translation).MaxRelativeDifference;
        Assert.InRange(worst, elements == 1 ? 0.10 : 0.002, elements == 1 ? 0.20 : 0.005);
    }

    /// <summary>
    /// 2ª ordem numa treliça: a barra de treliça vai como barra liberada nas duas pontas com a transformação PDelta,
    /// cuja rigidez geométrica (N/L na corda) é a mesma da barra de treliça do Reação.
    /// </summary>
    [Fact]
    public async Task Segunda_ordem_em_trelica()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 4, 0);
        var n3 = model.AddPlaneNode(3, 2, 0.6);
        var bar = Section.Plane("barra", 0.001, 1e-7);
        model.AddMember(new Member(1, n1, n3, bar, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n3, bar, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n3, Fx: 5, Fz: -400)));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-7);
    }
}
