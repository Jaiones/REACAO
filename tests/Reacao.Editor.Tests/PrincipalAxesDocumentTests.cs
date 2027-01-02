using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga biapoiada de 3 m em L de aço ou de concreto em pé, com carga no meio na direção de uma aba, calculada pelo documento (com a
/// seção gravada sem o produto de inércia, como no arquivo antigo). Pela flexão assimétrica (Boresi e Schmidt, Advanced
/// Mechanics of Materials, 6ª ed., 7.1), sem trava lateral a flecha na direção da carga é P·L³/(48·E)·Iy/(Ix·Iy − Ixy²),
/// bem acima da dos eixos da seção, e a barra desloca também de lado.
/// </summary>
public sealed class PrincipalAxesDocumentTests
{
    [Theory]
    [InlineData("L 50,80 x 3,17", 1.5)]
    [InlineData("L 20x60 mesa 60x20", 1.2)] // concreto: seção paramétrica, sem ligação com o catálogo
    public void Angle_beam_bends_about_the_principal_axes(string name, double least)
    {
        var m = new StructuralModel();
        var profile = ProfileCatalogs.FindAll(name).First();
        var section = profile.Section.ToCoreSection() with { ProductOfInertia = 0 };
        var steel = new Material("A36", 200e6, 78.5, 77e6) { Kind = MaterialKind.Steel };
        var (a, c, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 1.5, 0, 0), m.AddNode(3, 3, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        m.AddMember(new Member(1, a, c, section, steel));
        m.AddMember(new Member(2, c, b, section, steel));
        var lc = new LoadCase("Q");
        lc.Add(new NodalLoad(c, 0, 0, -1));
        m.AddLoadCase(lc);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var p = profile.Section.Properties;
        var mid = set.States.First(s => s.Name == "Q").State!.Displacement(2);
        var exact = 27 / (48 * 200e6) * p.Iy / (p.Ix * p.Iy - p.Ixy * p.Ixy);
        Assert.True(p.Ix * p.Iy / (p.Ix * p.Iy - p.Ixy * p.Ixy) > least);
        Assert.Equal(1, -mid.Uz / exact, 0.02);
        Assert.True(Math.Abs(mid.Uy) > (least - 1) / 2 * Math.Abs(mid.Uz));
    }
}
