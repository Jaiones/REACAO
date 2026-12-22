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

    private static CatalogProfile Largest(ProfileShape shape) => ProfileCatalogs.All.SelectMany(c => c.Families)
        .First(f => f.Shape == shape).Profiles.MaxBy(p => p["bw"])!;

    private static StructuralModel Purlin(CatalogProfile? profile = null)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, a, b, (profile ?? Ue).ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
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

    /// <summary>
    /// U simples e Z enrijecido (9.8.2): mesmas funções da norma, com o k_ℓ do caso a ou b da Tabela 12 e, no Z, o M_e
    /// de seção ponto-simétrica (0,5·C_b·r0·√(N_ey·N_ez), 9.8.2.2), que é a metade do da seção simétrica.
    /// </summary>
    [Theory]
    [InlineData(ProfileShape.ColdFormedChannel)]
    [InlineData(ProfileShape.ColdFormedLippedZ)]
    [InlineData(ProfileShape.ColdFormedZ)]
    public void Terca_em_U_simples_e_em_Z(ProfileShape shape)
    {
        var profile = Largest(shape);
        var p = profile.Properties;
        var forces = new Forces([new(0, 0, 0, 1.5, 0, 0, 0), new(3, 0, 0, 0, 0, 2.25, 0), new(6, 0, 0, -1.5, 0, 0, 0)]);

        var r = Assert.Single(new SteelMemberDesigner().Check(Purlin(profile), forces));

        Assert.Equal(SteelDesignCode.Nbr14762, r.Code);
        var flexure = r.Checks.Single(c => c.Id == "nbr14762.flexao.x");
        var (bw, bf, t, plain) = profile.Section switch
        {
            ColdFormedChannelSection u => (u.Bw, u.Bf, u.T, true),
            ColdFormedZSection z => (z.Bw, Math.Min(z.TopFlange, z.BottomFlange), z.T, true),
            ColdFormedLippedZSection z => (z.Bw, Math.Min(z.TopFlange, z.BottomFlange), z.T, false),
            _ => throw new InvalidOperationException(),
        };
        var zee = shape != ProfileShape.ColdFormedChannel;
        var section = zee
            ? new CompressionSection(p.Area, p.I1, p.I2, p.J, p.Cw ?? 0)
            : new CompressionSection(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoX, X0: (p.ShearCenterX ?? p.CentroidX) - p.CentroidX);
        var me = Nbr14762Members.ElasticLateralMoment(section, 2, 2, A572, zee ? LateralBucklingShape.PointSymmetricZ : LateralBucklingShape.Symmetric);
        if (zee)
            Assert.Equal(Nbr14762Members.ElasticLateralMoment(section, 2, 2, A572, LateralBucklingShape.Symmetric) / 2, me, 9);
        if (plain)
        {
            var ml = Nbr14762Members.LocalMoment(Nbr14762Members.LocalCoefficient(FlexuralLocalCase.PlainChannelOrZ, bf / bw), bw, t, p.Wx);
            Assert.Equal(2.25 / Nbr14762Members.Flexure(p.Wx, p.Wx, ml, me, null, A572).Resistance, flexure.Utilization, 9);
            Assert.DoesNotContain(r.Checks, c => c.Id == "nbr14762.distorcional");
        }
        else
        {
            // Terça Z da Meincol com D/b_w = 0,05, abaixo da Tabela 12: k_ℓ pelas faixas finitas.
            Assert.Contains(r.Notes, n => n.Id == "NBR14762_KL_FAIXAS_12");
            Assert.InRange(flexure.Utilization, 0.01, 1);
        }

        Assert.Contains(r.Checks, c => c.Id == "nbr14762.cortante");
    }
}
