using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// I soldado monossimétrico de catálogo (VSM, NBR 5884) e I de mesas inclinadas (IPN) na fachada da NBR 8800:2024.
/// Conferência à mão de uma barra de cada, A572 Gr50 (f_y = 345 MPa, E = 200 GPa), γ_a1 = 1,10.
/// </summary>
public class SteelMemberDesignerMonoAndTaperedTests
{
    private const double Fy = 345e3, E = 200e6, Gamma = 1.10;

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(ProfileCatalog catalog, string designation, double length, SectionForces[] stations)
    {
        var profile = catalog.TryFind(designation, out var p) ? p : throw new InvalidOperationException(designation);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    [Fact]
    public void VSM_e_verificado_com_a_FLM_da_mesa_soldada_com_kc()
    {
        // VSM 400 x 42 (NBR 5884): d = 400, mesa comprimida 170 x 8, mesa tracionada 170 x 12,5, alma 4,75 mm.
        // FLM da mesa comprimida soldada (NBR 8800:2024, Tabela G.1 / D.2.8-f): λ = b_fc/(2·t_fc);
        // λ_p = 0,38·√(E/f_y); λ_r = 0,95·√(E/((f_y − σ_r)/k_c)), k_c = 4/√(h/t_w) entre 0,35 e 0,76, σ_r = 0,3·f_y;
        // M_r = (f_y − σ_r)·W_c; entre λ_p e λ_r, M_Rd = [M_pl − (M_pl − M_r)·(λ − λ_p)/(λ_r − λ_p)]/γ_a1.
        double d = 0.400, bc = 0.170, tc = 0.008, bt = 0.170, tt = 0.0125, tw = 0.00475;
        var h = d - tc - tt;
        var area = bc * tc + bt * tt + h * tw;
        var yg = (bt * tt * tt / 2 + h * tw * (tt + h / 2) + bc * tc * (d - tc / 2)) / area;
        var ix = bc * tc * tc * tc / 12 + bc * tc * Math.Pow(d - tc / 2 - yg, 2)
            + bt * tt * tt * tt / 12 + bt * tt * Math.Pow(yg - tt / 2, 2)
            + tw * h * h * h / 12 + tw * h * Math.Pow(tt + h / 2 - yg, 2);
        var wc = ix / (d - yg);
        // Linha neutra plástica: divide a área ao meio; a mesa tracionada (maior) fica abaixo dela, na alma.
        var yp = tt + (area / 2 - bt * tt) / tw;
        var zx = bt * tt * (yp - tt / 2) + tw * (yp - tt) * (yp - tt) / 2 + tw * (d - tc - yp) * (d - tc - yp) / 2 + bc * tc * (d - tc / 2 - yp);
        var kc = Math.Clamp(4 / Math.Sqrt(h / tw), 0.35, 0.76);
        var (lam, lp, lr) = (bc / (2 * tc), 0.38 * Math.Sqrt(E / Fy), 0.95 * Math.Sqrt(E / (0.7 * Fy / kc)));
        Assert.InRange(lam, lp, lr);
        var (mpl, mr) = (zx * Fy, 0.7 * Fy * wc);
        var expected = (mpl - (mpl - mr) * (lam - lp) / (lr - lp)) / Gamma;

        var r = Check(ProfileCatalogs.Nbr5884, "VSM 400 x 42", 3, [new(0, 0, 0, 0, 0, 2, 0), new(3, 0, 0, 0, 0, 2, 0)]);
        Assert.Equal(CheckStatus.Ok, r.Status);
        var flm = r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Trail.Find("nbr8800.flexao.flm")!;
        Assert.Equal(expected, flm.Value, expected * 2e-3);
    }

    [Fact]
    public void IPN_e_verificado_a_compressao_pela_espessura_media_da_mesa()
    {
        // IPN 100 em pilar de 3 m birrotulado, N = −20 kN. Alma e mesa sem redução (b/t abaixo dos limites da Tabela F.1),
        // então A_ef = A_g; N_e = π²·E·I_y/L² governa; λ_0 = √(A·f_y/N_e); χ = 0,877/λ_0² para λ_0 > 1,5 (5.3.3).
        var profile = ProfileCatalogs.European.TryFind("IPN 100", out var p) ? p : throw new InvalidOperationException();
        var q = profile.Properties;
        var ne = Math.PI * Math.PI * E * q.Iy / 9;
        var lam0 = Math.Sqrt(q.Area * Fy / ne);
        Assert.True(lam0 > 1.5);
        var nrd = 0.877 / (lam0 * lam0) * q.Area * Fy / Gamma;

        var r = Check(ProfileCatalogs.European, "IPN 100", 3, [new(0, -20, 0, 0, 0, 0, 0), new(3, -20, 0, 0, 0, 0, 0)]);
        Assert.Equal(20 / nrd, r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 6);
    }

    [Fact]
    public void Laje_apoiada_na_viga_sem_travamento_declarado_avisa()
    {
        // Laje 6 x 3 m no plano z = 0 apoiada na viga de 6 m na borda: sem travamento da mesa superior, a nota avisa; com
        // L_b da mesa superior declarado, não. Não se supõe o travamento (depende de conectores ou de ligação efetiva).
        var profile = ProfileCatalogs.Gerdau.TryFind("W 310 x 21,0", out var w) ? w : throw new InvalidOperationException();
        MemberCheckResult Run(MemberDesign design)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
            model.SetPlate(new Plate(1, [new(0, 0, 0), new(6, 0, 0), new(6, 3, 0), new(0, 3, 0)], 0.12,
                new Material("C30", 30e6, 0, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete }, 0.5));
            return Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, 0, 0, 0, 0, 0, 0), new(3, 0, 0, 0, 0, 10, 0), new(6, 0, 0, 0, 0, 0, 0)])));
        }

        Assert.Contains(Run(new MemberDesign()).Notes, n => n.Id == "LAJE_SEM_TRAVAMENTO");
        var braced = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 0.5 } } };
        Assert.DoesNotContain(Run(braced).Notes, n => n.Id == "LAJE_SEM_TRAVAMENTO");
    }
}
