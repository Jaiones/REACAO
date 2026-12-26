using Reacao.Connections.Design;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Treliça de cobertura gerada, de tubos, passada pela troca pelo mais leve: todas as barras verificadas e atendendo depois
/// de aceitar, inclusive a flecha da treliça inteira (grupo de flecha do banzo inferior, L/250). A troca com análise P-Delta
/// atende também com os esforços de 1ª ordem.
/// </summary>
/// <remarks>
/// Treliça de 24 m com 12 painéis e 2 m de altura, espaçada de 6 m. Cargas de teste: 0,30 kN/m² de telha e terças mais o
/// peso próprio, sobrecarga de 0,25 kN/m² (ABNT NBR 8800:2024, B.5.1) e sucção de 0,5 kN/m², aplicadas no banzo superior.
/// Combinações da ABNT NBR 8681 com γ_g = 1,25 ou 1,0, γ_q = 1,5 e γ_w = 1,4.
/// </remarks>
public sealed class TrussOptimizeTests(ITestOutputHelper output)
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    private static ModelDocument Truss(TrussPattern pattern, string chord, string web)
    {
        var doc = GeneratorEdits.Truss(new Vec3(0, 0, 6), pattern, 24, 12, 2, 2, false, S(chord), S(web), SteelGrades.A572Grade50.ToCoreMaterial())
            .Apply(ModelDocument.Empty());
        // Fora do plano: nós travados em Y (terças no banzo superior, contraventamento no inferior), o que a treliça plana
        // sozinha não tem; os apoios ficam como o gerador pôs.
        var free = doc.Nodes.Keys.Where(id => !doc.Supports.ContainsKey(id)).ToList();
        doc = DrawEdits.SetSupportsCustom(free, [false, true, false, false, false, false], [0, 0, 0, 0, 0, 0]).Apply(doc);
        var m = ModelBridge.ToModel(doc);
        var upper = m.Members.Where(x => x.Start.Z > 6 + 1e-6 && x.End.Z > 6 + 1e-6).ToList();
        void Case(string name, LoadNature nature, double q, bool sw)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in upper)
                c.Add(new MemberUniformLoad(x, LoadDirection.GlobalZ, q * 6));
            m.AddLoadCase(c);
        }

        Case("G", LoadNature.Permanent, -0.30, true);
        Case("Q", LoadNature.Variable, -0.25, false);
        Case("V", LoadNature.Variable, 0.5, false);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases[i].Key;
        d = PropertyEdits.AddCombination("ELU 01 — 1,25 G + 1,5 Q", [new(K(0), 1.25), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,0 G + 1,4 V", [new(K(0), 1.0), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        return d;
    }

    [Theory]
    [InlineData(TrussPattern.Pratt, "Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00")]
    [InlineData(TrussPattern.Warren, "Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00")]
    public void Trelica_otimizada_atende_com_flecha_e_segunda_ordem(TrussPattern pattern, string chord, string web)
    {
        var doc = Truss(pattern, chord, web);
        Assert.Single(doc.DeflectionGroups);
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, cancellationToken: TestContext.Current.CancellationToken, secondOrder: true);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));
        Assert.Empty(r.Skipped);

        var h = new DocumentHistory(doc);
        Assert.True(h.Execute(r.Edit));
        foreach (var secondOrder in new[] { false, true })
        {
            var forces = GroupOptimizer.Analyze(h.Current, secondOrder)!;
            var model = ModelBridge.ToModel(h.Current);
            var results = GroupOptimizer.Steel(model).Check(model, forces, h.Current.Members.Keys.ToList(), TestContext.Current.CancellationToken);
            Assert.Equal(h.Current.Members.Count, results.Count);
            foreach (var x in results.Where(x => x.Status != CheckStatus.Ok).Take(5))
                output.WriteLine($"  2ª ordem {secondOrder}: {x.MemberId} {h.Current.Members[x.MemberId].Section.Name} {x.Status} "
                    + string.Join(" | ", x.Checks.Where(c => c.Utilization > 1).Select(c => $"{c.Id} {c.Utilization:P0}")) + " " + string.Join(" | ", x.Notes.Select(n => n.Id)));
            Assert.All(results, x => Assert.Equal(CheckStatus.Ok, x.Status));
            // A flecha da treliça inteira entrou na verificação do banzo inferior.
            Assert.All(h.Current.DeflectionGroups[0].Members, id => Assert.Contains(results.Single(x => x.MemberId == id).Checks, c => c.Id.Contains("flecha")));
        }
    }

    [Fact]
    public void Troca_nao_perde_as_ligacoes_soldadas_que_atendiam()
    {
        // Achado da IA: a troca só olhava as barras e afinava o banzo de tubo; nos nós soldados quem governa é a parede do
        // banzo e das diagonais (RhsJointDesign), e as ligações 1, 13 e 20 passavam a reprovar. Com o cálculo único do nó
        // (TubeJoints.Check) os grupos sobem até os nós atenderem de novo, e o aviso de ConnectionsLost fica vazio.
        var doc = Truss(TrussPattern.Pratt, "Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00");
        var joints = Reacao.Connections.Design.ConnectionGenerator.GeneratePreferred(ModelBridge.ToModel(doc), new Reacao.Connections.Design.ConnectionPreference(Welded: true));
        Assert.NotEmpty(joints.Connections);
        doc = ConnectionEdits.AddAll(joints.Connections).Apply(doc);

        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}");
        output.WriteLine($"grupos limitados pelos nós: {string.Join(", ", r.JointGroups)}");
        Assert.NotEmpty(r.JointGroups);
        Assert.Empty(r.ConnectionsLost);
        Assert.True(r.MassAfter < r.MassBefore);
    }

    [Fact]
    public void Troca_nao_afina_o_banzo_alem_do_que_o_no_soldado_aguenta()
    {
        // Pedido da thread de contraventamentos: com o cálculo único do nó (TubeJoints.Check), a saída "banzo de parede mais
        // grossa" vira piso do grupo do banzo, e a troca não devolve um banzo que faz reprovar um nó que atendia. Os 2 nós
        // das pontas da Warren já reprovam antes, pelo domínio de validade (afastamento), que parede nenhuma resolve.
        var doc = Truss(TrussPattern.Warren, "Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00");
        var before = TubeJoints.Check(ModelBridge.ToModel(doc), GroupOptimizer.Analyze(doc)!, remedies: false);
        var passing = before.Where(j => j.Utilization <= 1).Select(j => j.Node).ToHashSet();
        output.WriteLine($"nós antes: {before.Count}, {passing.Count} atendem");

        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After} {g.Utilization:P0}");
        output.WriteLine($"grupos limitados pelos nós: {string.Join(", ", r.JointGroups)}; análises {r.Analyses}, convergiu {r.Converged}");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));
        // Desde a fila 6 a troca já não escolhe parede fora do domínio do nó (d/t, b/t) nem diagonal mais larga que o banzo:
        // o banzo pode sair certo sem passar pela guarda (JointGroups vazio). O que vale é o nó que atendia continuar atendendo.

        var after = new DocumentHistory(doc);
        Assert.True(after.Execute(r.Edit));
        var joints = TubeJoints.Check(ModelBridge.ToModel(after.Current), GroupOptimizer.Analyze(after.Current)!, remedies: false);
        foreach (var j in joints.Where(j => j.Utilization > 1))
            output.WriteLine($"  nó {j.Node} banzo {j.Chord}: {j.Utilization:P0}");
        Assert.All(joints.Where(j => passing.Contains(j.Node)), j => Assert.True(j.Utilization <= 1 + 1e-9, $"nó {j.Node}: {j.Utilization:P0}"));

        // Domínio do nó soldado de tubo retangular (EN 1993-1-8, tabela 7.8): b/t ≤ 35 no banzo e na diagonal, b_i ≤ b₀.
        var tubes = after.Current.Members.Values.Select(m => (m.Design?.Role, P: Reacao.Editor.Catalog.ProfileFamilies.Of(m.Section)!.Value.Current)).ToList();
        Assert.All(tubes, t => Assert.True(t.P["b"] <= 35 * t.P["t"], t.P.Designation));
        var chord = tubes.Where(t => t.Role == MemberRole.Beam).Min(t => t.P["b"]);
        Assert.All(tubes.Where(t => t.Role == MemberRole.Brace), t => Assert.True(t.P["b"] <= chord, $"{t.P.Designation} mais largo que o banzo ({chord} mm)"));
    }
}
