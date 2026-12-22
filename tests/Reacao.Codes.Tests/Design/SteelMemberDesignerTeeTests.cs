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

    private static MemberCheckResult Check(SectionForces[] stations, double length = 1)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } } };
        model.AddMember(new Member(1, a, b, T.ToCoreSection() with { AxisOnLocalY = SectionAxis.X }, SteelGrades.A36.ToCoreMaterial()) { Design = design });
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

    [Fact]
    public void Momento_em_torno_da_alma_volta_nao_verificado()
    {
        var r = Check([new(0, 0, 0, 0, 0, 0, 0.1), new(1, 0, 0, 0, 0, 0, 0.1)]);

        Assert.Contains(r.Notes, n => n.Id == "T_EIXO_DA_ALMA");
        Assert.Empty(r.Checks);
    }
}
