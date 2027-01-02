using Reacao.Catalogs.Quantities;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial: capítulos de estabilidade global e de taxas. Pórtico de aço de dois pavimentos (6 m × 3 m + 3 m) com vento
// lateral: o γz (NBR 6118, 15.5.3: γz = 1/(1 − ΔM_tot,d/M_1,tot,d)) e o B2 (NBR 8800, Anexo C) do capítulo são os do
// GlobalStability com os pavimentos do StoreyBuilder (as contas estão testadas em GlobalStabilityTests); a taxa de aço é a
// massa dos perfis sobre a área em planta.
public sealed class ProjectMemorialStabilityTests
{
    internal static (StructuralModel Model, LoadCase G, LoadCase W) Frame(double gravity = 150)
    {
        var m = new StructuralModel();
        var steel = new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        var column = new Section("pilar", 0.01, 1e-4, 3e-5, 1e-7) { Bounds = new SectionBounds(-0.15, 0.15, -0.1, 0.1) };
        var beam = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7) { Bounds = new SectionBounds(-0.2, 0.2, -0.08, 0.08) };
        var id = 0;
        Node N(double x, double y, double z) => m.AddNode(++id, x, y, z);
        var nodes = new Dictionary<(double, double, double), Node>();
        Node At(double x, double y, double z) => nodes.TryGetValue((x, y, z), out var n) ? n : nodes[(x, y, z)] = N(x, y, z);
        var mid = 0;
        foreach (var y in new[] { 0.0, 5.0 })
        {
            foreach (var x in new[] { 0.0, 6.0 })
            {
                m.AddSupport(Support.Fixed(At(x, y, 0)));
                m.AddMember(new Member(++mid, At(x, y, 0), At(x, y, 3), column, steel));
                m.AddMember(new Member(++mid, At(x, y, 3), At(x, y, 6), column, steel));
            }

            foreach (var z in new[] { 3.0, 6.0 })
                m.AddMember(new Member(++mid, At(0, y, z), At(6, y, z), beam, steel));
        }

