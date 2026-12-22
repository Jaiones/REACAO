using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Linhas de corrente no gerador de galpão: as terças se dividem nas correntes e cada terça vira uma peça, com a mesa
/// superior travada nas correntes. O índice de esbeltez KL/r (ABNT NBR 8800:2024, 5.3.4) passa a usar a distância
/// entre correntes no eixo fraco e a terça inteira no forte; as correntes só trabalham à tração (a verificação da barra
/// redonda à tração é da fachada de aço).
/// </summary>
public sealed class SagRodsTests
{
    private static Section S(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    private static ModelDocument Shed(int sagRods) => GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 7.5, 2,
        S("W 360 x 32,9"), S("W 410 x 46,1"), S("U 152 x 12,2"), S("L 50,80 x 4,76"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned,
        sagRods: sagRods, sagRod: S("Redondo 12,70")).Apply(ModelDocument.Empty());

    // Compressão de 1 kN constante em todas as barras, só para medir a esbeltez.
    private sealed class Axial(ModelDocument d) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var m = d.Members[memberId];
            var n = m.AxialLimit == AxialLimit.TensionOnly ? 1.0 : -1.0;
            return [new(0, n, 0, 0, 0, 0, 0), new(m.Length, n, 0, 0, 0, 0, 0)];
        }
    }

    [Fact]
    public void Correntes_travam_as_tercas_e_trabalham_a_tracao()
    {
        var without = Shed(0);
        var with = Shed(2);

        Assert.Empty(without.Pieces);
        Assert.Equal(3 * 5, with.Pieces.Count); // uma peça por terça e módulo
        var rods = with.Members.Values.Where(m => m.Section.Name == "Redondo 12,70").ToList();
        Assert.Equal(3 * 2 * 4, rods.Count); // 2 linhas por módulo, 4 trechos de beiral a beiral
        Assert.All(rods, r => Assert.Equal(AxialLimit.TensionOnly, r.AxialLimit));
        Assert.Equal(with.Members.Count, without.Members.Count + 3 * 5 * 2 + rods.Count);

        var u = ProfileCatalogs.FindAll("U 152 x 12,2").First().Properties;
        double Slenderness(ModelDocument d, Member m)
        {
            var model = ModelBridge.ToModel(d);
            var r = new SteelMemberDesigner().Check(model, new Axial(d), [m.Id], TestContext.Current.CancellationToken).Single();
            return r.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization;
        }

        var purlin = without.Members.Values.First(m => m.Design?.Role == MemberRole.Purlin);
        var part = with.Members.Values.First(m => m.Design?.Role == MemberRole.Purlin);
        double rx = Math.Sqrt(u.Ix / u.Area), ry = Math.Sqrt(u.Iy / u.Area);
        Assert.Equal(Math.Max(6 / rx, 6 / ry) / 200, Slenderness(without, purlin), 3);
        Assert.Equal(Math.Max(6 / rx, 2 / ry) / 200, Slenderness(with, part), 3); // eixo forte pela terça, fraco pelas correntes

    }
}
