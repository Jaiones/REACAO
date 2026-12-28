using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Desaprumo nas quatro direções num cálculo só (NBR 6118:2023, 11.3.3.4.1): a envoltória é o pior das quatro rodadas.</summary>
public sealed class SwayEnvelopeTests
{
    private const double Ratio = 200;

    // Pórtico espacial de um andar, 4 × 5 × 3 m, sem simetria de carga: os quatro sentidos dão esforços diferentes.
    private static ModelDocument Frame()
    {
        var c30 = Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        var (column, beam) = (new RectangleSection(0.2, 0.4).ToCoreSection(), new RectangleSection(0.2, 0.5).ToCoreSection());
        (double X, double Y)[] plan = [(0, 0), (4, 0), (4, 5), (0, 5)];
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (m.AddNode(i + 1, plan[i].X, plan[i].Y, 0), m.AddNode(i + 5, plan[i].X, plan[i].Y, 3));
            m.AddSupport(new Support(a, [true, true, true, true, true, true]));
            m.AddMember(new Member(i + 1, a, b, column, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        var dead = m.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        var live = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        for (var i = 0; i < 4; i++)
        {
            var bar = m.AddMember(new Member(i + 5, m.GetNode(i + 5), m.GetNode((i + 1) % 4 + 5), beam, c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            dead.Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, -20 - 5 * i));
            live.Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, -5));
        }

        var d = ModelBridge.FromModel(m);
        return PropertyEdits.ReplaceGenerated(CombinationEdits.Nbr8681(d).Entries).Apply(d);
    }

    private static (double Min, double Max) Moment(ModelDocument d, int member, Func<Reacao.Codes.Design.SectionForces, double> of)
    {
        var forces = new ResultDesignForces(AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken));
        var values = forces.Combinations.Where(c => c.Ultimate).SelectMany(c => forces.Stations(member, c.Name)).Select(of).ToList();
        return (values.Min(), values.Max());
    }

    [Fact]
    public void One_run_gives_the_worst_of_the_four()
    {
        var plain = Frame();
        var all = CriteriaEdits.SetSway(null, Ratio).Apply(plain);
        Assert.True(CriteriaEdits.HasSwayEnvelope(all));
        var four = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(s => CriteriaEdits.SetSway(new SwayImperfection(s.Item1, s.Item2, Ratio)).Apply(plain)).ToList();
        for (var member = 1; member <= 8; member++)
            foreach (var of in new Func<Reacao.Codes.Design.SectionForces, double>[] { f => f.My, f => f.Mz })
            {
                var one = Moment(all, member, of);
                var runs = four.Select(d => Moment(d, member, of)).ToList();
                // O desaprumo pequeno (h/200) como força horizontal equivale ao nó inclinado, em 1ª ordem.
                var tolerance = 0.01 * Math.Max(Math.Abs(one.Min), Math.Abs(one.Max)) + 0.05;
                // Na flexão lateral das vigas a envoltória fica um pouco acima: a força equivalente entra ao longo da viga.
                Assert.InRange(one.Min, double.NegativeInfinity, runs.Min(r => r.Min) + tolerance);
                Assert.InRange(one.Max, runs.Max(r => r.Max) - tolerance, double.PositiveInfinity);
                if (member <= 4)
                {
                    Assert.Equal(runs.Min(r => r.Min), one.Min, tolerance);
                    Assert.Equal(runs.Max(r => r.Max), one.Max, tolerance);
                }
            }
    }

    [Fact]
    public void Changing_the_option_never_counts_the_sway_twice()
    {
        var plain = Frame();
        var all = CriteriaEdits.SetSway(null, Ratio).Apply(CriteriaEdits.SetSway(new SwayImperfection(1, 0, Ratio)).Apply(plain));
        Assert.Null(all.Analysis.Imperfection);
        Assert.Equal(4, all.LoadCases.Count(c => c.Imperfection is not null)); // G e Q, em X e Y
        var single = CriteriaEdits.SetSway(new SwayImperfection(0, 1, Ratio)).Apply(all);
        Assert.False(CriteriaEdits.HasSwayEnvelope(single));
        Assert.DoesNotContain(single.LoadCases, c => c.Imperfection is not null);
        Assert.Equal(plain.Combinations.Select(c => c.Name), single.Combinations.Select(c => c.Name));
        Assert.Equal(plain.LoadCases, CriteriaEdits.SetSway(null).Apply(all).LoadCases);
    }
}
