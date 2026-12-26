using Reacao.Editor.Scene;
using Reacao.Editor.Results;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Gerador de treliça plana (roteiro 5.2c). Contagens pela conta fechada, com n painéis: Pratt e Howe de banzos
/// paralelos têm 2(n + 1) nós e 4n + 1 barras (n de cada banzo, n + 1 montantes, n diagonais); a Warren, n/2 + 1 nós na
/// base e n/2 + 2 no topo. Toda treliça gerada é isostática: barras + 3 reações = 2 × nós (regra de Maxwell para a
/// treliça plana, b + r = 2j: Hibbeler, Structural Analysis, 8ª ed., seção 3.2).
/// </summary>
public sealed class TrussGeneratorTests
{
    private const string Profile = "W 150 x 13,0";

    private static ModelDocument Truss(string modelo, int paineis, double apoio, double meio) =>
        Proposal.Create(ModelDocument.Empty(), "teste", "", [new TrussOp(modelo, 12, paineis, apoio, meio, Profile, Profile, "MR250")]).Preview;

    [Theory]
    [InlineData("pratt", 6, 4 * 6 + 1, 2 * 7)]
    [InlineData("howe", 6, 4 * 6 + 1, 2 * 7)]
    [InlineData("warren", 6, 3 + 4 + 2 + 6, 4 + 5)]
    public void Banzos_paralelos_tem_as_contagens_da_conta_fechada(string modelo, int paineis, int barras, int nos)
    {
        var d = Truss(modelo, paineis, 1.5, 1.5);

        Assert.Equal(barras, d.Members.Count);
        Assert.Equal(nos, d.Nodes.Count);
    }

    [Theory]
    [InlineData("pratt", 1.5, 1.5)]
    [InlineData("howe", 1, 2.5)]
    [InlineData("warren", 1.5, 1.5)]
    [InlineData("pratt", 0, 2)]
    [InlineData("warren", 0, 2)]
    public void Toda_trelica_gerada_e_isostatica(string modelo, double apoio, double meio)
    {
        var d = Truss(modelo, 8, apoio, meio);

        Assert.Equal(2 * d.Nodes.Count, d.Members.Count + 3);
        Assert.All(d.Members.Values, m => Assert.Equal(MemberKinds.Of(MemberKind.Truss), (m.Behavior, m.AxialLimit)));
        // Rótula e rótula móvel nas pontas; os demais nós, travados só fora do plano (Dy) no modelo espacial.
        var plane = new bool[] { false, true, false, false, false, false };
        Assert.Equal(2, d.Supports.Values.Count(s => !s.Fixes.SequenceEqual(plane)));
        Assert.Equal(d.Nodes.Count - 2, d.Supports.Values.Count(s => s.Fixes.SequenceEqual(plane)));
    }

    [Fact]
    public void Pratt_desce_para_o_meio_e_howe_sobe()
    {
        // No primeiro painel (x de 0 a 2 m): a Pratt liga o topo em x = 0 à base em x = 2; a Howe, a base em 0 ao topo em 2.
        static bool Has(ModelDocument d, double x1, double z1, double x2, double z2) => d.Members.Values.Any(m =>
            Math.Abs(m.Start.X - x1) < 1e-9 && Math.Abs(m.Start.Z - z1) < 1e-9 && Math.Abs(m.End.X - x2) < 1e-9 && Math.Abs(m.End.Z - z2) < 1e-9);

        Assert.True(Has(Truss("pratt", 6, 1.5, 1.5), 0, 1.5, 2, 0));
        Assert.True(Has(Truss("howe", 6, 1.5, 1.5), 0, 0, 2, 1.5));
    }

    [Fact]
    public void Triangular_tem_o_banzo_superior_em_duas_aguas_retas()
    {
        // Tesoura de 12 m, 6 painéis, 2 m no meio: z = 2·(1 − |2t − 1|), reta de 0 a 2 m; nós gravados ao décimo de mm (t = 1/6 dá 2/3 m, não a parábola 1,11 m).
        var d = Truss("howe", 6, 0, 2);

        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 2) < 1e-9 && Math.Abs(n.Z - 2.0 / 3) < 1e-3);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 4) < 1e-9 && Math.Abs(n.Z - 4.0 / 3) < 1e-3);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 10) < 1e-9 && Math.Abs(n.Z - 2.0 / 3) < 1e-3);
    }

    [Fact]
    public void Banzo_curvo_passa_pela_parabola_e_apoios_sao_rotula_e_rotula_movel()
    {
        var d = Truss("pratt", 4, 1, 3);

        // z(x) = 1 + (3 − 1)·4·t·(1 − t): t = 1/4 dá 2,5 m e t = 1/2 dá 3 m.
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 3) < 1e-9 && Math.Abs(n.Z - 2.5) < 1e-9);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 6) < 1e-9 && Math.Abs(n.Z - 3) < 1e-9);
        var supports = d.Supports.Where(s => s.Value.Fixes[2]).OrderBy(s => d.Nodes[s.Key].X).Select(s => s.Value.Fixes).ToList();
        Assert.Equal([true, true, true, false, false, false], supports[0]);
        Assert.Equal([false, true, true, false, false, false], supports[1]);
    }

    [Fact]
    public void Recusa_paineis_impares_e_modelo_desconhecido_e_aplica_num_passo()
    {
        Assert.Throws<ProposalException>(() => Truss("pratt", 5, 1, 1));
        Assert.Throws<ProposalException>(() => Truss("fink", 6, 1, 1));

        var s = new DocumentSession();
        Assert.True(Proposal.Create(s.Document, "script", "treliça", [new TrussOp("howe", 12, 6, 1, 1, Profile, Profile, "MR250")]).Apply(s.History, [0]));
        Assert.Equal(25, s.Document.Members.Count);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.Members);
    }

    [Fact]
    public void Trelica_copiada_para_fora_do_plano_calcula()
    {
        // Relato dos Bugs (26/12): com a treliça passada a modelo plano XZ, a matriz de 5 m em Y travava o cálculo. No modelo
        // espacial, com os nós travados fora do plano, as cópias levam os apoios e calculam.
        var d = Truss("pratt", 6, 1.5, 1.5);
        Assert.Equal(ModelSpace.Space, d.Space);
        var all = SelectionSet.Of(members: [.. d.Members.Keys], nodes: [.. d.Nodes.Keys]);
        d = DrawEdits.Array(all, new Vec3(0, 5, 0), 2).Apply(d);
        d = d with
        {
            LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, "G", true, 1.0, []) { Nature = LoadNature.Permanent }),
            NextLoadCaseKey = d.NextLoadCaseKey + 1,
        };
        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, m => m.Severity == MessageSeverity.Error);
        Assert.Equal(3 * 2, d.Supports.Values.Count(s => s.Fixes[2]));
    }
}
