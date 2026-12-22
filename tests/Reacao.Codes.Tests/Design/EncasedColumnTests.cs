using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using CatalogI = Reacao.Catalogs.Sections.ISection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Pilar misto de perfil I totalmente revestido pela NBR 8800:2024, Anexo M (M.1.3, M.3.2, M.3.3, M.3.4, M.4, M.5.2 e
/// M.5.5.3), conferido com contas à mão das expressões do anexo: W 200 x 46,1 em A572 grau 50 dentro de 350 x 350 mm
/// de concreto C30, 4 Ø 16 mm CA-50 nos cantos a 45 mm das faces, 4 m.
/// </summary>
public class EncasedColumnTests
{
    private static readonly CatalogProfile W = ProfileCatalogs.Gerdau.TryFind("W 200 x 46,1", out var p) ? p : throw new InvalidOperationException();

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(string width, params SectionForces[] stations)
    {
        var model = new StructuralModel();
        var options = new Dictionary<string, string>
        {
            [CompositeColumnKeys.Fck] = "30",
            [CompositeColumnKeys.Width] = width,
            [CompositeColumnKeys.Height] = "350",
            [CompositeColumnKeys.BarDiameter] = "16",
            [CompositeColumnKeys.BarCover] = "45",
        };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 4), W.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Column },
            Criterion = new CriterionLink("pilar misto") { Options = options },
        });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    [Fact]
    public void I_revestido_e_verificado_como_pilar_misto_com_armadura()
    {
        var r = Check("350", new(0, -2000, 0, 0, 0, 80, 20), new(4, -2000, 0, 0, 0, 0, 0));

        var s = (CatalogI)W.Section;
        var pr = W.Properties;
        double fy = 345e3, fck = 30e3, fys = 500e3, e = 200e6, es = 210e6, bc = 0.35, hc = 0.35, l = 4;
        var ec = Reacao.Catalogs.Materials.Concrete.FromFck(30).SecantModulus;
        var ab = Math.PI * 0.016 * 0.016 / 4;
        var aS = 4 * ab;
        var ebar = 0.35 / 2 - 0.045;
        var ac = bc * hc - pr.Area - aS;
        double fyd = fy / 1.1, fcd1 = 0.85 * fck / 1.4, fsd = fys / 1.15; // η_c = 1 com f_ck = 30 MPa
        var npl = pr.Area * fyd + ac * fcd1 + aS * fsd;
        var npr = pr.Area * fy + 0.85 * ac * fck + aS * fys;
        var alphaC = Math.Min(0.25 + 3 * (pr.Area + aS) / (bc * hc), 0.7);
        var iS = aS * ebar * ebar;
        double Ne(double ia) => Math.PI * Math.PI * (e * ia + alphaC * ec * (bc * Math.Pow(hc, 3) / 12 - ia - iS) + es * iS) / (l * l);
        var (nex, ney) = (Ne(pr.Ix), Ne(pr.Iy));
        var lambda = Math.Sqrt(npr / Math.Min(nex, ney));
        var nrd = (lambda <= 1.5 ? Math.Pow(0.658, lambda * lambda) : 0.877 / (lambda * lambda)) * npl;

        // M.5.5.3, linha neutra nas mesas nos dois eixos (as barras ficam fora de 2·h_n).
        double d = s.D, bf = s.Bf, tf = s.Tf, tw = s.Tw, k = 2 * fyd - fcd1;
        var zs = aS * ebar;
        var hx = (ac * fcd1 + (bf - tw) * (d - 2 * tf) * k) / (2 * bc * fcd1 + 2 * bf * k);
        Assert.InRange(hx, d / 2 - tf, d / 2);
        var zanx = bf * hx * hx - (bf - tw) * Math.Pow(d - 2 * tf, 2) / 4;
        var mrx = fyd * (pr.Zx - zanx) + 0.5 * fcd1 * (bc * hc * hc / 4 - pr.Zx - zs - (bc * hx * hx - zanx)) + fsd * zs;
        var hy = (ac * fcd1 + tw * (2 * tf - d) * k) / (2 * hc * fcd1 + 4 * tf * k);
        Assert.InRange(hy, tw / 2, bf / 2);
        var zany = 2 * tf * hy * hy + (d - 2 * tf) * tw * tw / 4;
        var mry = fyd * (pr.Zy - zany) + 0.5 * fcd1 * (hc * bc * bc / 4 - pr.Zy - zs - (hc * hy * hy - zany)) + fsd * zs;

        // M.3.3 com m = 1,08/(N_e/N − 0,45), num eixo só, o que mais pesa.
        var lim = 90 / Math.PI * Math.Sqrt(npr / (e * pr.Area + ec * ac + es * aS));
        double Mcc(double m, double ne) => lambda > lim ? 2000 * (m / 2000 + l / 300) * (Math.Exp(1.08 / (ne / 2000 - 0.45)) - 1) : 0;
        var (cx, cy) = (Mcc(80, nex), Mcc(20, ney));
        var (mx, my) = cx / mrx >= cy / mry ? (80 + cx, 20.0) : (80, 20 + cy);
        var expected = 2000 / nrd + 8.0 / 9 * (mx / mrx + my / mry);

        Assert.Equal(2000 / nrd, r.Checks.Single(x => x.Id == "nbr8800.pilarmisto.compressao").Utilization, 9);
        Assert.Equal(expected, r.Checks.Single(x => x.Id == "nbr8800.pilarmisto.interacao").Utilization, 9);
        Assert.DoesNotContain(r.Checks, x => x.Id == "nbr8800.compressao");
        Assert.Contains(r.Notes, x => x.Id == "PILAR_MISTO" && x.Message.Contains("I revestido"));
    }

    [Fact]
    public void I_revestido_com_cobrimento_pequeno_fica_fora_do_metodo()
    {
        // b_c = 260 mm deixa c_x = 28,5 mm < 40 mm (M.1.3-h).
        var r = Check("260", new SectionForces(0, -1000, 0, 0, 0, 0, 0));

        Assert.Contains(r.Notes, x => x.Id == "PILAR_MISTO_FORA" && x.Message.Contains("M.1.3-h"));
    }
}
