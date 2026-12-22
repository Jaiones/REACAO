using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial de um prédio de concreto pequeno: laje lisa de 8 × 8 m e 18 cm sobre nove pilares 30 × 30 de 3 m, cada um numa
// sapata de 1,6 × 1,6 m. O memorial tem de trazer as barras de concreto, a laje, a punção e as fundações, com as mesmas
// contas das telas (cada uma testada no seu lugar); aqui se confere que nada fica de fora e que a impressão não corta tabela.
public sealed class ProjectMemorialTests
{
    private const double E = 26_838_405, L = 8, H = 0.18;

    private static readonly Material C30 = new("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    internal static StructuralModel Building()
    {
        var m = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 3), new Vector3(L, 0, 3), new Vector3(L, L, 3), new Vector3(0, L, 3) };
        m.SetPlate(new Plate(1, outline, H, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        const double c = 0.3;
        var section = new Section("30x30", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4))
        {
            Bounds = new SectionBounds(-c / 2, c / 2, -c / 2, c / 2),
        };
        var id = 0;
        var foundations = new List<Foundation>();
        foreach (var x in new[] { 0.0, L / 2, L })
        {
            foreach (var y in new[] { 0.0, L / 2, L })
            {
                id++;
                var bottom = m.AddNode(100 + id, x, y, 0);
                var top = m.AddNode(200 + id, x, y, 3);
                m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
                m.AddMember(new Member(id, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
                foundations.Add(new Foundation(id, FoundationKind.Footing, [new FoundationColumn(bottom.Id, c, c)], 1.6, 1.6, 0.5, 0.05, 25_000)
                {
                    SoilPressure = 300,
                });
            }
        }

        m.Foundations = foundations;
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new PlatePressure(1, -5));
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        q.Add(new PlatePressure(1, -3));
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (g, 1.4), (q, 1.4));
        m.AddCombination("ELS", (g, 1.0), (q, 1.0));
        m.AddCombination(new LoadCombination("QP", [(g, 1.0), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(g, 1.0), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        return m;
    }

    [Fact]
    public void Concrete_building_memorial_has_members_slab_punching_and_foundations()
    {
        var model = Building();
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);

        var doc = ProjectMemorial.Build(model, set, ApostilaLevel.Technical);

        Assert.All(doc.Data.Cases, c => Assert.Equal(1, c.LoadCount)); // a carga de laje conta (saía "0 cargas")
        Assert.Contains("1 laje ou parede", doc.ToHtml(), StringComparison.Ordinal);

        var columns = doc.Elements.Where(e => e.Group == ProjectMemorial.ConcreteGroup).ToList();
        Assert.Equal(9, columns.Count);
        Assert.All(columns, e => Assert.NotEmpty(e.Checks));
        Assert.StartsWith("Barra 1 (30x30)", columns[0].Name, StringComparison.Ordinal);
        var footings = doc.Elements.Where(e => e.Group == ProjectMemorial.FoundationGroup).ToList();
        Assert.Equal(9, footings.Count);
        Assert.All(footings, e => Assert.NotEmpty(e.Checks)); // as reações das combinações chegaram à sapata
        Assert.DoesNotContain(doc.Elements, e => e.Group == ProjectMemorial.SteelGroup);

        var slabs = Assert.Single(doc.Chapters, c => c.Title == "Lajes e punção");
        Assert.Contains(slabs.Tables, t => t.Title.StartsWith("Lajes maciças", StringComparison.Ordinal) && t.Rows.Count == 1);
        var service = Assert.Single(slabs.Tables, t => t.Title.StartsWith("Lajes maciças: flecha", StringComparison.Ordinal));
        Assert.Equal("L1", Assert.Single(service.Rows)[0]);
        Assert.NotEqual("", service.Rows[0][1]); // flecha calculada, sem erro
        var punching = Assert.Single(slabs.Tables, t => t.Title.StartsWith("Punção", StringComparison.Ordinal));
        Assert.Equal(9, punching.Rows.Count); // interno, bordas e cantos

        var steel = Assert.Single(doc.Chapters, c => c.Title == "Armadura das fundações");
        var list = steel.Tables[0];
        Assert.Equal(9, list.Rows.Select(r => r[0]).Distinct().Count()); // posições das 9 sapatas
        Assert.All(list.Rows, r => Assert.True(double.Parse(r[5], System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) > 0));

        var html = doc.ToHtml();
        foreach (var heading in new[] { "Dados e critérios", "Ações e combinações", "Lajes e punção", "Quadro de aproveitamentos", "Verificações", "Referências" })
            Assert.Contains(heading, html, StringComparison.Ordinal);
        Assert.Contains("<caption>Barras de concreto</caption>", html, StringComparison.Ordinal);
        Assert.Contains("<caption>Fundações</caption>", html, StringComparison.Ordinal);
        Assert.Contains("<thead>", html, StringComparison.Ordinal);
        Assert.Contains("beforeprint", html, StringComparison.Ordinal); // passos fechados abrem na impressão
        Assert.Contains("ABNT NBR 6118:2023, 19.5", html, StringComparison.Ordinal);
    }
}
