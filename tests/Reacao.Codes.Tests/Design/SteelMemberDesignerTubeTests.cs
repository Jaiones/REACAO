using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Fachada de dimensionamento com tubos (NBR 8800:2024: 5.3.4.3, Tabela F.1, D.2.6, D.2.7 e 5.4.3). A fachada só monta
/// a seção e chama as funções da norma, que têm testes próprios; aqui se confere que o aproveitamento é o da função
/// chamada direto, com o tubo em pé e deitado. Esforços da viga biapoiada: M = qL²/8 no meio e V = qL/2 nas pontas
/// (solução fechada, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
/// </summary>
public class SteelMemberDesignerTubeTests
{
    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    private static CatalogProfile Find(string designation) =>
        ProfileCatalogs.ArcelorMittalTubesAndColdFormed.TryFind(designation, out var p) ? p : throw new InvalidOperationException(designation);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(CatalogProfile profile, SectionAxis? axis, SectionForces[] stations)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var section = profile.ToCoreSection() with { AxisOnLocalY = axis };
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 4 }, Bottom = new() { UnbracedLength = 4 } } };
        model.AddMember(new Member(1, a, b, section, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    // q = 2 kN/m em L = 4 m: M = 4 kN·m no meio, V = 4 kN nas pontas; N = −10 kN de compressão.
    private static readonly SectionForces[] Span =
        [new(0, -10, 0, 4, 0, 0, 0), new(2, -10, 0, 0, 0, 4, 0), new(4, -10, 0, -4, 0, 0, 0)];

    [Fact]
    public void Tubo_retangular_em_pe_e_deitado_usa_D27_com_b_e_h_trocados()
    {
        var profile = Find("Tubo 100 x 50 x 2,00");
        var t = (Reacao.Catalogs.Sections.RectangularTubeSection)profile.Section;
        var upright = BoxSection.RectangularTube(t.B, t.H, t.T) with { CornerRadius = t.R };
        var lying = BoxSection.RectangularTube(t.H, t.B, t.T) with { CornerRadius = t.R };

        var r = Check(profile, SectionAxis.X, Span);
        Assert.Equal(SteelDesignCode.Nbr8800, r.Code);
        Assert.Contains(r.Notes, n => n.Id == "TUBO_COM_COSTURA_NBR8800");
        Assert.Equal(4 / Nbr8800FlexureShapes.Box(upright, A572, 4).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.Equal(4 / Nbr8800Shear.Box(upright, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.z").Utilization, 9);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.compressao");
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.interacao");

        var d = Check(profile, SectionAxis.Y, Span);
        Assert.Equal(4 / Nbr8800FlexureShapes.Box(lying, A572, 4).Resistance, d.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.True(d.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization > r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization);
    }

    [Fact]
    public void Tubo_circular_usa_D26_e_534_3_sem_eixo_presumido()
    {
        var profile = Find("Tubo Ø 114,30 x 3,00");
        var r = Check(profile, null, Span);

        Assert.Equal(4 / Nbr8800FlexureShapes.CircularTube(0.1143, 0.003, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.Equal(4 / Nbr8800Shear.CircularTube(0.1143, 0.003, 4, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.z").Utilization, 9);
        Assert.Contains(r.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), s => s.Norm?.Item == "5.3.4.3");
        Assert.DoesNotContain(r.Notes, n => n.Id == "EIXO_PRESUMIDO");
        Assert.Equal(CheckStatus.Ok, r.Status);
    }
}
