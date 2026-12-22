using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Fundações pelo assistente: a leitura devolve a verificação do <see cref="FoundationDesigner.Check"/> com as reações do
/// solver, sem conta própria. Pilar com carga axial P no topo e sem peso próprio: a reação no apoio é N = P em cada
/// combinação (equilíbrio, Martha cap. 2), e a verificação tem de ser a mesma da chamada direta com esse N.
/// </summary>
public sealed class FoundationToolsTests
{
    private const double P = 400;

    [Fact]
    public void Leitura_traz_a_verificacao_com_as_reacoes_do_calculo()
    {
        var m = new StructuralModel();
        var foot = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, foot, top, new Section("P30", 0.09, 6.75e-4, 6.75e-4, 1.1e-3), new Material("C30", 2.6e7, 0, 1.1e7)));
        m.AddSupport(Support.Fixed(foot));
        var load = m.AddLoadCase(new LoadCase("G"));
        load.Add(new NodalLoad(top, Fz: -P));
        m.AddCombination("ELU", (load, 1.4));
        m.AddCombination("ELS", (load, 1.0));
        var footing = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2, 2, 0.5, 0.05, 25000) { SoilPressure = 200 };
        m.Foundations = [footing];
        m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(4, 0.016), Stirrups = new StirrupSet(0.005, 0.15) }];
        var dir = Path.Combine(Path.GetTempPath(), "reacao-fund-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "fundacao.reacao");
        ModelFile.Save(m, path);

        var report = FoundationTools.Foundations(path);
        var row = report.Fundacoes.Single();
        Assert.Equal(("sapata isolada", 2000.0, 25.0), (row.Tipo, row.A, row.Fck));

        var direct = FoundationDesigner.Check(footing, _ => [new FoundationLoad("ELU", true, 1.4 * P), new FoundationLoad("ELS", false, P)], _ => (0, 0));
        Assert.NotEmpty(direct.Checks);
        Assert.Equal(direct.Checks.Select(c => (c.Title, c.Combination, c.Ok)),
            row.Verificacoes!.Select(c => (c.Verificacao, c.Combinacao, c.Atende)));
        Assert.Equal(direct.Checks.Select(c => Math.Round(c.Utilization, 3)), row.Verificacoes!.Select(c => c.Aproveitamento!.Value).Select(u => Math.Round(u, 3)));
        Assert.All(row.Verificacoes!, c => Assert.Null(c.Trilha));

        Assert.Equal(("4 ϕ 16", "ϕ 5 c/ 150 mm, 2 ramos"), (report.Armaduras.Single().Longitudinal, report.Armaduras.Single().Estribos));
        Assert.NotNull(FoundationTools.Foundations(path, fundacao: 1).Fundacoes.Single().Verificacoes![0].Trilha);
    }
}
