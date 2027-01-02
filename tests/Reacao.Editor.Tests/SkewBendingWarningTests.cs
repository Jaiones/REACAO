using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga biapoiada de 3 m em L 50,80 x 3,17 com carga no meio, na direção de uma aba. O modelo flete a seção nos eixos das
/// abas: flecha P·L³/(48·E·Ix). Pela flexão assimétrica (Boresi e Schmidt, Advanced Mechanics of Materials, 6ª ed., 7.1),
/// sem trava lateral a flecha na direção da carga é a do modelo vezes Ix·Iy/(Ix·Iy − Ixy²), acima de 1,5 na cantoneira de
/// abas iguais. A análise avisa com FLEXAO_EIXOS_NAO_PRINCIPAIS; com perfil I, não.
/// </summary>
public sealed class SkewBendingWarningTests
{
    private const string Angle = "L 50,80 x 3,17";

    private static ResultSet Run(string profile)
    {
        var m = new StructuralModel();
        var p = ProfileCatalogs.FindAll(profile).First();
        var steel = new Material("A36", 200e6, 78.5, 77e6) { Kind = MaterialKind.Steel };
        var (a, c, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 1.5, 0, 0), m.AddNode(3, 3, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        m.AddMember(new Member(1, a, c, p.Section.ToCoreSection(), steel));
        m.AddMember(new Member(2, c, b, p.Section.ToCoreSection(), steel));
        var lc = new LoadCase("Q");
        lc.Add(new NodalLoad(c, 0, 0, -1));
        m.AddLoadCase(lc);
        return AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Angle_beam_warns_that_the_deflection_is_higher()
    {
        var set = Run(Angle);
        var p = ProfileCatalogs.FindAll(Angle).First().Section.Properties;
        var model = -set.States.First(s => s.Name == "Q").State!.Displacement(2).Uz;
        Assert.Equal(1, model * 48 * 200e6 * p.Ix / 27, 0.02);
        Assert.True(p.Ix * p.Iy / (p.Ix * p.Iy - p.Ixy * p.Ixy) > 1.5);
        Assert.Contains(set.Messages, x => x.Code == "FLEXAO_EIXOS_NAO_PRINCIPAIS" && x.Text.Contains("Barras: 1, 2."));
        Assert.DoesNotContain(Run("W 150 x 13,0").Messages, x => x.Code == "FLEXAO_EIXOS_NAO_PRINCIPAIS");
    }
}
