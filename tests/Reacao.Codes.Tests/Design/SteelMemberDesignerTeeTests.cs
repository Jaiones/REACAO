using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Perfil T laminado em pé na fachada (NBR 8800:2024: D.2.3, 5.3.5.2, 5.4.3.3). A fachada monta a seção e chama as funções
/// da norma, que têm testes próprios; aqui se confere a escolha do sentido do momento: M_y &gt; 0 traciona a face −z
/// (convenções do projeto), que é a ponta da alma no T com a mesa em +z; M_y &lt; 0 comprime a ponta da alma.
/// </summary>
public class SteelMemberDesignerTeeTests
{
    private static readonly CodeSteel A36 = new(250e3, 400e3, 200e6, 77e6);

    private static readonly CatalogProfile T = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == "T 50,80 x 6,35");

    private static readonly Reacao.Catalogs.Sections.TeeSection Shape = (Reacao.Catalogs.Sections.TeeSection)T.Section;

    private static readonly TeeSection Codes = new(Shape.D, Shape.Bf, Shape.Tf, Shape.Tw);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(SectionForces[] stations, double length = 1, SectionAxis axis = SectionAxis.X)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, a, b, T.ToCoreSection() with { AxisOnLocalY = axis }, SteelGrades.A36.ToCoreMaterial()) { Design = design });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    [Fact]
    public void Momento_positivo_traciona_a_alma_e_o_negativo_a_comprime()
    {
        var sagging = Check([new(0, 0, 0, 0.5, 0, 0, 0), new(0.5, 0, 0, 0, 0, 0.3, 0), new(1, 0, 0, -0.5, 0, 0, 0)]);
        var hogging = Check([new(0, 0, 0, 0.5, 0, 0, 0), new(0.5, 0, 0, 0, 0, -0.3, 0), new(1, 0, 0, -0.5, 0, 0, 0)]);

        Assert.Equal(SteelDesignCode.Nbr8800, sagging.Code);
        var up = sagging.Checks.Single(c => c.Id == "nbr8800.flexao.x");
        var down = hogging.Checks.Single(c => c.Id == "nbr8800.flexao.x");
        Assert.Equal(0.3 / Nbr8800FlexureShapes.Tee(Codes, A36, 1, stemTipCompressed: false).Resistance, up.Utilization, 9);
        Assert.Equal(0.3 / Nbr8800FlexureShapes.Tee(Codes, A36, 1, stemTipCompressed: true).Resistance, down.Utilization, 9);
        Assert.True(down.Utilization > up.Utilization);
        Assert.Equal(0.5 / Nbr8800Shear.Tee(Codes, A36).Resistance, sagging.Checks.Single(c => c.Id == "nbr8800.cortante.alma").Utilization, 9);
    }

    [Fact]
    public void Compressao_monossimetrica_com_flexo_torcao()
    {
        var r = Check([new(0, -10, 0, 0, 0, 0, 0), new(1, -10, 0, 0, 0, 0, 0)]);

        var compression = r.Checks.Single(c => c.Id == "nbr8800.compressao");
        Assert.Contains(compression.Trail.All(), t => t.Norm?.Item == "5.3.5.2");
        Assert.InRange(compression.Utilization, 0, 1);
    }

    /// <summary>
    /// Em torno do eixo da alma a mesa trabalha como a do I no eixo de menor inércia (Tabela D.1): mesa compacta
    /// (b_f/2t_f = 4 &lt; 0,38·√(E/f_y)), então M_Rd = min(Z_y·f_y, 1,5·W_y·f_y)/γ_a1, com
    /// Z_y = t_f·b_f²/4 + (d − t_f)·t_w²/4 e W_y = I_y/(b_f/2). Cortante na mesa por 5.4.3.5 com A_w = b_f·t_f.
    /// </summary>
    private static double MinorResistance()
    {
        var stem = Codes.D - Codes.Tf;
        var zy = Codes.Tf * Codes.Bf * Codes.Bf / 4 + stem * Codes.Tw * Codes.Tw / 4;
        var wy = (Codes.Tf * Math.Pow(Codes.Bf, 3) + stem * Math.Pow(Codes.Tw, 3)) / 12 / (Codes.Bf / 2);
        return Math.Min(zy, 1.5 * wy) * 250e3 / 1.10;
    }

    [Fact]
    public void Momento_em_torno_da_alma_pela_mesa()
    {
        Assert.True(Codes.Bf / (2 * Codes.Tf) < 0.38 * Math.Sqrt(200e6 / 250e3));
        var r = Check([new(0, 0, 0.4, 0, 0, 0, 0.1), new(1, 0, 0.4, 0, 0, 0, 0.1)]);

        Assert.Equal(0.1 / MinorResistance(), r.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 9);
        Assert.Equal(0.4 / (0.6 * Codes.Bf * Codes.Tf * 250e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.cortante.mesa").Utilization, 9);
    }

    [Fact]
    public void T_deitado_troca_os_eixos_com_Lb_igual_a_L()
    {
        // Deitado: M_y flete em torno da alma; M_z em torno do eixo paralelo à mesa, com L_b = L e o pior sentido (D.2.3).
        var r = Check([new(0, 0, 0, 0, 0, 0.1, 0.2), new(1, 0, 0, 0, 0, 0.1, 0.2)], axis: SectionAxis.Y);

        Assert.Equal(0.1 / MinorResistance(), r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization, 9);
        Assert.Equal(0.2 / Nbr8800FlexureShapes.Tee(Codes, A36, 1, stemTipCompressed: true).Resistance, r.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "PERFIL_DEITADO_LB");
    }
}
