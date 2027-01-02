using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flecha da viga depois da construção da parede (NBR 6118:2023, Tabela 13.3), com o resultado do motor: o desconto é a
/// flecha elástica do peso próprio da biapoiada, 5·g·ℓ⁴/(384·Ecs·Ic).
/// </summary>
public sealed class WallDeflectionTests
{
    [Fact]
    public void Self_weight_case_of_the_analysis_is_what_comes_out_of_the_final_deflection()
    {
        const double L = 6, wall = 8;
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, L, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        // Com o 0,4·EcIc de 15.7.3 na análise: o desconto também volta à rigidez integral.
        var beam = new Member(1, a, b, new RectangleSection(0.15, 0.50).ToCoreSection(), c30)
        {
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Active = new DeflectionLimit(500) } },
            Modifiers = StiffnessModifiers.Bending(0.4),
        };
        m.AddMember(beam);
        var weight = new LoadCase("PP", true);
        var masonry = new LoadCase("Parede").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -wall));
        m.AddLoadCase(weight);
        m.AddLoadCase(masonry);
        m.AddCombination(new LoadCombination("ELU", [(weight, 1.4), (masonry, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(weight, 1.0), (masonry, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);

        var check = Assert.Single(new ConcreteMemberDesigner().Check(ModelBridge.ToModel(doc), new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken))
            .Checks.Single(c => c.Id == "FLECHA_PAREDE");

        double Of(string name) => check.Trail.Symbols.Single(s => s.Name == name).Value;
        var g = c30.UnitWeight * 0.15 * 0.50;
        var expected = 5 * g * Math.Pow(L, 4) / (384 * c30.ElasticModulus * 0.15 * Math.Pow(0.5, 3) / 12);
        Assert.InRange(Of("δ0,pp"), 0.99 * expected, 1.03 * expected); // a análise soma a parcela de cortante
        Assert.Equal((Of("δ") - Of("δ0,pp")) / 0.010, check.Utilization, 9); // 6 m/500 = 12 mm: valem os 10 mm
    }

    [Theory]
    [InlineData(false, 6, 24, 500)] // biapoiada: θ = q·ℓ³/(24·EI)
    [InlineData(true, 1.5, 6, 500)] // balanço engastado: θ = q·ℓ³/(6·EI)
    [InlineData(false, 6, 24, 250)] // divisória leve: a tabela não limita a rotação
    public void Rotation_under_a_masonry_wall_is_checked_against_the_table(bool cantilever, double length, double k, double ratio)
    {
        // NBR 6118:2023, Tabela 13.3 (0,0017 rad depois da parede de alvenaria); rotações de Gere e Goodno, Mecânica dos Materiais, 7. ed.,
        // 2010, tabelas G-1 (caso 1) e G-2 (caso 1). A fissurada leva a rigidez da flecha, e sai a do peso próprio, sem fissura.
        const double wall = 8;
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, length, 0, 0));
        m.AddSupport(new Support(a, cantilever ? [true, true, true, true, true, true] : [true, true, true, true, false, false]));
        if (!cantilever)
            m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        var beam = new Member(1, a, b, new RectangleSection(0.15, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Active = new DeflectionLimit(ratio) } } };
        m.AddMember(beam);
        var weight = new LoadCase("PP", true);
        var masonry = new LoadCase("Parede").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -wall));
        m.AddLoadCase(weight);
        m.AddLoadCase(masonry);
        m.AddCombination(new LoadCombination("ELU", [(weight, 1.4), (masonry, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(weight, 1.0), (masonry, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var result = Assert.Single(new ConcreteMemberDesigner().Check(ModelBridge.ToModel(doc),
            new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken)), cancellationToken: TestContext.Current.CancellationToken));
        if (ratio <= 250)
        {
            Assert.DoesNotContain(result.Notes, n => n.Id == "GIRO_SOB_PAREDE");
            return;
        }

        double Of(string name) => result.Checks.Single(c => c.Id == (name == "θ" ? "FLECHA_PAREDE" : "FLECHA")).Trail.Symbols.Single(s => s.Name == name).Value;
        var (g, cube) = (c30.UnitWeight * 0.15 * 0.50, Math.Pow(length, 3) / k);
        var expected = (g + wall) * cube / Of("(EI)eq") * (1 + Of("αf")) - g * cube / (c30.ElasticModulus * 0.15 * Math.Pow(0.5, 3) / 12);
        Assert.InRange(Of("θ"), 0.98 * expected, 1.02 * expected);
        // Acima do limite sai o aviso com o valor, sem reprovar.
        Assert.Equal(Of("θ") > 0.0017, result.Notes.Any(n => n.Id == "GIRO_SOB_PAREDE"));
        Assert.DoesNotContain(result.Checks, c => c.Id == "GIRO");
    }

    [Fact]
    public void Steel_beam_with_the_active_limit_gets_a_pending_note_instead_of_silence()
    {
        var m = new StructuralModel();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        Assert.True(Reacao.Catalogs.Profiles.ProfileCatalogs.Nbr5884.TryFind("CVS 450 x 116", out var profile));
        var beam = new Member(1, a, b, profile!.ToCoreSection(), Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350), Active = new DeflectionLimit(500) } } };
        m.AddMember(beam);
        var q = new LoadCase("G", true);
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var notes = Assert.Single(new SteelMemberDesigner().Check(ModelBridge.ToModel(doc), new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken)).Notes;
        Assert.Contains(notes, n => n.Id == PendingChecks.ActiveDeflection);
        Assert.Contains(PendingChecks.ActiveDeflection, PendingChecks.Codes);
    }
}
