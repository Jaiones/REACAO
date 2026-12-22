using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Exportador sem rodar o OpenSees: script determinístico, conteúdo e bloqueio do que não tem equivalente.</summary>
public class ExporterTests
{
    private static readonly Material Steel = new("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
    private static readonly Section Profile = new("perfil", 0.008, 1.2e-4, 4.0e-5, 6.0e-7);

    private static StructuralModel Frame(out Member beam, out LoadCase load, ModelSpace space = ModelSpace.PlaneXZ)
    {
        var model = new StructuralModel(space);
        var n1 = model.AddNode(10, 0, 0, 0);
        var n2 = model.AddNode(20, 0, 0, 3);
        var n3 = model.AddNode(30, 5, 0, 3);
        model.AddMember(new Member(1, n1, n2, Profile, Steel));
        beam = model.AddMember(new Member(2, n2, n3, Profile, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n3));
        load = model.AddLoadCase(new LoadCase("vento \"X\"").Add(new NodalLoad(n2, Fx: 10)).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8)));
        return model;
    }

    private static string[] Blocked(ExportResult export) =>
        export.Blocking.Where(d => d.Code == BridgeDiagnostics.NoEquivalent).Select(d => (string)d["recurso"]!).ToArray();

    [Fact]
    public void Script_deterministico_e_sem_dependencia_alem_do_openseespy()
    {
        var a = OpenSeesExporter.Export(Frame(out _, out var la), new EngineAnalysis[] { new StaticAnalysis(la), new ModalRequest(2) });
        var b = OpenSeesExporter.Export(Frame(out _, out var lb), new EngineAnalysis[] { new StaticAnalysis(lb), new ModalRequest(2) });
        Assert.True(a.Supported);
        Assert.Equal(a.Script, b.Script);
        Assert.DoesNotContain("\r", a.Script);
        var imports = a.Script!.Split('\n').Where(l => l.StartsWith("import ", StringComparison.Ordinal) || l.StartsWith("from ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "import json", "import math", "import platform", "import sys", "import openseespy.opensees as ops" }, imports);
        Assert.Contains("https://opensees.berkeley.edu/OpenSees/copyright.php", a.Script);
    }

    [Fact]
    public void Modelo_plano_vai_como_espacial_com_os_eixos_do_Reacao()
    {
        var export = OpenSeesExporter.Export(Frame(out _, out var load), new EngineAnalysis[] { new StaticAnalysis(load) });
        var script = export.Script!;
        Assert.Contains("ops.model('basic', '-ndm', 3, '-ndf', 6)", script);
        Assert.Contains("ops.node(20, 0.0, 0.0, 3.0)", script);
        Assert.Contains("_fixa(10, [1, 1, 1, 1, 1, 1], soltos)", script);
        Assert.Contains("_fixa(20, [0, 1, 0, 1, 0, 1], soltos)", script);
        Assert.Contains("_fixa(30, [1, 1, 1, 1, 0, 1], soltos)", script);

        // Viga horizontal: o z local do Reação (0; 0; 1) é o vetor do plano x-z; pilar: (−1; 0; 0).
        Assert.Contains("ops.geomTransf('PDelta' if transformacao == 'PDeltaNL' else transformacao, 2, 0.0, 0.0, 1.0)", script);
        Assert.Contains("ops.geomTransf('PDelta' if transformacao == 'PDeltaNL' else transformacao, 1, -1.0, 0.0, 0.0)", script);
        Assert.Contains("ops.load(20, 10.0, 0.0, 0.0, 0.0, 0.0, 0.0)", script);
        Assert.Contains("ops.eleLoad('-ele', 2, '-type', '-beamUniform', 0.0, -8.0, 0.0)", script);
        Assert.Contains("\"vento \\\"X\\\"\"", script);
        Assert.Equal(BridgeDiagnostics.PlaneAsSpace, Assert.Single(export.Notes).Code);
    }

    [Fact]
    public void Rotacoes_sem_rigidez_sao_travadas_com_aviso()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 4, 0);
        var n3 = model.AddPlaneNode(3, 2, 2);
        var bar = Section.Plane("barra", 0.001, 1e-7);
        model.AddMember(new Member(1, n1, n3, bar, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n3, bar, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n3, Fz: -10)));
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        var locked = Assert.Single(export.Notes, d => d.Code == BridgeDiagnostics.RotationsLocked);
        Assert.Equal(new[] { 1, 2, 3 }, (int[])locked["nos"]!);
        Assert.Equal(new[] { EntityRef.Node(1), EntityRef.Node(2), EntityRef.Node(3) }, locked.Entities);
        Assert.Contains("_fixa(3, [0, 1, 0, 1, 1, 1], soltos)", export.Script);
        Assert.Contains("ops.element('corotTruss' if transformacao == 'Corotational' else 'Truss', 1, 1, 3,", export.Script);
    }

    [Fact]
    public void O_que_nao_tem_equivalente_bloqueia_com_a_lista_completa()
    {
        var model = Frame(out var beam, out _, ModelSpace.Space);
        var n4 = model.AddNode(40, 5, 4, 3);
        var n5 = model.AddNode(50, 0, 4, 3);
        var tapered = model.AddMember(new Member(3, model.GetNode(30), n4, Profile, Steel) { SectionAtEnd = Profile with { InertiaY = 3.0e-4 } });
        model.AddMember(new Member(4, n4, n5, Profile, Steel) { Foundation = new ElasticFoundation(Kz: 5000) });
        model.AddMember(new Member(5, n5, model.GetNode(20), Profile, Steel) { AxialLimit = AxialLimit.TensionOnly, ConnectionAtStart = new EndConnection(Fx: 0) });
        model.AddShell(new ShellElement(1, model.GetNode(20), model.GetNode(30), n4, n5, 0.1, Steel));
        var load = model.AddLoadCase(new LoadCase("misto")
            .Add(new MemberTemperatureLoad(beam, 20))
            .Add(new MemberPointMoment(beam, LoadDirection.LocalY, 5, 1))
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -2, -6)));
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[]
        {
            new StaticAnalysis(load),
            new BucklingRequest(load),
            new ModalRequest(2, new ModalOptions { RotaryInertia = true }),
        });

        Assert.False(export.Supported);
        Assert.Null(export.Script);
        Assert.Equal(BridgeDiagnostics.ModeBlocked, export.Blocking[0].Code);
        var features = Blocked(export);
        Assert.Equal(features.Length, (int)export.Blocking[0]["quantidade"]!);
        foreach (var expected in new[]
                 {
                     "flambagem com cascas ou sólidos (caso \"misto\")",
                     "barra de seção variável em 2ª ordem ou flambagem",
                     "base elástica fora da estática de 1ª ordem",
                     "barra de pórtico só de tração ou só de compressão",
                     "barra de um só sentido em análise de flambagem",
                     "liberação ou mola de força normal ou cortante com análise modal",
                     "momento, temperatura ou variação de comprimento na barra fora da estática de 1ª ordem (caso \"misto\")",
                     "inércia de rotação da seção na massa (viga de Rayleigh)",
                 })
        {
            Assert.Contains(expected, features);
        }

        // Cada bloqueio aponta os elementos e explica o motivo; nada vem sem motivo.
        var taperedBlock = export.Blocking.Single(d => (string?)d["recurso"] == "barra de seção variável em 2ª ordem ou flambagem");
        Assert.Equal(new[] { EntityRef.Member(tapered.Id) }, taperedBlock.Entities);
        Assert.All(export.Blocking.Skip(1), d => Assert.False(string.IsNullOrWhiteSpace((string)d["motivo"]!)));
        Assert.Equal(features.OrderBy(f => f, StringComparer.Ordinal), features);
    }

    /// <summary>
    /// Limites do OpenSeesPy 3.8 achados na validação: carga concentrada em barra de Timoshenko (ignorada) e em barra
    /// com ligação semirrígida (integração por pontos de Gauss). Na 1ª ordem passam pelas forças de engastamento; na 2ª
    /// ordem bloqueiam. A carga concentrada ou parcial em barra com rótula vai com nó duplicado.
    /// </summary>
    [Fact]
    public void Limites_do_OpenSees_achados_na_validacao_bloqueiam()
    {
        string[] Features(Func<Node, Node, Member> create, Func<Member, LoadCase> loads, bool secondOrder = false)
        {
            var model = StructuralModel.Plane();
            var n1 = model.AddPlaneNode(1, 0, 0);
            var n2 = model.AddPlaneNode(2, 5, 0);
            var member = model.AddMember(create(n1, n2));
            model.AddSupport(Support.Fixed(n1));
            model.AddSupport(Support.Fixed(n2));
            var load = model.AddLoadCase(loads(member));
            return Blocked(OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load, secondOrder) }));
        }

        var plain = Section.Plane("perfil", 0.008, 1.2e-4);
        var shear = Section.Plane("perfil", 0.008, 1.2e-4, 0.006);
        LoadCase Point(Member m) => new LoadCase("c").Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -10, 2));
        LoadCase Partial(Member m) => new LoadCase("c").Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -10, -10, 1, 3));
        LoadCase Uniform(Member m) => new LoadCase("c").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -10));

        // Rótula com carga concentrada ou parcial: exportada com nó duplicado (ver PendingFeaturesBridgeTests).
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtEnd = EndConnection.Pinned }, Point));
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtEnd = EndConnection.Pinned }, Partial));
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtEnd = EndConnection.Pinned }, Uniform));
        // Timoshenko e semirrígida: na 1ª ordem a carga vai pelas forças de engastamento; na 2ª ordem bloqueia.
        Assert.Empty(Features((a, b) => new Member(1, a, b, shear, Steel), Point));
        Assert.Equal(new[] { "carga concentrada em barra com deformação por cortante, em 2ª ordem ou flambagem (caso \"c\")" }, Features((a, b) => new Member(1, a, b, shear, Steel), Point, secondOrder: true));
        Assert.Empty(Features((a, b) => new Member(1, a, b, shear, Steel), Uniform));
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtStart = new EndConnection(My: 5000) }, Point));
        Assert.Equal(new[] { "carga concentrada em barra com ligação semirrígida, em 2ª ordem ou flambagem (caso \"c\")" }, Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtStart = new EndConnection(My: 5000) }, Point, secondOrder: true));
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel) { ConnectionAtStart = new EndConnection(My: 5000) }, Uniform));
        Assert.Empty(Features((a, b) => new Member(1, a, b, plain, Steel), Partial));
    }

    [Fact]
    public void Modelo_invalido_devolve_os_erros_do_verificador()
    {
        var model = StructuralModel.Plane();
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new ModalRequest(1) });
        Assert.False(export.Supported);
        Assert.Contains(export.Blocking, d => d.Code == "MODELO_VAZIO");
    }

    [Fact]
    public void Ligacao_semirrigida_usa_elemento_formulado_em_forcas_e_mola_de_apoio_usa_zeroLength()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 4, 0);
        model.AddMember(new Member(1, n1, n2, Section.Plane("perfil", 0.008, 1.2e-4), Steel) { ConnectionAtStart = new EndConnection(My: 2500) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(new Support(n2, new[] { false, false, false, false, false, false }, new[] { 0.0, 0, 8000, 0, 0, 0 }));
        var load = model.AddLoadCase(new LoadCase("recalque").Add(new SupportDisplacement(n2, Uz: -0.01)).Add(new SupportDisplacement(n1, Ry: 0.001)));
        var script = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }).Script!;
        Assert.Contains("ops.uniaxialMaterial('Elastic', 2, 10000.0)  # mola My inicial da barra 1: k·L", script);
        Assert.Contains("ops.beamIntegration('UserDefined', 1, 4, 2, 1, 1, 1, 0.0, GAUSS[0], GAUSS[1], GAUSS[2], 1.0, PESOS[0], PESOS[1], PESOS[2])", script);
        Assert.Contains("ops.element('forceBeamColumn', 1, 1, 2, 1, 1,", script);
        Assert.Contains("ops.node(3, 4.0, 0.0, 0.0)  # terreno das molas do nó 2", script);
        Assert.Contains("ops.element('zeroLength', 2, 3, 2, '-mat', 1, '-dir', 3)", script);
        Assert.Contains("ops.sp(3, 3, -0.01)  # recalque Uz do nó 2", script);
        Assert.Contains("ops.sp(1, 5, 0.001)  # recalque Ry do nó 1", script);
        Assert.Contains("RECALQUES_0 = {(1, 5), (3, 3)}", script);
    }

    [Fact]
    public void Nada_do_OpenSees_entra_no_projeto()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Reacao.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var project = File.ReadAllText(Path.Combine(root!.FullName, "src", "Reacao.OpenSees", "Reacao.OpenSees.csproj"));
        Assert.DoesNotContain("PackageReference", project);
        var files = Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "Reacao.OpenSees"), "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(Path.GetExtension)
            .Distinct()
            .OrderBy(e => e)
            .ToArray();
        Assert.Equal(new[] { ".cs", ".csproj" }, files);
        Assert.False(File.Exists(Path.Combine(root.FullName, ".gitmodules")));
    }

    /// <summary>
    /// Cargas concentrada e de lado na casca, com solução fechada: num retângulo 2 × 1 m a força se divide pelas funções
    /// bilineares, e a carga linear no lado de comprimento L dá (2·q1 + q2)·L/6 e (q1 + 2·q2)·L/6 (Cook, Malkus e Plesha,
    /// 3ª ed., forças nodais consistentes). Ponto fora do elemento bloqueia.
    /// </summary>
    [Fact]
    public void Carga_concentrada_e_de_lado_na_casca()
    {
        var model = new StructuralModel();
        var nodes = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 2, 0, 0), model.AddNode(3, 2, 1, 0), model.AddNode(4, 0, 1, 0) };
        var shell = model.AddShell(new ShellElement(1, nodes[0], nodes[1], nodes[2], nodes[3], 0.1, PendingFeaturesBridgeTests.Concrete));
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[3]));
        string Script(LoadCase c) => OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(c) }).Script!;

        var point = Script(new LoadCase("P").Add(new ShellPointLoad(shell, new Vector3(0.5, 0.25, 0), new Vector3(0, 0, -16))));
        Assert.Contains("ops.load(1, 0.0, 0.0, -9.0,", point);
        Assert.Contains("ops.load(2, 0.0, 0.0, -3.0,", point);
        Assert.Contains("ops.load(3, 0.0, 0.0, -1.0,", point);
        Assert.Contains("ops.load(4, 0.0, 0.0, -3.0,", point);

        var edge = Script(new LoadCase("q").Add(new ShellEdgeLoad(shell, 0, new Vector3(0, 0, -3)) { ForceAtEnd = new Vector3(0, 0, -9) }));
        Assert.Contains("ops.load(1, 0.0, 0.0, -5.0,", edge);
        Assert.Contains("ops.load(2, 0.0, 0.0, -7.0,", edge);

        var outside = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(new LoadCase("fora").Add(new ShellPointLoad(shell, new Vector3(2.1, 0.5, 0), new Vector3(0, 0, -1)))) });
        Assert.Contains("força concentrada fora da casca (caso \"fora\")", Blocked(outside));
    }

    /// <summary>
    /// Tirantes em 2ª ordem (issue #101): o galpão com diagonais só de tração exporta; o peso do tirante vai aos nós e
    /// as forças de engastamento vão para a tabela que o script soma às pontas. A flambagem com
    /// tirantes continua bloqueada.
    /// </summary>
    [Fact]
    public void Tirantes_em_2a_ordem()
    {
        var shed = TensionBracingBridgeTests.Shed();
        var elu02 = LoadCase.FromCombination(shed.Combinations.Single(c => c.Name.StartsWith("ELU 02", StringComparison.Ordinal)));
        var export = OpenSeesExporter.Export(shed, new EngineAnalysis[] { new StaticAnalysis(elu02, SecondOrder: true) });
        Assert.True(export.Supported, string.Join(" | ", export.Blocking.Select(d => d.Message)));
        Assert.Contains("ENGASTAMENTO = {0: {'40': [", export.Script);
        Assert.Contains("('dispBeamColumn', 40,", export.Script);
        Assert.Contains("ops.section('Aggregator'", export.Script);
        var tcl = OpenSeesExporter.Export(shed, new EngineAnalysis[] { new StaticAnalysis(elu02, SecondOrder: true) }, ScriptLanguage.Tcl);
        Assert.Contains("set ENGASTAMENTO [dict create 0 {40 {", tcl.Script);

        var buckling = OpenSeesExporter.Export(shed, new EngineAnalysis[] { new BucklingRequest(elu02) });
        Assert.Contains(buckling.Blocking, d => (string?)d["recurso"] == "barra de um só sentido em análise de flambagem");

        var (braced, load) = PendingFeaturesBridgeTests.Braced();
        var struts = OpenSeesExporter.Export(braced, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) });
        Assert.True(struts.Supported, string.Join(" | ", struts.Blocking.Select(d => d.Message)));
    }
}
