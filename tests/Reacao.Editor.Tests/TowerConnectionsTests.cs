using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Torre treliçada quadrada de 2 m × 12 m (6 painéis), pernas L 101,6 × 7,94 com o vértice no canto e as abas para
/// dentro, horizontais e diagonais L 50,8 × 4,76, contraventamento em X ou em K, vento nos nós. A geração põe em cada
/// face de cada nó uma chapa encostada na face interna da aba da perna, aparafusada nela por uma linha de parafusos ao
/// longo da perna (sem solda), inclusive no topo e no pé, onde a perna termina; as chapas das duas faces não se tocam.
/// Na verificação das barras, as diagonais comprimidas usam o comprimento equivalente da treliça espacial (NBR 8800:2024,
/// 5.3.5.4.3), que leva em conta a excentricidade da ligação por uma aba, e as pernas, carregadas pelas duas abas, a
/// flambagem nos eixos principais (5.3.2 e 5.3.5.3).
/// </summary>
public class TowerConnectionsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Torre_de_cantoneiras_sai_toda_ligada(bool kBrace)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (leg, brace) = (Find("L 101,60 x 7,94"), Find("L 50,80 x 4,76"));
        var m = new StructuralModel();
        var corners = new[] { (0.0, 0.0), (2.0, 0.0), (2.0, 2.0), (0.0, 2.0) };
        var nodes = new Node[7, 4];
        var nid = 0;
        for (var k = 0; k <= 6; k++)
        {
            for (var c = 0; c < 4; c++)
            {
                nodes[k, c] = m.AddNode(++nid, corners[c].Item1, corners[c].Item2, 2.0 * k);
            }
        }

        // Giro que põe o vértice no canto da torre (y local = Y global e z local = −X global com giro nulo).
        var rolls = new[] { -Math.PI / 2, 0.0, Math.PI / 2, Math.PI };
        var id = 0;
        void Bar(Node a, Node b) => m.AddMember(new Member(++id, a, b, brace, steel, MemberBehavior.Truss) { Design = new MemberDesign { Role = MemberRole.Brace } });
        for (var k = 0; k < 6; k++)
        {
            for (var c = 0; c < 4; c++)
            {
                m.AddMember(new Member(++id, nodes[k, c], nodes[k + 1, c], leg, steel) { RollAngle = rolls[c], Design = new MemberDesign { Role = MemberRole.Column } });
                Bar(nodes[k + 1, c], nodes[k + 1, (c + 1) % 4]);
                Bar(nodes[k, (c + 1) % 4], nodes[k + 1, c]);
                if (!kBrace)
                {
                    Bar(nodes[k, c], nodes[k + 1, (c + 1) % 4]);
                }
            }
        }

        for (var c = 0; c < 4; c++)
        {
            // Rótula com o giro em torno da perna preso: a perna não gira à toa em torno do próprio eixo (torção livre).
            m.AddSupport(new Support(nodes[0, c], [true, true, true, false, false, true]));
        }

        var w = m.AddLoadCase(new LoadCase("V"));
        for (var k = 1; k <= 6; k++)
        {
            for (var c = 0; c < 4; c++)
            {
                w.Add(new NodalLoad(nodes[k, c], 1.5, 0, 0, 0, 0, 0));
            }
        }

        m.AddCombination(new LoadCombination("ELU", [(m.AddLoadCase(new LoadCase("G", includeSelfWeight: true)), 1.25), (w, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var forces = new ResultDesignForces(set);
        var made = ConnectionGenerator.GeneratePreferred(m, new ConnectionPreference(false, false), forces);
        m.Connections = made.Connections;

        // Cada diagonal e horizontal chega a uma chapa em cada ponta; a perna é o apoio de cada chapa.
        var covered = made.Connections.SelectMany(c => new[] { c.SupportedMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(x => (c.Node, x))).ToHashSet();
        Assert.All(m.Members.Where(x => x.Design?.Role == MemberRole.Brace), b =>
        {
            Assert.Contains((b.Start.Id, b.Id), covered);
            Assert.Contains((b.End.Id, b.Id), covered);
        });
        // Cada pé de perna ganha a placa de base de cantoneira (AngleBase); o resto são chapas de nó.
        var bases = made.Connections.OfType<GenericConnection>().Where(c => c.Template == nameof(BracingTemplates.AngleBase)).ToList();
        Assert.Equal(m.Supports.Select(x => x.Node.Id).Order(), bases.Select(c => c.Node).Order());
        Assert.All(bases, c => Assert.Equal(0, c.SupportingMember));
        var generic = made.Connections.OfType<GenericConnection>().Except(bases).ToList();
        Assert.All(generic, c => Assert.Equal(nameof(BracingTemplates.Gusset), c.Template));
        Assert.All(generic, c => Assert.Equal(MemberRole.Column, m.Members.First(x => x.Id == c.SupportingMember).Design!.Role));
        // Aparafusada na perna, sem solda; duas faces por nó (no pé do K, só a face com diagonal).
        Assert.All(generic, c => Assert.NotNull(BracingTemplates.LegBoltsOf(c)));
        Assert.All(generic, c => Assert.Empty(c.Operations.OfType<WeldOperation>()));
        Assert.Equal(kBrace ? 52 : 56, generic.Count);
        Assert.Empty(ConnectionInterference.Find(m));

        var all = ConnectionChecks.Run(m, forces);
        Assert.All(all, r => Assert.Null(r.Problem));
        Assert.All(all, r => Assert.True(r.Trail!.Verdict!.Ok, $"ligação {r.Connection.Id}: {r.Trail.Verdict.Utilization:0.00}"));
        var checks = all.Where(r => r.Connection.SupportingMember != 0).ToList();
        Assert.All(checks, r => Assert.Contains(r.Trail!.All(), s => s.Id == "ligacao.contraventamento.perna"));
        // A chapa na face interna da aba fica fora do centroide da perna: o momento F_∥·e entra na seção da perna no nó (5.5.1.2).
        // e = x̄ − t_aba − t_chapa/2: o vértice a x̄ do centroide, a face interna da aba a t_aba dele e a chapa encostada.
        Assert.All(checks, r =>
        {
            var e = r.Trail!.All().Single(s => s.Id == "ligacao.contraventamento.perna-excentricidade").Symbols!.Single(x => x.Name == "e").Value;
            var plate = ((GenericConnection)r.Connection).Operations.OfType<PlateOperation>().First().Thickness;
            Assert.Equal(-leg.Bounds!.ZMin - 0.00794 - plate / 2, e, 4);
        });
        // Perna comprimida: a N_Rd da interação é a N_c,Rd com flambagem da verificação da barra (5.5.1.2).
        var legChecks = new SteelMemberDesigner().Check(m, forces, cancellationToken: TestContext.Current.CancellationToken)
            .ToDictionary(r => r.MemberId, r => r.Checks.FirstOrDefault(k => k.Id == "nbr8800.compressao")?.Trail.Value);
        var compressed = checks.Select(r => r.Trail!.All().Single(s => s.Id == "ligacao.contraventamento.perna-excentricidade"))
            .Where(s => s.Symbols!.Single(x => x.Name == "N_Rd").Meaning.StartsWith("N_c,Rd", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(compressed);
        Assert.All(compressed, s => Assert.Contains(legChecks.Values, v => v is { } x && Math.Abs(x - s.Symbols!.Single(y => y.Name == "N_Rd").Value) < 1e-6));

        // Barras: diagonal comprimida pela treliça espacial (5.3.5.4.3), perna pelos eixos principais.
        var members = new SteelMemberDesigner(new ConnectionNetSections(m)).Check(m, forces, cancellationToken: TestContext.Current.CancellationToken);
        var struts = members.Where(r => m.Members.First(x => x.Id == r.MemberId).Design!.Role == MemberRole.Brace)
            .Select(r => r.Checks.FirstOrDefault(c => c.Id == "nbr8800.compressao")).OfType<MemberCheck>().ToList();
        Assert.NotEmpty(struts);
        Assert.All(struts, c => Assert.Contains(c.Trail.All(), t => t.Norm?.Item == "5.3.5.4.3"));
        var legs = members.Where(r => m.Members.First(x => x.Id == r.MemberId).Design!.Role == MemberRole.Column).ToList();
        Assert.All(legs.Where(r => r.Checks.Any(c => c.Id == "nbr8800.compressao")), r => Assert.Contains(r.Notes, n => n.Id == "CANTONEIRA_PERNA"));
        Assert.Contains(legs, r => r.Checks.Any(c => c.Id == "nbr8800.compressao"));
        // A perna tracionada desconta os furos dos parafusos das chapas (um por face) na área líquida.
        Assert.All(legs.Where(r => r.Checks.Any(c => c.Id == "nbr8800.tracao")), r => Assert.DoesNotContain(r.Notes, n => n.Id == "TRACAO_SEM_FUROS"));
    }

    private static Section Find(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();
}
