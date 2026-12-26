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

    private static MemberCheckResult Check(CatalogProfile profile, SectionAxis? axis, SectionForces[] stations, Reacao.Catalogs.Materials.SteelGrade? grade = null)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var section = profile.ToCoreSection() with { AxisOnLocalY = axis };
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 4 }, Bottom = new() { UnbracedLength = 4 } } };
        model.AddMember(new Member(1, a, b, section, (grade ?? SteelGrades.A572Grade50).ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    // q = 2 kN/m em L = 4 m: M = 4 kN·m no meio, V = 4 kN nas pontas; N = −10 kN de compressão.
    private static readonly SectionForces[] Span =
        [new(0, -10, 0, 4, 0, 0, 0), new(2, -10, 0, 0, 0, 4, 0), new(4, -10, 0, -4, 0, 0, 0)];

    /// <summary>A500 com os mínimos da A500/A500M-23 (Tabela 2) avisa para conferir o certificado; outro aço não.</summary>
    [Fact]
    public void Tubo_em_A500_avisa_a_edicao_dos_minimos()
    {
        var profile = Find("Tubo 100 x 50 x 2,00");
        var note = Assert.Single(Check(profile, SectionAxis.X, Span, SteelGrades.A500GradeBShaped).Notes, n => n.Id == "ACO_A500_EDICAO_2023");
        Assert.Contains("315 MPa", note.Message);
        Assert.DoesNotContain(Check(profile, SectionAxis.X, Span).Notes, n => n.Id == "ACO_A500_EDICAO_2023");
    }

    [Fact]
    public void Tubo_retangular_pequeno_usa_o_Z_do_catalogo_e_nao_o_dos_cantos_vivos()
    {
        // Conta à mão (NBR 8800:2024, D.2.7 e Tabela D.1), Meincol Tubo 40 x 30 x 2,30, A572 Gr50, L_b = 4 m, C_b = 1:
        // compacto na FLM (b/t = 20,8/2,3 = 9,0 < 1,12·√(E/f_y)) e na FLA, então a FLT governa entre λ_p e λ_r:
        // λ = L_b/r_y; λ_p = 0,13·E·√(J·A)/M_pl; λ_r = 2,00·E·√(J·A)/M_r; M_pl = Z_x·f_y; M_r = (f_y − 0,3·f_y)·W_x.
        // Com o Z dos cantos vivos (4,04 cm³ contra 3,78 do catálogo) o M_pl saía 7 % maior, contra a segurança.
        var profile = ProfileCatalogs.Meincol.TryFind("Tubo 40 x 30 x 2,30", out var tube) ? tube : throw new InvalidOperationException();
        var q = profile.Properties;
        double fy = 345e3, e = 200e6, lb = 4;
        var mpl = q.Zx * fy;
        var mr = 0.7 * fy * q.Wx;
        var root = Math.Sqrt(q.J * q.Area);
        var (lam, lp, lr) = (lb / Math.Sqrt(q.Iy / q.Area), 0.13 * e * root / mpl, 2.00 * e * root / mr);
        Assert.InRange(lam, lp, lr);
        var expected = (mpl - (mpl - mr) * (lam - lp) / (lr - lp)) / 1.10;

        var r = Check(profile, SectionAxis.X, Span);
        Assert.Equal(4 / expected, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
    }

    [Fact]
    public void Tubo_retangular_em_pe_e_deitado_usa_D27_com_b_e_h_trocados()
    {
        var profile = Find("Tubo 100 x 50 x 2,00");
        var t = (Reacao.Catalogs.Sections.RectangularTubeSection)profile.Section;
        // Propriedades do catálogo (cantos arredondados), não as do retângulo de cantos vivos.
        var q = profile.Properties;
        var upright = BoxSection.RectangularTube(t.B, t.H, t.T) with { CornerRadius = t.R, Actual = (q.Area, q.Ix, q.Iy, q.J, q.Zx) };
        var lying = BoxSection.RectangularTube(t.H, t.B, t.T) with { CornerRadius = t.R, Actual = (q.Area, q.Iy, q.Ix, q.J, q.Zy) };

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

    /// <summary>
    /// Perfil I deitado: M_y flete o perfil em torno do eixo de menor inércia (D.2.8-c) e o cortante V_z vai para as
    /// mesas (5.4.3.5); M_z flete em torno do de maior inércia com L_b = L e C_b = 1.
    /// </summary>
    [Fact]
    public void Perfil_I_deitado_troca_os_eixos()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 200 x 15,0", out var w) ? w : throw new InvalidOperationException();
        var i = (Reacao.Catalogs.Sections.ISection)profile.Section;
        var q = profile.Properties;
        var s = new Reacao.Codes.Nbr.ISection(i.D, i.Bf, i.Tf, i.Tw, i.D - 2 * i.Tf - 2 * i.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);
        SectionForces[] stations = [new(0, 0, 1, 4, 0, 0, 0), new(2, 0, 0, 0, 0, 4, 2), new(4, 0, -1, -4, 0, 0, 0)];

        var r = Check(profile, SectionAxis.Y, stations);

        Assert.Contains(r.Notes, n => n.Id == "PERFIL_DEITADO_LB");
        Assert.Equal(4 / Nbr8800FlexureShapes.MinorAxis(s, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.Equal(2 / Nbr8800Flexure.Resistance(s, A572, 4).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 9);
        Assert.Equal(4 / Nbr8800Shear.MinorAxis(s, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.mesas").Utilization, 9);
        Assert.Equal(1 / Nbr8800Flexure.Shear(s, A572).Resistance, r.Checks.Single(c => c.Id == "nbr8800.cortante.alma").Utilization, 9);
    }
}
