using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Barra chata pela NBR 8800:2024, conferida à mão sem chamar as funções da norma: compressão por 5.3.2 e 5.3.3 com
/// Q = 1 e a flambagem em torno do eixo fraco; flexão em torno do eixo forte pela Tabela D.1 (seção sólida
/// retangular), com J de seção retangular (Roark, Formulas for Stress and Strain, 7. ed., Tabela 10.7, caso 4); no
/// eixo fraco, M_pl (D.2.5); cortante por analogia com 5.4.3.5. O trilho fica não verificado, com o motivo.
/// </summary>
public class SteelMemberDesignerFlatBarTests
{
    private const double E = 200e6, Fy = 250e3, Gamma = 1.10;

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static CatalogProfile Find(string designation) =>
        ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == designation);

    private static MemberCheckResult Check(CatalogProfile profile, SectionAxis axis, SectionForces[] stations, double length)
    {
        var model = new StructuralModel();
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, length, 0, 0), profile.ToCoreSection() with { AxisOnLocalY = axis },
            SteelGrades.A36.ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    /// <summary>
    /// Torção na barra chata: τ = T·t/J, que para o retângulo cheio fica do lado seguro da tensão exata T/(α·b·t²) (Roark,
    /// 7. ed., Tabela 10.7, caso 4, α ≥ β). Antes a barra voltava não verificada ("sem a espessura das chapas").
    /// </summary>
    [Fact]
    public void Barra_chata_com_torcao_pela_tensao_de_Saint_Venant()
    {
        var bar = Find("Chata 50,80 x 6,35");
        var r = Check(bar, SectionAxis.X, [new(0, 0, 0, 0, 0.01, 0.1, 0), new(0.5, 0, 0, 0, 0.01, 0, 0)], 0.5);

        var tau = 0.01 * 0.00635 / bar.Properties.J;
        var sigma = 0.1 / bar.Properties.Wx;
        var expected = Math.Max(sigma / (Fy / Gamma), tau / (0.6 * Fy / Gamma));
        var torsion = r.Checks.Single(c => c.Id == "nbr8800.torcao");
        Assert.True(torsion.Utilization > 0);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO_NAO_VERIFICADA");
        Assert.Equal(expected, torsion.Utilization, 9);
    }

    [Fact]
    public void Barra_chata_de_cutelo_confere_com_a_conta_a_mao()
    {
        const double b = 0.0508, t = 0.00635, L = 0.5;
        var r = Check(Find("Chata 50,80 x 6,35"), SectionAxis.X,
            [new(0, -5, 0, 1.6, 0, 0, 0), new(L / 2, -5, 0, 0, 0, 0.2, 0), new(L, -5, 0, -1.6, 0, 0, 0)], L);

        // Compressão: N_ey = π²·E·(b·t³/12)/L², λ0 = √(A·f_y/N_e), χ = 0,658^λ0² ou 0,877/λ0² (5.3.3).
        var area = b * t;
        var ne = Math.PI * Math.PI * E * (b * t * t * t / 12) / (L * L);
        var l0 = Math.Sqrt(area * Fy / ne);
        var chi = l0 <= 1.5 ? Math.Pow(0.658, l0 * l0) : 0.877 / (l0 * l0);
        Assert.Equal(5 / (chi * area * Fy / Gamma), r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 6);

        // Flexão em torno do eixo forte, Tabela D.1: λ = L_b/r_y, λ_p = 0,13·E·√(J·A)/M_pl, λ_r = 2·E·√(J·A)/M_r.
        var j = b * t * t * t * (1.0 / 3 - 0.21 * t / b * (1 - Math.Pow(t / b, 4) / 12));
        double mpl = b * b * t / 4 * Fy, mr = b * b * t / 6 * Fy, ja = Math.Sqrt(j * area);
        double lam = L / (t / Math.Sqrt(12)), lp = 0.13 * E * ja / mpl, lr = 2 * E * ja / mr;
        var mn = lam <= lp ? mpl : lam <= lr ? mpl - (mpl - mr) * (lam - lp) / (lr - lp) : 2 * E * ja / lam;
        Assert.InRange(lam, lp, lr); // o caso do meio, para a conta não ficar trivial
        Assert.Equal(0.2 / (Math.Min(mn, mpl) / Gamma), r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 6);

        // Cortante na direção da largura: h/t = 8 < λ_p, V_Rd = 0,6·b·t·f_y/γ.
        Assert.Equal(1.6 / (0.6 * b * t * Fy / Gamma), r.Checks.Single(c => c.Id == "nbr8800.cortante.b").Utilization, 6);
    }

    [Fact]
    public void Barra_chata_deitada_flete_pelo_eixo_fraco_com_M_pl()
    {
        const double b = 0.0508, t = 0.00635;
        var r = Check(Find("Chata 50,80 x 6,35"), SectionAxis.Y, [new(0, 0, 0, 0.1, 0, 0, 0), new(0.25, 0, 0, 0, 0, 0.01, 0), new(0.5, 0, 0, -0.1, 0, 0, 0)], 0.5);

        // Deitada, M_y flete em torno do eixo fraco: M_Rd = Z·f_y/γ, Z = b·t²/4 (D.2.5; 1,5·W·f_y dá o mesmo).
        Assert.Equal(0.01 / (b * t * t / 4 * Fy / Gamma), r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 6);
    }

    [Fact]
    public void Trilho_fica_nao_verificado_com_o_motivo()
    {
        var r = Check(Find("TR50"), SectionAxis.X, [new(0, -5, 0, 0, 0, 0, 0), new(1, -5, 0, 0, 0, 0, 0)], 1);

        Assert.Equal(CheckStatus.NotChecked, r.Status);
        Assert.Contains("viga de rolamento", Assert.Single(r.Notes, n => n.Id == "TRILHO_NAO_VERIFICADO").Message, StringComparison.Ordinal);
    }
}
