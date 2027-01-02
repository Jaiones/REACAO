using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Mola lateral da telha nas terças (opção do usuário, desligada por padrão): uma terça biapoiada de 6 m em duas peças,
/// girada 10° com o telhado, com força P no nó do meio ao longo do eixo y local. A mola do nó do meio vale k·L/2 (metade de
/// cada peça), e a flecha lateral é a da viga com mola no meio: δ = P / (48·E·Iz/L³ + k·L/2) (superposição da viga
/// biapoiada com carga no meio, Timoshenko, Strength of Materials, Part I, 3ª ed., tabela de flechas, e da mola).
/// </summary>
public class SheetingSpringTests
{
    private const double L = 6, E = 200e6, Iz = 5e-6, P = 2, K = 50;

    private static StructuralModel Purlin(double? stiffness)
    {
        var m = new StructuralModel { Analysis = AnalysisSettings.Default with { SheetingLateralStiffness = stiffness } };
        var steel = new Material("aço", E, 77, 77e6);
        var section = new Section("terça", 1e-3, 2e-5, Iz, 1e-8);
        var a = m.AddNode(1, 0, 0, 5);
        var b = m.AddNode(2, L / 2, 0, 5);
        var c = m.AddNode(3, L, 0, 5);
        var design = MemberDesign.Default with { Role = MemberRole.Purlin };
        var roll = 10 * Math.PI / 180;
        m.AddMember(new Member(1, a, b, section, steel) { RollAngle = roll, Design = design });
        m.AddMember(new Member(2, b, c, section, steel) { RollAngle = roll, Design = design });
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(c, [false, true, true, false, false, false]));
        var lc = m.AddLoadCase(new LoadCase("vento"));
        lc.Add(new NodalLoad(b, Fy: P * Math.Cos(roll), Fz: P * Math.Sin(roll)));
        return m;
    }

    [Fact]
    public void Spring_on_the_purlin_lateral_axis_adds_k_times_the_tributary_length()
    {
        var model = Purlin(K);
        Assert.True(AnalysisModel.IsNeeded(model));
        var analysis = AnalysisModel.Build(model);
        var spring = Assert.Single(analysis.Model.Supports, s => s.Node.Id == 2);
        Assert.Equal(K * L / 2, spring.Springs[1], 9);
        Assert.Contains(analysis.Notes, n => n.Contains("Mola lateral da telha", StringComparison.Ordinal));

        var r = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        var d = r.Displacement(2);
        var roll = 10 * Math.PI / 180;
        var lateral = d.Uy * Math.Cos(roll) + d.Uz * Math.Sin(roll);
        Assert.Equal(P / (48 * E * Iz / (L * L * L) + K * L / 2), lateral, 1e-9);
    }

    [Fact]
    public void Without_the_option_nothing_changes_and_the_file_keeps_the_value()
    {
        Assert.False(AnalysisModel.IsNeeded(Purlin(null)));
        Assert.DoesNotContain("sheetingLateralStiffness", ModelFile.ToJson(Purlin(null)), StringComparison.Ordinal);
        Assert.Equal(K, ModelFile.FromJson(ModelFile.ToJson(Purlin(K))).Analysis.SheetingLateralStiffness);
        Assert.NotEmpty((AnalysisSettings.Default with { SheetingLateralStiffness = 0 }).Validate());
    }
}
