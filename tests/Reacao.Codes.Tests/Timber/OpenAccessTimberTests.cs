using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Timber;

/// <summary>
/// Ponte em arco de madeira lamelada colada pela NBR 7190-1:2022: L. G. Gonçalves, <i>Projeto estrutural de ponte em madeira
/// em arco com tabuleiro inferior</i>, trabalho de conclusão de curso, UFRJ Macaé, 2023 (pantheon.ufrj.br/handle/11422/21674),
/// seções 2.3.2 e 5.2 (Tabelas 49 a 53). C30, longa duração, umidade 3, k_mod3 = 0,95 e 0,95·0,99 no arco curvo.
/// </summary>
public class OpenAccessTimberTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static Dictionary<string, double> Check(double b, double h, double length, double weakLength, string? kmod3, params SectionForces[] stations)
    {
        var options = new Dictionary<string, string> { [TimberCriteriaKeys.LoadClass] = "2", [TimberCriteriaKeys.MoistureClass] = "3", [TimberCriteriaKeys.Glued] = "true" };
        if (kmod3 is not null)
            options[TimberCriteriaKeys.Kmod3] = kmod3;
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, length, 0, 0),
            new Section("MLC", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.0), TimberClasses.C30.ToCoreMaterial(TimberClasses.C30.E0Mean / 16))
        {
            Criterion = new CriterionLink("Madeira") { Options = options },
            Design = new MemberDesign { BucklingZ = new BucklingAxis { Length = weakLength } },
        });
        return Assert.Single(new TimberMemberDesigner().Check(model, new Forces(stations))).Checks.ToDictionary(c => c.Id, c => c.Utilization);
    }

    [Fact]
    public void Resistencias_da_MLC_levam_o_k_mod3()
    {
        // Tabela 18 da fonte: 11,4, 6,84, 8,74 e 1,18 MPa. Sem o k_mod3 de 6.7.4.9 sairiam 5% maiores.
        var s = Nbr7190.Strengths(TimberClasses.C30, TimberLoadClass.Long, 3, TimberProduct.Glued);
        Assert.Equal(11_400, s.Fmd, 1.0);
        Assert.Equal(6_840, s.Ft0d, 1.0);
        Assert.Equal(8_740, s.Fc0d, 1.0);
        Assert.Equal(1_182, s.Fvd, 1.0);
    }

    [Theory]
    [InlineData(0.70, 1.40, 1508.1, 1919.42, 362.5, 1.08, 1.04, 0.47)] // reprova, na fonte e aqui
    [InlineData(0.80, 1.60, 1570.33, 1970.57, 376.3, 0.73, 0.53, 0.38)]
    public void Arco(double b, double h, double n, double m, double v, double stability, double compressionBending, double shear)
    {
        // Comprimentos de flambagem de 30,63 m no plano e 12,25 m fora dele.
        var u = Check(b, h, 30.63, 12.25, "0.9405", new(0, 0, 0, v, 0, 0, 0), new(15, -n, 0, 0, 0, m, 0));
        Assert.Equal(stability, u["nbr7190.estabilidade"], 0.006);
        // Na 70 × 140 a fonte soma 104%, mas os números dela (0,15/0,86)² + 0,84/1,13 dão 77%.
        Assert.Equal(compressionBending > 1 ? 0.77 : compressionBending, u["nbr7190.flexocompressao"], 0.008);
        Assert.Equal(shear, u["nbr7190.cisalhamento"], 0.006);
    }

    [Fact]
    public void Transversina()
    {
        var u = Check(0.41, 0.82, 5.4, 5.4, null, new(0, 0, 0, 227.8, 0, 0, 0), new(2.7, 0, 0, 0, 0, 339.28, 0));
        Assert.Equal(0.86, u["nbr7190.cisalhamento"], 0.005);
        // A fonte divide a tensão de flexão por f_c0,d (0,85); pelo item 6.3.4 a resistência é f_m,d, da Tabela 3.
        Assert.Equal(0.65, u["nbr7190.flexao"], 0.005);
        Assert.Equal(0.85, u["nbr7190.flexao"] * 11.4 / 8.74, 0.006);
        // Dispensa da estabilidade lateral, como na fonte.
        Assert.DoesNotContain("nbr7190.estabilidade.lateral", u.Keys);
    }
}
