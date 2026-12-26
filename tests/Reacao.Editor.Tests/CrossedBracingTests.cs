using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// X com as diagonais ligadas no cruzamento (torre reta de 2 m × 4 m, 2 painéis, cantoneiras). Com força só de lado, cada
/// face do vento tem uma diagonal tracionada e a outra comprimida: o cruzamento trava a comprimida e ela flamba até ele.
/// Com carga só vertical, as duas diagonais de cada face comprimem (as pernas encurtam) e o cruzamento não trava fora do
/// plano: vale a diagonal inteira, o dobro (regra das barras cruzadas da EN 1993-3-1, anexo G).
/// </summary>
public class CrossedBracingTests
{
    private static Section Find(string n) => ProfileCatalogs.FindAll(n).First().ToCoreSection();

    private static (StructuralModel Model, IReadOnlyList<MemberCheckResult> Results) Run(double fx, double fz)
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var d = GeneratorEdits.Tower(new Vec3(0, 0, 0), 4, 2, 2, 4, 2, TowerBracing.X, Find("L 101,60 x 9,53"), Find("L 50,80 x 4,76"), Find("L 50,80 x 4,76"), steel)
            .Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d);
        var load = new LoadCase("F");
        foreach (var n in m.Nodes.Where(n => Math.Abs(n.Z - 4) < 1e-6))
            load.Add(new NodalLoad(n, fx, 0, fz, 0, 0, 0));
        m.AddCombination(new LoadCombination("ELU", [(m.AddLoadCase(load), 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        return (m, new SteelMemberDesigner().Check(m, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken));
    }

    private static double Slenderness(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr8800.esbeltez").Trail.Value;

    [Fact]
    public void Diagonal_comprimida_flamba_ate_o_cruzamento_so_com_a_outra_tracionada()
    {
        var (m, side) = Run(5, 0);
        var braces = m.Members.Where(x => x.Design?.Role == MemberRole.Brace).Select(x => x.Id).ToHashSet();
        Assert.Equal(2 * 4 * 4, braces.Count); // 2 painéis × 4 faces × 4 trechos
        var held = side.Where(r => braces.Contains(r.MemberId) && r.Notes.Any(n => n.Id == "X_CRUZAMENTO" && n.Message.Contains("está tracionada e trava"))).ToList();
        Assert.NotEmpty(held);

        var (_, down) = Run(0, -20);
        foreach (var r in held)
        {
            var both = down.Single(x => x.MemberId == r.MemberId);
            Assert.Contains(both.Notes, n => n.Id == "X_CRUZAMENTO" && n.Message.Contains("diagonal inteira"));
            Assert.True(Math.Abs(Slenderness(both) / Slenderness(r) - 2) < 1e-3, $"{r.MemberId}: {Slenderness(r)} {Slenderness(both)} | {string.Join(" / ", r.Notes.Select(n => n.Message))} | {string.Join(" / ", both.Notes.Select(n => n.Message))} | {string.Join(",", r.Checks.Select(c => c.Id + "=" + c.Trail.Value))}");
        }
    }
}
