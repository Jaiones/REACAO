using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flambagem do modelo inteiro com pilar de cantoneira: o modelo flete nos eixos principais (formato 73), mas não acopla a
/// torção pelo centro de torção. Pilar biapoiado de 3 m de L 50,80 x 3,17: o fator do modelo é o Euler no eixo principal
/// menor (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., 5.3), e a análise avisa com FLAMBAGEM_SECAO_ASSIMETRICA
/// pela torção que falta. Com perfil I, não.
/// </summary>
public sealed class BucklingAsymmetricSectionTests
{
    private static ResultSet Run(string profile)
    {
        var m = new StructuralModel();
        var p = ProfileCatalogs.FindAll(profile).First();
        var steel = new Material("A36", 200e6, 78.5, 77e6) { Kind = MaterialKind.Steel };
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3));
        m.AddSupport(new Support(a, [true, true, true, false, false, true]));
        m.AddSupport(new Support(b, [true, true, false, false, false, true]));
        m.AddMember(new Member(1, a, b, p.Section.ToCoreSection(), steel));
        var lc = new LoadCase("P");
        lc.Add(new NodalLoad(b, 0, 0, -1));
        m.AddLoadCase(lc);
        return AnalysisRunner.RunBuckling(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Angle_column_buckles_about_the_minor_principal_axis_and_warns()
    {
        var set = Run("L 50,80 x 3,17");
        var p = ProfileCatalogs.FindAll("L 50,80 x 3,17").First().Section.Properties;
        var minor = (p.Ix + p.Iy) / 2 - Math.Sqrt(Math.Pow((p.Ix - p.Iy) / 2, 2) + p.Ixy * p.Ixy);
        var euler = Math.PI * Math.PI * 200e6 * minor / 9;
        Assert.InRange(set.States[0].Mode!.Value / euler, 0.99, 1.02);
        Assert.Contains(set.Messages, x => x.Code == "FLAMBAGEM_SECAO_ASSIMETRICA" && x.Text.Contains("Barras: 1."));
        Assert.DoesNotContain(Run("W 150 x 13,0").Messages, x => x.Code == "FLAMBAGEM_SECAO_ASSIMETRICA");
    }
}
