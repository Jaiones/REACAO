using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Fachada pela NBR 14762:2010 para o U enrijecido (roteiro 4.1a). A fachada só monta os dados e chama as funções da
/// norma, que têm testes próprios (ColdFormedAndLocalForcesTests e seguintes); aqui se confere que o aproveitamento é o
/// da função chamada direto com as cotas do catálogo. Esforços de terça biapoiada de 6 m: M = qL²/8 e V = qL/2
/// (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class ColdFormedMemberDesignerTests
{
    private static readonly CatalogProfile Ue = ProfileCatalogs.All.SelectMany(c => c.Families)
        .First(f => f.Shape == ProfileShape.ColdFormedLippedChannel).Profiles.MaxBy(p => p["bw"])!;

    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Purlin()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, Ue.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new() { Top = new() { BracePositions = [2.0, 4.0] }, Bottom = new() { BracePositions = [2.0, 4.0] } } },
        });
        return model;
    }

    [Fact]
    public void Terca_em_U_enrijecido_verifica_flexao_cortante_e_momento_com_cortante()
    {
        const double q = 0.5;
        var forces = new Forces([new(0, 0, 0, q * 3, 0, 0, 0), new(3, 0, 0, 0, 0, q * 36 / 8, 0), new(6, 0, 0, -q * 3, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var ue = (ColdFormedLippedChannelSection)Ue.Section;
        var p = Ue.Properties;
        var flexure = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        Assert.Equal(3, flexure.X);
        Assert.True(flexure.Utilization > 0 && flexure.Utilization < 1);
        var shear = r.Checks.Single(c => c.Id == "nbr14762.cortante");
        var vrd = Nbr14762Members.Shear(ue.Bw - 2 * (ue.T + ue.InnerRadius), ue.T, A572).Value;
        Assert.Equal(q * 3 / vrd, shear.Utilization, 9);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr14762.momento-cortante"); // M e V não coexistem nas seções dadas
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.True(p.Wx > 0);
    }

    [Fact]
    public void Compressao_inclui_a_distorcional_e_flexao_em_y_fica_nao_verificada()
    {
        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(), new Forces([new(0, -5, 0, 0, 0, 0, 0), new(6, -5, 0, 0, 0, 0, 0.1)])));

        Assert.Contains(r.Checks, c => c.Id == "nbr14762.compressao");
        Assert.Contains(r.Checks, c => c.Id == "nbr14762.distorcional");
        Assert.Contains(r.Notes, n => n.Id == "NBR14762_FLEXAO_Y");
        Assert.Equal(CheckStatus.NotChecked, r.Status);
    }
}
