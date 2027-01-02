using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Cargas de um prédio de concreto pequeno do lançamento às combinações, contra a conta à mão (pedido do coordenador, 02/01/2027).
/// Um pavimento: laje de 4 × 5 m e 10 cm nos eixos de quatro vigas de 15 × 40 cm sobre quatro pilares de 20 × 20 cm e 3 m, C25
/// (25 kN/m³); revestimento 1,0 kN/m², alvenaria 3 kN/m nas vigas, sobrecarga 1,5 kN/m².
/// Peso próprio: laje 4·5·0,10·25 = 50; vigas 18·0,15·0,40·25 = 27, menos o concreto comum com a laje (meia largura dentro da
/// laje) 18·0,075·0,10·25 = 3,375; pilares 4·3·0,2·0,2·25 = 12; total 85,625 kN. Revestimento 20, alvenaria 54, sobrecarga 30 kN.
/// NBR 8681:2025: γg 1,35 no peso próprio moldado no local e 1,5 nos elementos construtivos em geral (Tabela 1), 1,0 quando
/// favoráveis; γq 1,5 (Tabela 4). ELU-N 1 = 1,35·85,625 + 1,5·(20 + 54 + 30) = 271,594 kN. Sem classe de uso, os ψ são os de
/// depósito (os maiores; a norma avisa): quase permanente 85,625 + 20 + 54 + 0,6·30 = 177,625 kN.
/// </summary>
public class SmallConcreteBuildingLoadsTests
{
    internal static ModelDocument Building()
    {
        var m = new StructuralModel();
        var c25 = new Material("C25", 25e6, 25, 10.4e6) { Kind = MaterialKind.CastInPlaceConcrete };
        Section Rect(string name, double b, double h) => new(name, b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * b * b * b * h)
        {
            Bounds = new SectionBounds(-b / 2, b / 2, -h / 2, h / 2),
        };
        var column = Rect("P 20x20", 0.2, 0.2);
        var beam = Rect("V 15x40", 0.15, 0.4);
        var corners = new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 5.0), (0.0, 5.0) };
        var top = new Node[4];
        for (var i = 0; i < 4; i++)
        {
            var b = m.AddNode(i + 1, corners[i].Item1, corners[i].Item2, 0);
            top[i] = m.AddNode(i + 11, corners[i].Item1, corners[i].Item2, 3);
            m.AddSupport(Support.Fixed(b));
            m.AddMember(new Member(i + 1, b, top[i], column, c25));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 11, top[i], top[(i + 1) % 4], beam, c25));
        m.SetPlate(new Plate(21, top.Select(n => new Vector3(n.X, n.Y, n.Z)).ToList(), 0.10, c25, 0.5) { Kind = PlateKind.Slab });
        var pp = new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        var rev = new LoadCase("Revestimento") { Nature = LoadNature.Permanent };
        rev.Add(new PlatePressure(21, -1.0, ShellLoadDirection.GlobalZ));
        var wall = new LoadCase("Alvenaria") { Nature = LoadNature.Permanent };
        foreach (var id in new[] { 11, 12, 13, 14 })
            wall.Add(new MemberUniformLoad(m.Members.First(x => x.Id == id), LoadDirection.GlobalZ, -3.0));
        var use = new LoadCase("Sobrecarga") { Nature = LoadNature.Variable };
        use.Add(new PlatePressure(21, -1.5, ShellLoadDirection.GlobalZ));
        foreach (var c in new[] { pp, rev, wall, use })
            m.AddLoadCase(c);
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void Loads_reach_the_supports_and_the_combinations_as_by_hand()
    {
        var d = Building();
        d = CombinationEdits.Generate(d).Edit!.Apply(d);
        var set = AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        double Sum(string name) => new[] { 1, 2, 3, 4 }.Sum(n => set.States.Single(s => s.Name == name).State!.Reaction(n).Fz);
        Assert.Equal(85.625, Sum("PP"), 3);
        Assert.Equal(20, Sum("Revestimento"), 6);
        Assert.Equal(54, Sum("Alvenaria"), 6);
        Assert.Equal(30, Sum("Sobrecarga"), 6);

        string Terms(string name) => string.Join(" + ", d.Combinations.Single(c => c.Name == name).Terms.Select(t => $"{t.Factor}·{d.LoadCases.First(x => x.Key == t.CaseKey).Name}"));
        Assert.Equal("1.35·PP + 1.5·Revestimento + 1.5·Alvenaria + 1.5·Sobrecarga", Terms("ELU-N 1"));
        Assert.Equal(271.594, Sum("ELU-N 1"), 3);
        Assert.Equal(16, d.Combinations.Count(c => c.Name.StartsWith("ELU-N", StringComparison.Ordinal)));
        Assert.Equal(159.625, d.Combinations.Where(c => c.Name.StartsWith("ELU-N", StringComparison.Ordinal)).Min(c => Sum(c.Name)), 3);
        Assert.Equal(177.625, Sum("ELS-QP 1"), 3);
        Assert.Equal(189.625, Sum("ELS-R 1"), 3);
    }
}
