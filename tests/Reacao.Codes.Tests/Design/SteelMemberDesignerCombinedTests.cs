using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Esforços combinados (N + M_y + M_z + V_y + V_z) num perfil de cada tipo: a interação da fachada é a de 5.5.1.2 da
/// NBR 8800:2024 somada à mão com as parcelas que a própria fachada dá (cada parcela tem conta à mão nos testes do
/// tipo): N/N_Rd + 8/9·(M_x/M_x,Rd + M_y/M_y,Rd) com N/N_Rd ≥ 0,2, e N/(2·N_Rd) + M_x/M_x,Rd + M_y/M_y,Rd abaixo.
/// Os dois cortantes saem como verificações próprias (5.4.3).
/// </summary>
public class SteelMemberDesignerCombinedTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Theory]
    [InlineData(ProfileShape.ParallelFlangeI, -0.3)]
    [InlineData(ProfileShape.ParallelFlangeI, -0.02)]
    [InlineData(ProfileShape.ParallelFlangeI, 0.3)]
    [InlineData(ProfileShape.TaperedFlangeChannel, -0.2)]
    [InlineData(ProfileShape.Tee, -0.2)]
    [InlineData(ProfileShape.RectangularTube, -0.2)]
    [InlineData(ProfileShape.CircularTube, -0.2)]
    [InlineData(ProfileShape.FlatBar, -0.02)]
    public void Interacao_de_5_5_1_2_com_esforcos_nos_dois_eixos(ProfileShape shape, double n)
    {
        // Perfil do meio da lista do tipo, laminado ou soldado (o tubo retangular é de costura), para não cair num extremo do catálogo.
        var list = ProfileCatalogs.All.SelectMany(c => c.Profiles.Where(p => p.Shape == shape && (c.Family(p.Family).Fabrication is Fabrication.Rolled or Fabrication.Welded || shape == ProfileShape.RectangularTube))).ToList();
        var profile = list[list.Count / 2];
        var model = new StructuralModel();
        const double L = 2;
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = L }, Bottom = new() { UnbracedLength = L } } };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, L, 0, 0), profile.ToCoreSection() with { AxisOnLocalY = SectionAxis.X },
            SteelGrades.A36.ToCoreMaterial()) { Design = design });
        // Esforços constantes em proporção ao perfil: N como fração de A·f_y, M_y = 0,2·W_x·f_y e M_z = 0,1·W_y·f_y.
        var p = profile.Properties;
        double my = 0.2 * 250e3 * p.Wx, mz = 0.1 * 250e3 * p.Wy;
        n *= p.Area * 250e3;
        SectionForces At(double x) => new(x, n, 0.3 * my, 0.5 * my, 0, my, mz);
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([At(0), At(L / 2), At(L)])));

        double U(string id) => r.Checks.Single(c => c.Id == id).Utilization;
        var axial = U(n < 0 ? "nbr8800.compressao" : "nbr8800.tracao");
        var bending = U("nbr8800.flexao.x") + U("nbr8800.flexao.y");
        var expected = axial >= 0.2 ? axial + 8.0 / 9 * bending : axial / 2 + bending;
        Assert.Equal(expected, U("nbr8800.interacao"), 6);
        Assert.Equal(2, r.Checks.Count(c => c.Id.StartsWith("nbr8800.cortante", StringComparison.Ordinal)));
    }
}
