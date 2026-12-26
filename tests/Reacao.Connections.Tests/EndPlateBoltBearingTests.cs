using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public class EndPlateBoltBearingTests
{
    /// <summary>
    /// Chapa estendida no pilar CS 200 × 29 (mesa de 6,3 mm, MR250) com parafusos A325 de 24 mm: o corte dá
    /// 0,45·452,4·825/1,35 = 124,4 kN por parafuso (6.3.3.2, rosca no plano), e a pressão de contato na mesa do pilar
    /// 2,4·24·6,3·400/1,35 = 107,5 kN (6.3.3.3), que governa a cortante da ligação. Antes o V_j,Rd contava só o corte.
    /// </summary>
    [Fact]
    public void Cortante_da_chapa_estendida_conta_a_pressao_de_contato_na_mesa_do_pilar()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, P("CS 200 x 29"), steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 6, 0, 3), P("VS 250 x 21"), steel));
        var g = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange, 0.019, 0.024);
        var joint = EndPlateMomentDesign.From(model, g, topTension: true);
        Assert.Equal(107.5, joint.BoltShear, 0.2);
    }
}
