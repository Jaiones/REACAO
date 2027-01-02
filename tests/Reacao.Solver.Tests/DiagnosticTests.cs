using System.Text.RegularExpressions;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Diagnósticos com código, argumentos e elementos (pedidos #14 e #15 da interface): o texto de sempre continua
/// igual e cada mensagem traz, além dele, o código da tabela de docs/diagnosticos.md, os valores da frase e os
/// elementos a apontar. Não há cálculo novo; os casos são os mínimos para provocar cada tipo de mensagem.
/// </summary>
public class DiagnosticTests
{
    [Fact]
    public void Verificacao_do_modelo_traz_codigo_e_elemento()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 0);
        model.AddMember(Frame(7, a, b));
        model.AddSupport(Support.Fixed(a));

        var issue = Assert.Single(model.Validate(), i => i.Diagnostic.Code == "BARRA_COMPRIMENTO_NULO");
        Assert.Equal("BARRA_COMPRIMENTO_NULO", issue.Code);
        Assert.Equal("A barra 7 tem comprimento nulo.", issue.Message);
        Assert.Equal(issue.Message, issue.Diagnostic.Message);
        Assert.Equal(new[] { EntityRef.Member(7) }, issue.Diagnostic.Entities);

        var coincident = Assert.Single(model.Validate(), i => i.Code == "NOS_COINCIDENTES");
        Assert.Equal(new[] { EntityRef.Node(1), EntityRef.Node(2) }, coincident.Diagnostic.Entities);

        var error = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, new LoadCase("vazio")));
        Assert.Equal("MODELO_INVALIDO", error.GetDiagnostic().Code);
        Assert.Contains(EntityRef.Member(7), error.Diagnostic.Entities);
    }

    [Fact]
    public void Categoria_antiga_continua_e_o_codigo_detalha()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 3, 0);
        model.AddMember(new Member(4, a, b, Section.Plane("sem área", 0, 1e-4), Steel));
        model.AddSupport(Support.Fixed(a));

        var issue = Assert.Single(model.Validate(), i => i.Code == "PROPRIEDADE_INVALIDA");
        Assert.Equal("BARRA_AREA_OU_E", issue.Diagnostic.Code);
        Assert.Equal(EntityRef.Member(4), Assert.Single(issue.Diagnostic.Entities));
    }

    [Fact]
    public void Observacoes_da_analise_tem_o_mesmo_texto_e_o_codigo()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var member = model.AddMember(Frame(3, a, b));
        model.AddSupport(Support.Fixed(a));

        // O aço de referência não tem coeficiente de dilatação: a temperatura não tem efeito e vira observação.
        var result = LinearStaticAnalysis.Run(model, new LoadCase("T").Add(new MemberTemperatureLoad(member, 30)));
        Assert.Equal(result.Notes, result.Diagnostics.Select(d => d.Message));
        var note = Assert.Single(result.Diagnostics, d => d.Code == "TEMPERATURA_SEM_EFEITO_BARRA");
        Assert.Equal(EntityRef.Member(3), Assert.Single(note.Entities));
    }

    [Fact]
    public void Mecanismo_aponta_o_no_e_o_grau_de_liberdade()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(new Support(a, new[] { true, true, true, true, false, true }));

        var error = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: -1))));
        var diagnostic = error.GetDiagnostic();
        Assert.Equal("MECANISMO", diagnostic.Code);
        Assert.Equal(error.Message, diagnostic.Message);
        Assert.Equal(EntityRef.Node(error.NodeId), Assert.Single(diagnostic.Entities));
        Assert.Equal(error.DegreeOfFreedom, diagnostic["grau"]);
    }

    /// <summary>
    /// Barra apoiada no sentido axial só por uma mola 10¹¹ vezes mais mole que ela (EA/L): na eliminação, o pivô do
    /// Ux da ponta é a mola, e a incógnita perde ~11 algarismos (pivô / diagonal; Bathe, Finite Element Procedures,
    /// 2ª ed., seção 8.2.6). O cálculo sai e avisa o nó.
    /// </summary>
    [Fact]
    public void Rigidez_desproporcional_avisa_o_no_mal_condicionado()
    {
        StructuralModel Build(double ratio)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var b = model.AddPlaneNode(2, 4, 0);
            var member = model.AddMember(Frame(1, a, b));
            var axial = member.Material.ElasticModulus * member.Section.Area / 4;
            model.AddSupport(new Support(a, new[] { false, true, true, true, true, true }, new[] { axial * ratio, 0, 0, 0, 0, 0 }));
            return model;
        }

        var stiff = Build(1e-11);
        var result = LinearStaticAnalysis.Run(stiff, new LoadCase("P").Add(new NodalLoad(stiff.Nodes.Single(n => n.Id == 2), Fx: 1)));
        var note = Assert.Single(result.Diagnostics, d => d.Code == "MAL_CONDICIONADO");
        Assert.Equal(EntityRef.Node(2), Assert.Single(note.Entities));
        Assert.Equal("Ux", note["grau"]);
        Assert.Equal(11.0, (double)note["algarismos"]!);

        var fine = Build(1e-3);
        Assert.DoesNotContain(LinearStaticAnalysis.Run(fine, new LoadCase("P")).Diagnostics, d => d.Code == "MAL_CONDICIONADO");
    }

    /// <summary>
    /// Caso criado depois de gerar as combinações (exemplo da frente IA: balanço com um caso "Esquecido" de −50 kN):
    /// fica fora de todas e a verificação das barras o ignora, então o verificador avisa. Caso vazio não avisa, e sem
    /// combinações nenhum caso avisa (o cálculo usa os casos soltos).
    /// </summary>
    [Fact]
    public void Caso_com_carga_fora_das_combinacoes_e_avisado()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 0, 0);
        model.AddMember(Frame3(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var dead = model.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        var forgotten = model.AddLoadCase(new LoadCase("Esquecido").Add(new NodalLoad(b, Fz: -50)));
        model.AddLoadCase(new LoadCase("Vazio"));
        Assert.DoesNotContain(ModelValidator.Validate(model), i => i.Code == "CASO_FORA_DAS_COMBINACOES");

        model.AddCombination("ELU", (dead, 1.4));
        var issue = Assert.Single(ModelValidator.Validate(model), i => i.Code == "CASO_FORA_DAS_COMBINACOES");
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("Esquecido", issue.Diagnostic["caso"]);

        model.AddCombination("ELU 2", (dead, 1.4), (forgotten, 1.5));
        Assert.DoesNotContain(ModelValidator.Validate(model), i => i.Code == "CASO_FORA_DAS_COMBINACOES");
    }

    [Fact]
    public void No_sobre_a_barra_e_parte_sem_apoio_apontam_os_elementos()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, 0, 3);
        var c = model.AddNode(3, 6, 0, 3);
        var mid = model.AddNode(4, 3, 0, 3);
        var low = model.AddNode(5, 3, 0, 0);
        model.AddMember(Frame3(1, a, b));
        model.AddMember(Frame3(2, b, c));      // viga que passa por cima do nó 4 sem se dividir
        model.AddMember(Frame3(3, low, mid));  // pilar que morre no meio da viga
        model.AddSupport(Support.Fixed(a));
        var e = model.AddNode(6, 10, 0, 0);
        var f = model.AddNode(7, 12, 0, 0);
        model.AddMember(Frame3(4, e, f));      // barra solta, longe de tudo

        var issues = ModelValidator.Validate(model);
        var onMember = Assert.Single(issues, i => i.Diagnostic.Code == "NO_SOBRE_BARRA");
        Assert.Equal(new[] { EntityRef.Node(4), EntityRef.Member(2) }, onMember.Diagnostic.Entities);
        var parts = issues.Where(i => i.Diagnostic.Code == "PARTE_SEM_APOIO").ToList();
        Assert.Equal(2, parts.Count); // o pilar solto (3) e a barra 4
        Assert.Contains(parts, i => i.Diagnostic.Entities.SequenceEqual(new[] { EntityRef.Member(3) }));
        Assert.Contains(parts, i => i.Diagnostic.Entities.SequenceEqual(new[] { EntityRef.Member(4) }));
        Assert.All(parts, i => Assert.Equal(IssueSeverity.Warning, i.Severity));
    }

    /// <summary>
    /// A diagonal só de tração cruza as longarinas sem se ligar a elas, e dividida no nó (treliça) viraria mecanismo:
    /// não há o que avisar. A mesma barra de treliça que também comprime continua com o aviso.
    /// </summary>
    [Theory]
    [InlineData(AxialLimit.TensionOnly, 0)]
    [InlineData(AxialLimit.None, 1)]
    public void Tirante_que_cruza_um_no_nao_e_avisado(AxialLimit limit, int warnings)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 6);
        var mid = model.AddNode(3, 3, 0, 3);
        var c = model.AddNode(4, 0, 0, 3);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = limit });
        model.AddMember(Frame3(2, c, mid));

        Assert.Equal(warnings, ModelValidator.Validate(model).Count(i => i.Diagnostic.Code == "NO_SOBRE_BARRA"));
    }

    [Fact]
    public void Erro_de_convergencia_traz_codigo_argumentos_e_no()
    {
        // Pilar em balanço com duas vezes a carga crítica de Euler: a 2ª ordem perde a rigidez.
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 4);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var critical = Math.PI * Math.PI * Steel.ElasticModulus * PlaneSection.InertiaY / (4 * 16);

        var error = Assert.Throws<InvalidOperationException>(() => { PDeltaAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fx: 1, Fz: -2 * critical))); });
        var diagnostic = error.GetDiagnostic();
        Assert.Equal("PDELTA_PERDA_DE_RIGIDEZ", diagnostic.Code);
        Assert.Equal(error.Message, diagnostic.Message);
        Assert.IsType<int>(diagnostic["iteracao"]);
        // O nó e a barra que chega a ele (o nó pode ser de uma divisão que a tela não mostra).
        Assert.Equal(EntityKind.Node, diagnostic.Entities[0].Kind);
        Assert.Equal([EntityKind.Member], diagnostic.Entities.Skip(1).Select(e => e.Kind));
        Assert.Contains("O nó fica em x = ", error.Message);
    }

    [Fact]
    public void Excecao_sem_codigo_proprio_tem_codigo_generico()
    {
        Assert.Equal("ERRO_ARGUMENTO", new ArgumentException("x").GetDiagnostic().Code);
        Assert.Equal("ERRO_NAO_SUPORTADO", new NotSupportedException("x").GetDiagnostic().Code);
        Assert.Equal("ERRO_CALCULO", new InvalidOperationException("x").GetDiagnostic().Code);
        Assert.Equal("x", new InvalidOperationException("x").GetDiagnostic().Message);
    }

    /// <summary>
    /// Todo código usado no núcleo e no solver está na tabela de docs/diagnosticos.md, e todo código da tabela é
    /// usado: a tabela é a fonte do dicionário da interface.
    /// </summary>
    [Fact]
    public void Codigos_documentados()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Reacao.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var literal = new Regex("\"([A-Z][A-Z0-9_]{3,})\"");
        var used = new[] { "src/Reacao.Core", "src/Reacao.Solver" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root!.FullName, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => literal.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .ToHashSet();
        var doc = File.ReadAllText(Path.Combine(root!.FullName, "docs", "diagnosticos.md"));
        var documented = new Regex("`([A-Z][A-Z0-9_]{3,})`").Matches(doc).Select(m => m.Groups[1].Value).ToHashSet();

        Assert.Empty(used.Except(documented).OrderBy(c => c));
        Assert.Empty(documented.Except(used).OrderBy(c => c));
    }

    /// <summary>
    /// A lista de verificações (pedido da interface, 03/12) cobre a tabela "Verificação do modelo" de
    /// docs/diagnosticos.md: cada código está numa só verificação, com a sua categoria, e cada categoria numa só.
    /// </summary>
    [Fact]
    public void Verificacoes_cobrem_todos_os_codigos()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Reacao.sln")))
        {
            root = root.Parent;
        }

        var doc = File.ReadAllText(Path.Combine(root!.FullName, "docs", "diagnosticos.md"));
        var start = doc.IndexOf("## Verificação do modelo", StringComparison.Ordinal);
        var section = doc[start..doc.IndexOf("\n## ", start + 5, StringComparison.Ordinal)];
        var rows = new Regex(@"^\| `([A-Z_]+)` \| `([A-Z_]+)` \|", RegexOptions.Multiline).Matches(section)
            .Select(m => (Code: m.Groups[1].Value, Category: m.Groups[2].Value)).ToList();
        Assert.True(rows.Count > 50);

        var checks = ModelValidator.Checks;
        Assert.Equal(checks.Count, checks.Select(c => c.Code).Distinct().Count());
        Assert.Equal(checks.Sum(c => c.Categories.Count), checks.SelectMany(c => c.Categories).Distinct().Count());
        Assert.Equal(checks.Sum(c => c.Diagnostics.Count), checks.SelectMany(c => c.Diagnostics).Distinct().Count());
        Assert.Equal(rows.Select(r => r.Code).OrderBy(c => c), checks.SelectMany(c => c.Diagnostics).OrderBy(c => c));
        foreach (var (code, category) in rows)
        {
            Assert.Contains(category, checks.Single(c => c.Diagnostics.Contains(code)).Categories);
        }

        var model = StructuralModel.Plane();
        model.AddNode(1, 0, 0, 0);
        var issues = model.Validate();
        Assert.True(checks.Single(c => c.Code == "ELEMENTOS").Failed(issues));
        Assert.True(checks.Single(c => c.Code == "APOIOS").Failed(issues));
        Assert.False(checks.Single(c => c.Code == "CASCAS").Failed(issues));
    }
}
