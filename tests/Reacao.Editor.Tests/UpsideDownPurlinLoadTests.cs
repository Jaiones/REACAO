using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// A mesma terça, com a mesma carga no espaço, girada de 180° em torno do eixo: do modelo à verificação, o aproveitamento é o
/// mesmo na gravidade e na sucção (simetria; perfil simétrico em relação ao eixo x, carga no centro da seção).
/// </summary>
public sealed class UpsideDownPurlinLoadTests
{
    private static double Worst(string profile, double roll, double load)
    {
        var m = new StructuralModel();
        var section = ProfileCatalogs.FindAll(profile).First(p => p.Designation == profile).ToCoreSection();
        var (a, b) = (m.AddNode(1, 0, 0, 6), m.AddNode(2, 0, 5, 6));
        var purlin = new Member(1, a, b, section, SteelGrades.MR250.ToCoreMaterial())
        {
            RollAngle = roll,
            Design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [2.5] } } },
        };
        m.AddMember(purlin);
        m.AddSupport(new Support(a, [true, true, true, false, true, false]));
        m.AddSupport(new Support(b, [true, false, true, false, false, false]));
        var g = m.AddLoadCase(new LoadCase("Q"));
        g.Add(new MemberDistributedLoad(purlin, LoadDirection.GlobalZ, load, load));
        m.AddCombination("ELU-N 1", (g, 1.0));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        return new SteelMemberDesigner().Check(set.Model!, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken)
            .Single().Checks.Max(c => c.Utilization);
    }

    [Theory]
    [InlineData("Ue 200 x 75 x 20 x 2,00")]
    [InlineData("W 200 x 15,0")]
    public void Mesma_carga_no_espaco_da_o_mesmo_aproveitamento(string profile)
    {
        var (gravity, uplift) = (Worst(profile, 0, -1.5), Worst(profile, 0, 1.5));
        Assert.True(gravity < 0.95 * uplift, $"{gravity} {uplift}");
        Assert.Equal(gravity, Worst(profile, Math.PI, -1.5), 6);
        Assert.Equal(uplift, Worst(profile, Math.PI, 1.5), 6);
    }
}
