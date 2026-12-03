using System.Text.RegularExpressions;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Catálogo das diferenças de formulação, códigos de diagnóstico e a documentação pública em docs/opensees.</summary>
public class CatalogAndDocsTests
{
    private static string Doc(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Reacao.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!.FullName, "docs", "opensees", name));
    }

    [Fact]
    public void Catalogo_cobre_as_diferencas_pedidas_com_explicacao_e_referencia()
    {
        var ids = FormulationCatalog.All.Select(d => d.Id).ToArray();
        Assert.Equal(ids.Distinct().Count(), ids.Length);
        foreach (var required in new[] { "cortante", "segunda-ordem", "casca", "fibras", "massa" })
        {
            Assert.Contains(required, ids);
        }

        foreach (var d in FormulationCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.TitlePtBr));
            Assert.False(string.IsNullOrWhiteSpace(d.TitleEnUs));
            Assert.True(d.ExplanationPtBr.Length > 80, d.Id);
            Assert.True(d.ExplanationEnUs.Length > 40, d.Id);
            Assert.False(string.IsNullOrWhiteSpace(d.Reacao));
            Assert.False(string.IsNullOrWhiteSpace(d.OpenSees));
            Assert.False(string.IsNullOrWhiteSpace(d.ExpectedEffect));
            Assert.NotEmpty(d.Affects);
            Assert.NotEmpty(d.References);
            foreach (var r in d.References)
            {
                Assert.False(string.IsNullOrWhiteSpace(r.Authors));
                Assert.False(string.IsNullOrWhiteSpace(r.Title));
                Assert.True(r.Year is > 1900 and < 2100);

                // Livro: edição e capítulo; artigo: páginas. O que não foi conferido no exemplar fica marcado.
                Assert.True(r.Chapter is not null || r.Pages is not null, r.Id);
                if (!r.Verified)
                {
                    Assert.Contains("conferir", r.ToString());
                }
            }
        }

        // A mesma fonte aparece sempre igual (um registro por identificador).
        foreach (var group in FormulationCatalog.All.SelectMany(d => d.References).GroupBy(r => r.Id))
        {
            Assert.Single(group.Distinct());
        }
    }

    [Fact]
    public void Diferencas_aplicaveis_seguem_o_modelo_e_as_analises()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 4, 0, 3);
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 0, 7.85);
        model.AddMember(new Member(1, n1, n2, new Section("s", 0.01, 1e-4, 1e-4, 1e-5, 0.008, 0.008), steel));
        model.AddMember(new Member(2, n2, n3, new Section("s", 0.01, 1e-4, 1e-4, 1e-5), steel) { ConnectionAtEnd = new EndConnection(My: 500) });
        model.AddSupport(Support.Fixed(n1));
        var load = model.AddLoadCase(new LoadCase("G"));
        Assert.Equal(new[] { "cortante", "ligacao-semirrigida" }, FormulationCatalog.Applicable(model, new EngineAnalysis[] { new StaticAnalysis(load) }).Select(d => d.Id));
        Assert.Equal(
            new[] { "cortante", "segunda-ordem", "flambagem", "massa", "ligacao-semirrigida" },
            FormulationCatalog.Applicable(model, new EngineAnalysis[] { new StaticAnalysis(load, true), new BucklingRequest(load), new ModalRequest(3) }).Select(d => d.Id));
        Assert.DoesNotContain(FormulationCatalog.Mass, FormulationCatalog.Applicable(model, new EngineAnalysis[] { new ModalRequest(3, new ModalOptions { MaterialMass = false }) }));
        model.AddEqualConstraint("junta", new[] { true, false, false, false, false, false }, n2, n3);
        Assert.Contains(FormulationCatalog.Constraints, FormulationCatalog.Applicable(model, new EngineAnalysis[] { new StaticAnalysis(load) }));
    }

    [Fact]
    public void Diferencas_de_formulacao_documentadas()
    {
        var doc = Doc("diferencas-de-formulacao.md");
        foreach (var d in FormulationCatalog.All)
        {
            Assert.Contains($"`{d.Id}`", doc);
            Assert.Contains(d.TitlePtBr, doc);
            foreach (var r in d.References)
            {
                Assert.Contains(r.Title, doc);
            }
        }
    }

    /// <summary>
    /// Todo código de diagnóstico da ponte está em docs/opensees/diagnosticos.md e todo código de lá existe, com os
    /// mesmos marcadores de argumento nas duas línguas (o equivalente, para a ponte, de DiagnosticTests.Codigos_documentados).
    /// </summary>
    [Fact]
    public void Codigos_documentados()
    {
        var doc = Doc("diagnosticos.md");
        var documented = new Regex("`((?:OPENSEES|COMPARACAO)_[A-Z0-9_]+)`").Matches(doc).Select(m => m.Groups[1].Value).ToHashSet();
        var used = BridgeDiagnostics.Templates.Keys.ToHashSet();
        Assert.Empty(used.Except(documented).OrderBy(c => c));
        Assert.Empty(documented.Except(used).OrderBy(c => c));

        var constants = typeof(BridgeDiagnostics).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        Assert.Equal(constants.OrderBy(c => c), used.OrderBy(c => c));

        var marker = new Regex("\\{([a-z]+)\\}");
        foreach (var (code, (pt, en)) in BridgeDiagnostics.Templates)
        {
            Assert.Equal(marker.Matches(pt).Select(m => m.Value).OrderBy(x => x), marker.Matches(en).Select(m => m.Value).OrderBy(x => x));
            Assert.Contains(pt, doc);
            Assert.Contains(en, doc);
            _ = code;
        }
    }

    [Fact]
    public void Diagnostico_preenche_os_argumentos_nos_dois_idiomas()
    {
        var d = BridgeDiagnostics.Create(BridgeDiagnostics.NewerVersion, ("nova", "3.9.0"), ("instalada", "3.8.0.0"));
        Assert.Equal("OPENSEES_VERSAO_NOVA", d.Code);
        Assert.Equal("Há uma versão mais nova do OpenSeesPy no PyPI: 3.9.0 (instalada: 3.8.0.0).", d.Message);
        Assert.Equal("A newer OpenSeesPy is available on PyPI: 3.9.0 (installed: 3.8.0.0).", BridgeDiagnostics.Text(d, "en-US"));
        Assert.Equal(d.Message, BridgeDiagnostics.Text(d, "pt-BR"));
        Assert.Equal("3.9.0", d["nova"]);
    }

    [Fact]
    public void Tabela_de_correspondencia_cita_os_comandos_que_o_exportador_gera()
    {
        var doc = Doc("correspondencia.md");
        foreach (var command in new[]
                 {
                     "elasticBeamColumn", "ElasticTimoshenkoBeam", "forceBeamColumn", "Truss", "zeroLength", "geomTransf", "-jntOffset", "-releasey", "-releasez",
                     "equalDOF", "rigidDiaphragm", "rigidLink", "beamUniform", "beamPoint", "sp(nó", "ops.mass", "-cMass", "PDelta", "eigen", "globalForce", "nodeReaction",
                 })
        {
            Assert.Contains(command, doc);
        }
    }
}
