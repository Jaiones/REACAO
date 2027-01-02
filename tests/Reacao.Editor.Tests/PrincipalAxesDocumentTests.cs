using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga biapoiada de 3 m em L 50,80 x 3,17 em pé, com carga no meio na direção de uma aba, calculada pelo documento (com a
/// seção gravada sem o produto de inércia, como no arquivo antigo). Pela flexão assimétrica (Boresi e Schmidt, Advanced
/// Mechanics of Materials, 6ª ed., 7.1), sem trava lateral a flecha na direção da carga é P·L³/(48·E)·Iy/(Ix·Iy − Ixy²),
/// acima de 1,5 vez a dos eixos da seção, e a barra desloca também de lado.
/// </summary>
public sealed class PrincipalAxesDocumentTests
{
    private const string Angle = "L 50,80 x 3,17";

    [Fact]
    public void Angle_beam_bends_about_the_principal_axes()
    {
        var m = new StructuralModel();
        var profile = ProfileCatalogs.FindAll(Angle).First();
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
        Assert.True(p.Ix * p.Iy / (p.Ix * p.Iy - p.Ixy * p.Ixy) > 1.5);
        Assert.Equal(1, -mid.Uz / exact, 0.02);
        Assert.True(Math.Abs(mid.Uy) > 0.3 * Math.Abs(mid.Uz));
    }
}
