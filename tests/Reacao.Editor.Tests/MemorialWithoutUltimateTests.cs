using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Sem combinação última o memorial não verifica barra nenhuma: as pendências têm de dizer isso, em vez de o documento sair
// sem elementos e sem aviso (o resumo leria "0 não atendem").
public sealed class MemorialWithoutUltimateTests
{
    [Fact]
    public void Memorial_says_members_were_not_checked_without_an_ultimate_combination()
    {
        var m = new StructuralModel();
        var steel = new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        var beam = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7) { Bounds = new SectionBounds(-0.2, 0.2, -0.08, 0.08) };
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var member = m.AddMember(new Member(1, a, b, beam, steel));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        Assert.DoesNotContain(doc.Elements, e => e.Member == 1);
        Assert.Contains(doc.Outside, l => l.Contains("Sem combinação última", StringComparison.Ordinal));
    }

    // Barra de aço sem combinação de serviço: a flecha não foi verificada e a barra fica pendente (SEM_SERVICO, 02/01/2027),
    // não "atende" com a contagem numa linha, que fica para a barra sem limite de flecha.
    [Fact]
    public void Memorial_counts_members_without_deflection_check()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var member = m.AddMember(new Member(1, a, b, ShedSweepTests.S("W 310 x 38,7"), Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.SteelGrades.A572Grade50)));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.4));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        Assert.Contains(doc.Elements, e => e.Member == 1);
        Assert.Contains(doc.Elements, e => e.Member == 1 && e.Pending && e.Notes.Any(n => n.Id == "SEM_SERVICO"));
        Assert.DoesNotContain(doc.Outside, l => l.StartsWith("1 barra(s) sem verificação de flecha", StringComparison.Ordinal));
    }
}
