using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CircularTubeSection = Reacao.Catalogs.Sections.CircularTubeSection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Pilar misto de tubo circular preenchido pela NBR 8800:2024, Anexo M (M.3.1, M.3.2, M.3.4, M.4, M.5.2 e M.5.5.4),
/// conferido com contas à mão das expressões do anexo: Tubo Ø 114,3 x 3,0 em A572 grau 50, concreto C30, 3 m.
/// </summary>
public class CompositeColumnTests
{
    private static readonly CatalogProfile Tube = ProfileCatalogs.ArcelorMittalTubesAndColdFormed.TryFind("Tubo Ø 114,30 x 3,00", out var p) ? p : throw new InvalidOperationException();

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(string? fck, params SectionForces[] stations)
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), Tube.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Column },
            Criterion = fck is null ? null : new CriterionLink("pilar misto") { Options = new Dictionary<string, string> { [CompositeColumnKeys.Fck] = fck } },
        });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    [Fact]
    public void Tubo_preenchido_com_fck_no_criterio_e_verificado_como_pilar_misto()
    {
        var r = Check("30", new(0, -300, 0, 0, 0, 5, 0), new(3, -300, 0, 0, 0, 0, 0));

        var c = (CircularTubeSection)Tube.Section;
        var pr = Tube.Properties;
        double d = c.D, t = c.T, fy = 345e3, fck = 30e3, e = 200e6;
        var ec = Reacao.Catalogs.Materials.Concrete.FromFck(30).SecantModulus;
        var di = d - 2 * t;
        var ac = Math.PI * di * di / 4;
        var fcd1 = 0.95 * fck / 1.4;
        var npl = pr.Area * fy / 1.1 + ac * fcd1;
        var npr = pr.Area * fy + 0.95 * ac * fck;
        var alphaC = Math.Min(0.45 + 3 * pr.Area / (ac + pr.Area), 0.9);
        var ne = Math.PI * Math.PI * (e * pr.Ix + alphaC * ec * Math.PI * Math.Pow(di, 4) / 64) / 9;
        var lambda = Math.Sqrt(npr / ne);
        var nrd = (lambda <= 1.5 ? Math.Pow(0.658, lambda * lambda) : 0.877 / (lambda * lambda)) * npl;
        var hn = ac * fcd1 / (2 * d * fcd1 + 4 * t * (2 * fy / 1.1 - fcd1));
        var mpl = fy / 1.1 * (pr.Zx - 2 * t * hn * hn) + 0.5 * fcd1 * (Math.Pow(di, 3) / 6 - di * hn * hn);
        // M.3.3: λ_0,m > λ_0,lim soma M_cc = N·(M/N + L/300)·(e^m − 1), m = 0,27/(N_e/N − 0,45), no eixo de M.
        var lim = 90 / Math.PI * Math.Sqrt(npr / (e * pr.Area + ec * ac));
        var m = lambda > lim ? 5 + 300 * (5.0 / 300 + 3.0 / 300) * (Math.Exp(0.27 / (ne / 300 - 0.45)) - 1) : 5;
        var n = 300 / nrd;
        var expected = n >= 0.2 ? n + 8.0 / 9 * m / mpl : n / 2 + m / mpl;
        Assert.True(lambda > lim);

        Assert.Equal(300 / nrd, r.Checks.Single(x => x.Id == "nbr8800.pilarmisto.compressao").Utilization, 9);
        Assert.Equal(expected, r.Checks.Single(x => x.Id == "nbr8800.pilarmisto.interacao").Utilization, 9);
        Assert.DoesNotContain(r.Checks, x => x.Id == "nbr8800.compressao");
        Assert.Contains(r.Notes, x => x.Id == "PILAR_MISTO");
    }

    [Fact]
    public void Tubo_preenchido_resiste_mais_que_o_tubo_vazio()
    {
        var full = Check("30", new(0, -250, 0, 0, 0, 0, 0), new(3, -250, 0, 0, 0, 0, 0));
        var empty = Check(null, new(0, -250, 0, 0, 0, 0, 0), new(3, -250, 0, 0, 0, 0, 0));

        Assert.True(full.Checks.Single(x => x.Id == "nbr8800.pilarmisto.compressao").Utilization < empty.Checks.Single(x => x.Id == "nbr8800.compressao").Utilization);
    }

    [Fact]
    public void Secao_tracionada_do_pilar_misto_e_verificada_pelo_tubo_de_aco()
    {
        // O Anexo M só trata a compressão. A seção com tração e momento (sucção do vento) sai pelo tubo de aço só, com o
        // concreto desprezado (5.5.1.2), e não fica sem verificação.
        var tension = new SectionForces(3, 20, 0, 0, 0, 8, 0);
        var r = Check("30", new(0, -300, 0, 0, 0, 0, 0), tension);
        var steel = Check(null, tension);

        Assert.Contains(r.Checks, x => x.Id == "nbr8800.pilarmisto.interacao");
        Assert.Equal(steel.Checks.Single(x => x.Id == "nbr8800.interacao").Utilization, r.Checks.Single(x => x.Id == "nbr8800.interacao").Utilization, 9);
    }
}
