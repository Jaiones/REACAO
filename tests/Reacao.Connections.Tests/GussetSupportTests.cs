using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Barra I de apoio sob a cartela de contravento (limitação da ADR 0165: verificação local do apoio).</summary>
public class GussetSupportTests
{
    private sealed class Axial(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new SectionForces(0, n, 0, 0, 0, 0, 0), new SectionForces(1, n, 0, 0, 0, 0, 0)]
                : [new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// Cartela soldada na mesa do apoio, no plano da alma, na ponta da barra (o nó do pórtico de BracingDesignTests.Frame):
    /// a componente da diagonal normal à mesa (−100 kN, comprimida) entra na alma pela solda. Conta fechada da NBR 8800:2024,
    /// 5.7.3.2-b): F_Rd = 1,10·(2,5k + ℓ_n)·f_y·t_w/γ_a1, com k = t_f + r e ℓ_n = comprimento da solda da cartela.
    /// </summary>
    [Fact]
    public void Alma_do_apoio_sob_a_cartela_em_conta_fechada()
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(ProfileShape.Angle, 60, 80, "b"));
        var c = Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference()).Connections.OfType<GenericConnection>(), x => x.SupportedMember == 3);
        model.Connections = [c];
        var support = model.Members.First(m => m.Id == c.SupportingMember);
        var trail = ConnectionChecks.Run(model, new Axial(-100)).Single().Trail!;
        var web = trail.All().SingleOrDefault(s => s.Title == $"Alma da barra {support.Id} sob a cartela");
        Assert.NotNull(web);
        var yielding = web.All().Single(s => s.Title == "Escoamento local da alma");
        var (tf, tw, r) = (ConnectionChecks.Dimension(support, "tf")!.Value, ConnectionChecks.Dimension(support, "tw")!.Value, ConnectionChecks.Dimension(support, "r") ?? 0);
        var ln = c.Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember && w.Target == support.Id).Weld.Length;
        Assert.Equal(1.10 * (2.5 * (tf + r) + ln) * 250e3 * tw / 1.10, yielding.Value, 3);
        Assert.Contains(web.All(), s => s.Title == "Enrugamento da alma");
        // Componente normal à mesa: a diagonal (6, 0, −4) saindo do nó, contra o eixo do apoio.
        var dir = new Vector3(6, 0, -4).Normalized();
        var axis = BracingTemplates.Away(support, c.Node);
        var across = (dir - axis * Vector3.Dot(dir, axis)).Length;
        Assert.Equal(100 * across / yielding.Value, yielding.Verdict!.Utilization, 6);
    }

    /// <summary>
    /// Parafusos em linha com cortante e momento no plano da cartela, conta fechada pelo método elástico: 3 parafusos a
    /// 60 mm, o primeiro a 100 mm da ponta (centro a e = 0,16 m), N = 60 kN, V = 5 kN e M = 2 kN·m na ponta.
    /// M_c = 2 + 5·0,16 = 2,8 kN·m; Σr² = 2·0,06² = 0,0072 m²; transversal 5/3 + 2,8·0,06/0,0072 = 25,0 kN;
    /// F = √(20² + 25²) = 32,0 kN no parafuso mais solicitado.
    /// </summary>
    [Fact]
    public void Parafusos_levam_cortante_e_momento_no_plano_da_cartela()
    {
        var angle = new Member(1, new Node(1, 0, 0, 0), new Node(2, 1, 0, 0), BracingDesignTests.Profile(ProfileShape.Angle, 60, 80, "b"),
            Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial());
        var s = BracingDesign.Section(angle)!;
        var l = new BraceLayout(3, 0.016, 0.06, 0.035, 0.0095, 0, 0, 0.006);
        var g = new BraceGeometry(0.065, 0.1, 0.255, 0.255, 0.2, 0.15, 0.3, 0.05);
        var trail = BracingDesign.Check(s, l, g, angle.Material, 60, 0, 1, shear: 5, moment: 2);
        var f = trail.All().Single(x => x.Id.EndsWith(".parafuso-resultante", StringComparison.Ordinal));
        var across = 5.0 / 3 + (2 + 5 * 0.16) * 0.06 / (2 * 0.06 * 0.06);
        Assert.Equal(Math.Sqrt(20 * 20 + across * across), f.Value, 6);
        var shear = trail.All().Single(x => x.Title == "Parafuso, corte simples");
        Assert.Equal(f.Value / shear.Value, shear.Verdict!.Utilization, 6);
    }

    /// <summary>
    /// Tubo soldado no rasgo com cortante e momento no plano da cartela, conta fechada pelo método elástico do grupo de linhas:
    /// quatro cordões de L = 0,12 m a a = d/2 do eixo, começando em 0,2 m da ponta (centro a e = 0,26 m), N = 80 kN, V = 4 kN e
    /// M = 1,5 kN·m. M_c = 1,5 + 4·0,26 = 2,54 kN·m; I_p = 4·(L³/12 + L·a²); f_x = N/4L + M_c·a/I_p, f_y = V/4L + M_c·(L/2)/I_p;
    /// F = L·√(f_x² + f_y²) no cordão mais solicitado.
    /// </summary>
    [Fact]
    public void Tubo_soldado_no_rasgo_leva_cortante_e_momento_aos_cordoes()
    {
        var tube = new Member(1, new Node(1, 0, 0, 0), new Node(2, 1, 0, 0), BracingDesignTests.Profile(ProfileShape.CircularTube, 80, 120, "d"),
            Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial());
        var s = BracingDesign.Section(tube)!;
        var l = new BraceLayout(0, 0, 0, 0, 0.0095, 0.006, 0.12, 0.006);
        var g = new BraceGeometry(0.15, 0.2, 0.3, 0.2, 0.2, 0.15, 0.3, 0.05);
        var trail = BracingDesign.Check(s, l, g, tube.Material, 80, 0, 1, shear: 4, moment: 1.5);
        var (lw, a) = (0.12, s.Width / 2);
        var mc = 1.5 + 4 * (0.2 + lw / 2);
        var ip = 4 * (lw * lw * lw / 12 + lw * a * a);
        var expected = lw * Math.Sqrt(Math.Pow(80 / (4 * lw) + mc * a / ip, 2) + Math.Pow(4 / (4 * lw) + mc * (lw / 2) / ip, 2));
        Assert.Equal(expected, trail.All().Single(x => x.Id.EndsWith(".solda-resultante", StringComparison.Ordinal)).Value, 6);
        var plain = BracingDesign.Check(s, l, g, tube.Material, 80, 0, 1).All().Single(x => x.Title == "Solda do tubo na cartela, por cordão");
        var weld = trail.All().Single(x => x.Title == "Solda do tubo na cartela, por cordão");
        Assert.Equal(expected / 20, weld.Verdict!.Utilization / plain.Verdict!.Utilization, 6);
    }

    /// <summary>
    /// NBR 14762 10.1-a: a ligação da diagonal fina tracionada leva ao menos 50 % da resistência da barra. Cantoneira dobrada
    /// de 3 mm com 5 kN da análise: a ligação é verificada com 0,5·A·f_y/1,10; com força acima disso, fica a da análise.
    /// </summary>
    [Fact]
    public void Diagonal_fina_tracionada_tem_forca_minima_na_ligacao()
    {
        var s = new BraceSection(BraceShape.Angle, 0.00057, 0.05, 0.003, 0.014, 0.05, ColdFormed: true);
        var l = new BraceLayout(2, 0.016, 0.05, 0.035, 0.0063, 0, 0, 0.005);
        var g = new BraceGeometry(0.06, 0.09, 0.2, 0.2, 0.15, 0.1, 0.2, 0.05);
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        var min = 0.5 * 0.00057 * 250e3 / 1.10;
        var step = BracingDesign.Check(s, l, g, steel, 5, 0, 1).All().Single(x => x.Id.EndsWith(".forca-minima", StringComparison.Ordinal));
        Assert.Equal(min, step.Value, 6);
        Assert.DoesNotContain(BracingDesign.Check(s, l, g, steel, min + 1, 0, 1).All(), x => x.Id.EndsWith(".forca-minima", StringComparison.Ordinal));
        Assert.DoesNotContain(BracingDesign.Check(s with { ColdFormed = false }, l, g, steel, 5, 0, 1).All(), x => x.Id.EndsWith(".forca-minima", StringComparison.Ordinal));
    }

    /// <summary>
    /// Esforços fora do plano da cartela de 9,5 mm (MR250), conta fechada: V_n = 1 kN, M = 0,3 kN·m e T = 0,1 kN·m na ponta,
    /// N = 60 kN. Na largura de Whitmore b_w = 0,15 m, a u = 0,1 m do nó: 60/(0,15·0,0095·250 000/1,10) +
    /// (0,3 + 1·0,1)/(0,15·0,0095²/4·250 000/1,10); torção na sobreposição L_s = 0,155 m: 0,1/(0,155·0,0095²/4·250 000/1,10).
    /// </summary>
    [Fact]
    public void Cartela_verifica_esforcos_fora_do_plano_e_torcao()
    {
        var angle = new Member(1, new Node(1, 0, 0, 0), new Node(2, 1, 0, 0), BracingDesignTests.Profile(ProfileShape.Angle, 60, 80, "b"),
            Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial());
        var s = BracingDesign.Section(angle)!;
        var l = new BraceLayout(3, 0.016, 0.06, 0.035, 0.0095, 0, 0, 0.006);
        var g = new BraceGeometry(0.065, 0.1, 0.22, 0.22, 0.2, 0.15, 0.3, 0.05);
        var trail = BracingDesign.Check(s, l, g, angle.Material, 60, 0, 1, outShear: 1, outMoment: 0.3, torsion: 0.1).All().ToList();
        double Mrd(double b) => b * 0.0095 * 0.0095 / 4 * 250e3 / 1.10;
        var whitmore = 60 / (0.15 * 0.0095 * 250e3 / 1.10) + (0.3 + 1 * 0.1) / Mrd(0.15);
        Assert.Equal(whitmore, trail.Single(x => x.Id.EndsWith(".fora-whitmore", StringComparison.Ordinal)).Value, 6);
        Assert.Equal(0.1 / Mrd(0.155), trail.Single(x => x.Id.EndsWith(".fora-torcao", StringComparison.Ordinal)).Value, 6);
        Assert.Contains(trail, x => x.Title == "Parafuso mais solicitado: tração fora do plano e corte");
        Assert.DoesNotContain(BracingDesign.Check(s, l, g, angle.Material, 60, 0, 1).All(), x => x.Id.Contains(".fora-", StringComparison.Ordinal));
    }
}
