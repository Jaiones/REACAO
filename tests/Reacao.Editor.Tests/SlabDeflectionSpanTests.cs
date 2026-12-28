using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flecha da laje sobre vigas que descem: a da laje em relação às vigas contra o vão dela, e a do conjunto, até os apoios,
/// contra a diagonal dos dois vãos (NBR 6118:2023, Tabela 13.3, que supõe apoios fixos).
/// </summary>
public sealed class SlabDeflectionSpanTests
{
    // Laje 4 × 6 m, h = 12 cm, armada em x, sobre duas vigas de 6 m (x = 0 e x = 4) em pilares de 3 m; 5 kN/m² além do peso.
    private static (StructuralModel Model, ResultSet Set) Run(double beamHeight, SwayImperfection? sway = null, int bars = 1)
    {
        var m = new StructuralModel();
        var c30 = Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var (beam, column) = (new RectangleSection(0.20, beamHeight).ToCoreSection(), new RectangleSection(0.20, 0.20).ToCoreSection());
        var (node, member) = (1, 1);
        var g = new LoadCase("G", includeSelfWeight: true);
        foreach (var x in new[] { 0.0, 4.0 })
        {
            var line = Enumerable.Range(0, bars + 1).Select(i => m.AddNode(node++, x, 6.0 * i / bars, 3)).ToList();
            for (var i = 0; i < bars; i++)
                m.AddMember(new Member(member++, line[i], line[i + 1], beam, c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            foreach (var top in new[] { line[0], line[^1] })
            {
                var foot = m.AddNode(node++, top.X, top.Y, 0);
                m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
                m.AddMember(new Member(member++, foot, top, column, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
            }
        }

        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 6, 3), new(0, 6, 3)], 0.12, c30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        g.Add(new PlatePressure(1, -5));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(g, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        m.Analysis = m.Analysis with { Imperfection = sway };
        var doc = ModelBridge.FromModel(m);
        return (ModelBridge.ToModel(doc), AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
    }

    private static SlabServiceRow Row((StructuralModel Model, ResultSet Set) r) => SlabChecks.Serviceability(r.Model, r.Set).Single();

    [Fact]
    public void Slab_and_beams_are_checked_each_against_its_own_span()
    {
        var (soft, stiff) = (Row(Run(0.40)), Row(Run(1.50)));
        Assert.Equal(4.0 / 250, soft.SlabLimit!.Value, 9);
        Assert.Equal(Math.Sqrt(4 * 4 + 6 * 6) / 250, soft.DeflectionLimit, 9);
        // A viga mole desce e leva a laje junto: muda o conjunto, quase não muda a laje em relação às vigas.
        Assert.True(soft.Deflection > 2 * soft.SlabDeflection);
        Assert.InRange(soft.SlabDeflection!.Value / stiff.SlabDeflection!.Value, 0.8, 1.25);
        Assert.InRange(stiff.Deflection / stiff.SlabDeflection.Value, 0.9, 1.25);
        // Aproveitamento: o pior dos dois.
        Assert.Equal(Math.Max(soft.Deflection / soft.DeflectionLimit, soft.SlabDeflection.Value / soft.SlabLimit.Value), soft.DeflectionUse, 9);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, -1)]
    public void Sway_does_not_change_the_slab_deflection(double x, double y)
    {
        // Com o desaprumo, as vigas eram procuradas nos nós já inclinados e não apareciam: a flecha saía até a metade.
        var (plumb, tilted) = (Row(Run(0.40)), Row(Run(0.40, new SwayImperfection(x, y, 200))));
        Assert.Equal(1, tilted.Deflection / plumb.Deflection, 0.02);
        Assert.Equal(1, tilted.SlabDeflection!.Value / plumb.SlabDeflection!.Value, 0.02);
        Assert.Equal(plumb.DeflectionLimit, tilted.DeflectionLimit, 6);
    }

    [Fact]
    public void Detailing_is_kept_with_the_analysis_until_the_model_changes()
    {
        var (model, set) = Run(0.40);
        var beam = model.Members.First(m => m.Design!.Role == MemberRole.Beam).Id;
        var first = ConcreteMemberDesigner.BeamRebars(model, beam, new ResultDesignForces(set));
        Assert.NotNull(first);
        // Cada relatório cria os próprios esforços sobre a mesma análise.
        Assert.Same(first, ConcreteMemberDesigner.BeamRebars(model, beam, new ResultDesignForces(set)));

        // Mudar a armadura gera outro modelo, sem calcular de novo: o detalhamento segue as barras novas.
        var edited = ModelBridge.FromModel(model);
        edited = edited with { Reinforcements = [new MemberReinforcement(beam) { Bottom = new BarSet(3, 0.025) }] };
        var after = ConcreteMemberDesigner.BeamRebars(ModelBridge.ToModel(edited), beam, new ResultDesignForces(set));
        Assert.Contains(after!.Bars, b => Math.Abs(b.Diameter - 0.025) < 1e-9);
        Assert.DoesNotContain(first.Bars, b => Math.Abs(b.Diameter - 0.025) < 1e-9);
    }
}