        foreach (var x in new[] { 0.0, 6.0 })
            foreach (var z in new[] { 3.0, 6.0 })
                m.AddMember(new Member(++mid, At(x, 0, z), At(x, 5, z), beam, steel));

        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        foreach (var n in nodes.Values.Where(n => n.Z > 0))
            g.Add(new NodalLoad(n, Fz: -gravity));
        var w = new LoadCase("V") { Nature = LoadNature.Wind };
        foreach (var n in nodes.Values.Where(n => n.Z > 0 && n.X == 0))
            w.Add(new NodalLoad(n, Fx: 5));
        m.AddLoadCase(g);
        m.AddLoadCase(w);
        return (m, g, w);
    }

    [Fact]
    public void Memorial_has_gamma_z_b2_and_the_steel_rate()
    {
        var (m, g, w) = Frame();
        m.AddCombination("ELU", (g, 1.25), (w, 1.4));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        var chapter = Assert.Single(doc.Chapters, c => c.Title == "Estabilidade global");
        var row = Assert.Single(chapter.Tables[0].Rows, r => r[1] == "X");
        var state = set.States.Single(s => s.Name == "ELU").State!;
        var input = StoreyBuilder.Build(set.Model!, state, 0)!;
        var gz = GlobalStability.GammaZ(input.Storeys).GammaZ;
        Assert.True(gz > 1);
        Assert.Equal(gz.ToString("0.000", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")), row[2]);
        Assert.NotEqual("—", row[4]); // B2
        Assert.Contains(chapter.Norms, n => n.Code == "ABNT NBR 8800");

        var rates = Assert.Single(doc.Chapters, c => c.Title == "Quantitativos e taxas");
        var rate = Quantities.SteelMass(m.Members) / Quantities.PlanArea(m.Members);
        Assert.Equal(rate.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " kg/m²", rates.Tables[0].Rows[0][3]);
        Assert.Contains("Estabilidade global", doc.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void Concrete_building_memorial_has_the_reinforcement_rate()
    {
        var model = ProjectMemorialTests.Building();
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(model, set, ApostilaLevel.Technical);

        var rows = Assert.Single(doc.Chapters, c => c.Title == "Quantitativos e taxas").Tables[0].Rows;
        // Com a armadura das lajes, como a tela do concreto (#1454 em diante).
        var q = Reacao.Codes.Concrete.ConcreteMemberDesigner.Quantities(model, new ResultDesignForces(set), TestContext.Current.CancellationToken,
            SlabChecks.Flexure(model, set).ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY)), SlabChecks.Moments(model, set));
        Assert.True(q.Rate > 0);
        Assert.Equal(q.Rate.ToString("0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " kg/m³", rows.Single(r => r[0] == "Armadura do concreto")[3]);
    }

    /// <summary>
    /// Duas combinações com grande deslocabilidade (B2 &gt; 1,4, NBR 8800, 4.10.4) na mesma direção: as duas ficam no quadro,
    /// em vermelho, e não só a pior (defeito do #1233, que marcava como recusada toda combinação com B2 calculado).
    /// </summary>
    [Fact]
    public void Large_sway_combinations_all_stay_in_red()
    {
        var (m, g, w) = Frame(gravity: 2000);
        m.AddCombination("ELU 1", (g, 1.25), (w, 1.4));
        m.AddCombination("ELU 2", (g, 1.2), (w, 1.4));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var table = Assert.Single(ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Chapters, c => c.Title == "Estabilidade global").Tables[0];
        var large = table.Rows.Select((r, i) => (r, i)).Where(t => t.r[1] == "X" && t.r[5] == "grande").ToList();
        Assert.True(2 == large.Count, string.Join("\n", table.Rows.Select(r => string.Join(" | ", r))));
        Assert.All(large, t => Assert.Contains(t.i, table.Failing));
    }

    /// <summary>
    /// Pilares que se deslocam contra o vento (momento da carga permanente): o B2 não se aplica. Na análise linear a linha
    /// reprova; com P-Delta os esforços já são de 2ª ordem, e o memorial não pode concluir "não atende" por ela (galpão da
    /// v1.0, 26/12: tudo atendia e a conclusão dizia o contrário).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drift_against_the_wind_fails_only_without_second_order(bool secondOrder)
    {
        var (m, g, w) = Frame();
        foreach (var n in m.Nodes.Where(n => n.Z > 0))
            g.Add(new NodalLoad(n, My: -40));
        m.AddCombination("ELU", (g, 1.25), (w, 1.4));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken, secondOrder: secondOrder);
        var table = Assert.Single(ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Chapters, c => c.Title == "Estabilidade global").Tables[0];
        var row = Assert.Single(table.Rows, r => r[1] == "X");
        Assert.Contains("contra a força horizontal", row[6], StringComparison.Ordinal);
        Assert.Equal(!secondOrder, table.Failing.Count > 0);
    }

    /// <summary>
    /// No concreto, o memorial diz por que a linear basta (γz ≤ 1,1, NBR 6118, 15.5.3) ou deixa a pendência (acima de 1,1,
    /// sem os esforços majorados por 0,95·γz de 15.7.2, ou acima de 1,3); com P-Delta, o γz fica só como classificação.
    /// </summary>
    [Fact]
    public void Concrete_memorial_says_why_linear_analysis_is_enough_or_not()
    {
        // O pavimento de concreto do memorial, com vento nos topos dos pilares de uma fachada.
        var model = ProjectMemorialTests.Building();
        var w = new LoadCase("V") { Nature = LoadNature.Wind };
        foreach (var n in model.Nodes.Where(n => n.Z > 0 && n.X == 0))
            w.Add(new NodalLoad(n, Fx: 10));
        model.AddLoadCase(w);
        model.AddCombination("ELU V", (model.LoadCases[0], 1.4), (model.LoadCases[1], 1.4), (w, 0.84));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var chapter = Assert.Single(ProjectMemorial.Build(model, set, ApostilaLevel.Technical).Chapters, c => c.Title == "Estabilidade global");
        Assert.False(set.SecondOrder);
        var gz = chapter.Tables[0].Rows.Where(r => r[2] != "—").Max(r => double.Parse(r[2], System.Globalization.CultureInfo.GetCultureInfo("pt-BR")));
        var text = Assert.Single(chapter.Paragraphs, p => p.Contains("γz", StringComparison.Ordinal) && p.Contains("15.8", StringComparison.Ordinal));
        Assert.StartsWith(gz <= 1.1 ? "Análise linear" : "Pendência", text, StringComparison.Ordinal);
        // Sem desaprumo no cálculo, a conta da NBR 6118, 11.3.3.4.1 (vento contra desaprumo na base) aparece com a alínea.
        var sway = Assert.Single(chapter.Paragraphs, p => p.Contains("11.3.3.4.1", StringComparison.Ordinal));
        Assert.Contains("θa = 1/", sway, StringComparison.Ordinal);
        Assert.Contains("em X", sway, StringComparison.Ordinal);

        Assert.StartsWith("Análise linear", ProjectMemorial.Order(model, set, 1.08), StringComparison.Ordinal);
        Assert.Contains("0,95·γz", ProjectMemorial.Order(model, set, 1.2), StringComparison.Ordinal);
        Assert.Contains("obrigatória", ProjectMemorial.Order(model, set, 1.4), StringComparison.Ordinal);
        Assert.StartsWith("Análise de 2ª ordem", ProjectMemorial.Order(model, new ResultSet(0, set.Model, [], []) { SecondOrder = true }, 1.2), StringComparison.Ordinal);
        Assert.Null(ProjectMemorial.Order(model, new ResultSet(0, set.Model, [], []), 1.2)); // outro motor: não se sabe a ordem

        // Com o TRRF no critério, γz acima de 1,30 deixa a pendência do incêndio nos pilares (NBR 15200).
        Assert.DoesNotContain("incêndio", ProjectMemorial.Order(model, set, 1.4), StringComparison.Ordinal);
        model.SetDesignCriterion(new("Fogo", MaterialKind.CastInPlaceConcrete, MemberDesign.Default) { Options = new Dictionary<string, string> { [Reacao.Codes.Concrete.ConcreteCriteriaKeys.FireMinutes] = "60" } });
        Assert.Contains("incêndio", ProjectMemorial.Order(model, set, 1.31), StringComparison.Ordinal);
        Assert.DoesNotContain("incêndio", ProjectMemorial.Order(model, set, 1.3), StringComparison.Ordinal);

        // Rigidez de 15.7.3 desligada no modelo: o texto avisa; ligada (0,8 pilar, 0,4 viga, 0,3 laje), não.
        Assert.Contains("15.7.3 está desligada", ProjectMemorial.Order(model, set, 1.08), StringComparison.Ordinal);
        string With(Reacao.Editor.Editing.ConcreteStiffness factors)
        {
            foreach (var m in model.Members.ToList())
                if (factors.For(model.EffectiveDesign(m).Role) is { } f)
                    model.ReplaceMember(m.WithModifiers(StiffnessModifiers.Bending(f)));
            foreach (var p in model.Plates.ToList())
                model.SetPlate(p with { StiffnessFactor = factors.Slab });
            return ProjectMemorial.Order(model, set, 1.08)!;
        }

        var usual = With(new());
        Assert.Contains("0,4 nas vigas, 0,8 nos pilares", usual.Replace("0,40", "0,4").Replace("0,80", "0,8"), StringComparison.Ordinal);
        Assert.DoesNotContain("Aviso", usual, StringComparison.Ordinal);
        // Fator digitado: o pilar com 0,9 passa do que a norma aceita.
        Assert.Contains("contra a segurança", With(new(Column: 0.9)), StringComparison.Ordinal);
    }
}
