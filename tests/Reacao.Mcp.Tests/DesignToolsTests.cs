using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using ModelContextProtocol;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Verificações para o assistente (roteiro 4.1d). Viga biapoiada de 6 m, W 460 x 52,0 em A572 Gr. 50, com 20 kN/m na
/// combinação ELU: M(x) = q·x·(L − x)/2 e V(x) = q·(L/2 − x) (solução fechada, Martha, Análise de Estruturas, 2. ed.,
/// 2017, cap. 3). A ferramenta, que passa pelo solver, tem de dar o mesmo aproveitamento que a norma com esses esforços
/// escritos à mão nas mesmas seções.
/// </summary>
public sealed class DesignToolsTests
{
    internal const double L = 6, Q = 20;

    internal static StructuralModel Beam(double q = Q, string combination = "ELU")
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var load = new LoadCase("Q");
        load.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -q));
        m.AddLoadCase(load);
        m.AddCombination(combination, (load, 1.0));
        return m;
    }

    internal static string Save(StructuralModel m)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "viga.reacao");
        ModelFile.Save(m, path);
        return path;
    }

    /// <summary>Esforços da solução fechada nas seções L/20 da aba de verificações.</summary>
    private sealed class ClosedForm(double shearSign) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            Enumerable.Range(0, 21).Select(i => L * i / 20)
                .Select(x => new SectionForces(x, 0, 0, shearSign * Q * (L / 2 - x), 0, Q * x * (L - x) / 2, 0)).ToList();
    }

    [Fact]
    public void Aproveitamento_e_o_da_norma_com_os_esforcos_da_solucao_fechada()
    {
        var report = DesignTools.Checks(Save(Beam()));

        var row = Assert.Single(report.Barras);
        Assert.Equal("atende com pendência", row.Situacao); // só ELU: a flecha fica pendente (SEM_SERVICO)
        Assert.Equal("NBR 8800", row.Norma);
        Assert.Equal("ELU", row.Governa!.Combinacao);
        Assert.Null(row.Verificacoes);

        // V = resultante à esquerda da seção (docs/convencoes.md): no apoio de baixo, V(0) > 0. O sinal importa nas forças
        // localizadas do apoio (5.7): com V(0) < 0 a viga puxaria o apoio e a mesa ficaria tracionada.
        foreach (var sign in new[] { 1.0 })
        {
            var direct = Assert.Single(new SteelMemberDesigner().Check(Beam(), new ClosedForm(sign), cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(direct.Utilization, row.Aproveitamento!.Value, 6);
            Assert.Equal(direct.Governing!.Title, row.Governa.Titulo);
        }
    }

    [Fact]
    public void Com_a_barra_traz_todas_as_verificacoes_com_trilha_e_recusa_barra_inexistente()
    {
        var path = Save(Beam());

        var row = Assert.Single(DesignTools.Checks(path, barra: 1).Barras);
        Assert.NotNull(row.Verificacoes);
        Assert.True(row.Verificacoes!.Count > 1);
        Assert.All(row.Verificacoes, c => Assert.False(string.IsNullOrWhiteSpace(c.Trilha)));
        Assert.All(row.Verificacoes, c => Assert.StartsWith("ABNT NBR 8800", c.Item));
        Assert.Equal(row.Aproveitamento, row.Verificacoes.Max(c => c.Aproveitamento));

        Assert.Throws<McpException>(() => DesignTools.Checks(path, barra: 99));
    }

    [Fact]
    public void Carga_grande_nao_atende_e_sem_combinacao_ultima_avisa()
    {
        Assert.Equal("não atende", Assert.Single(DesignTools.Checks(Save(Beam(q: 400))).Barras).Situacao);

        var m = Beam(combination: "ELS");
        var report = DesignTools.Checks(Save(m));
        Assert.Empty(report.Barras);
        Assert.NotNull(report.Aviso);
    }

    [Fact]
    public void Madeira_vem_pela_NBR_7190_com_o_mesmo_resultado_da_norma()
    {
        // Viga de madeira D30, 8 × 20 cm, 3 m: a linha é a do TimberMemberDesigner (ADR 0202) com os esforços do solver.
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 3, 0, 0);
        var section = new Section("8x20", 0.016, 0.08 * Math.Pow(0.2, 3) / 12, 0.2 * Math.Pow(0.08, 3) / 12, 1e-5);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16)));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var load = new LoadCase("Q");
        load.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -2));
        m.AddLoadCase(load);
        m.AddCombination("ELU", (load, 1.4));
        var path = Save(m);

        var row = Assert.Single(DesignTools.Checks(path).Barras);

        var model = ModelFile.Load(path);
        var direct = Assert.Single(new Reacao.Codes.Timber.TimberMemberDesigner().Check(model,
            new Reacao.Editor.Results.ResultDesignForces(Reacao.Editor.Results.AnalysisRunner.Run(Reacao.Editor.Document.ModelBridge.FromModel(model), version: 0, TestContext.Current.CancellationToken)),
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("NBR 7190", row.Norma);
        Assert.Equal(direct.Utilization, row.Aproveitamento!.Value, 9);
    }
}
