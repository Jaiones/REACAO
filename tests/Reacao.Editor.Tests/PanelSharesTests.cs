using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Pano de 6 × 4 m sobre três terças em y = 0, 2 e 4 m, apoiadas nas pontas, q = −0,5 kN/m² (gravidade). Área de influência à
// mão (faixa até o meio do vão entre terças): 6·1 = 6 m² nas de borda e 6·2 = 12 m² na do meio; carga total 0,5·24 = 12 kN.
// Com a terça do meio 5 mm acima do plano (nó fora do telhado, o defeito achado no galpão antes do #955), ela não recebe nada,
// as de borda levam 6·2 = 12 m² cada e a soma das reações ainda bate: só a lista de barras sem carga mostra o erro.
public sealed class PanelSharesTests
{
    private static StructuralModel Roof(double lift)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        var s = new Section("terça", 0.002, 4e-6, 1e-6, 1e-8) { Bounds = new SectionBounds(-0.1, 0.1, -0.05, 0.05) };
        for (var i = 0; i < 3; i++)
        {
            var z = i == 1 ? lift : 0;
            var a = m.AddNode(2 * i + 1, 0, 2 * i, z);
            var b = m.AddNode(2 * i + 2, 6, 2 * i, z);
            m.AddSupport(Support.Fixed(a));
            m.AddSupport(Support.Fixed(b));
            m.AddMember(new Member(i + 1, a, b, s, steel));
        }

        m.SetLoadPanel(new LoadPanel(1, [new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(6, 4, 0), new Vector3(0, 4, 0)]) { Name = "cobertura" });
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        q.Add(new PanelLoad(1, -0.5));
        m.AddLoadCase(q);
        return m;
    }

    [Fact]
    public void Each_purlin_gets_its_tributary_strip()
    {
        var share = Assert.Single(PanelShares.Of(Roof(0)));
        Assert.Equal(24, share.Area, 9);
        Assert.Equal(6, share.Shares[1], 0.1); // grade de 200 células: a linha do meio do vão cai numa célula
        Assert.Equal(12, share.Shares[2], 0.1);
        Assert.Equal(6, share.Shares[3], 0.1);
        Assert.Equal(0, share.Unassigned, 9);
        Assert.Empty(share.Unloaded);
    }

    // Pano numa direção ao longo de y (a água do galpão gerado, #1034): as terças levam as mesmas faixas, e a viga do pórtico em
    // x = 3, no plano e paralela à direção do vão, não pega carga nenhuma e não é listada como esquecida (no galpão de 10 x 20 m
    // do estudo, as 24 vigas dos pórticos internos saíam no memorial como "sem carga do pano; confira").
    [Fact]
    public void Beam_along_the_span_of_a_one_way_panel_is_not_listed_as_unloaded()
    {
        var m = Roof(0);
        var first = m.Members.First();
        var steel = first.Material;
        var mid0 = m.AddNode(21, 3, 0, 0);
        var mid1 = m.AddNode(22, 3, 4, 0);
        m.AddMember(new Member(9, mid0, mid1, first.Section, steel));
        m.SetLoadPanel(new LoadPanel(1, m.LoadPanels.Single().Outline, PanelDistribution.OneWay) { Name = "cobertura", SpanDirection = new Vector3(0, 1, 0) });
        var share = Assert.Single(PanelShares.Of(m));
        Assert.False(share.Shares.ContainsKey(9));
        Assert.Equal(6, share.Shares[1], 0.1);
        Assert.Equal(12, share.Shares[2], 0.1);
        Assert.Empty(share.Unloaded);
    }

    [Fact]
    public void Purlin_a_few_millimetres_off_the_roof_is_listed_and_the_memorial_says_so()
    {
        var m = Roof(0.005);
        var share = Assert.Single(PanelShares.Of(m));
        Assert.False(share.Shares.ContainsKey(2));
        Assert.Equal(12, share.Shares[1], 0.1);
        Assert.Equal([2], share.Unloaded);

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var c = Assert.Single(PanelShares.Cases(m, set, PanelShares.Of(m)), x => x.Case == "Q");
        Assert.Equal(12, c.Panels, 6);
        Assert.Equal(12, c.ToMembers, 6);
        Assert.Equal(-12, c.Applied.Z, 3);
        Assert.False(c.PanelsLost);
        Assert.False(c.Unbalanced);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        Assert.Contains(doc.Outside, l => l.StartsWith("Pano 1 (cobertura): 1 barra(s)", StringComparison.Ordinal) && l.Contains("(2)", StringComparison.Ordinal));
        Assert.Contains(doc.Chapters, ch => ch.Title == "Cargas e reações");
    }

    // Pano sem barra nenhuma no plano (no prédio de teste, duas águas da cobertura a 1 m das vigas): a carga some do cálculo,
    // as reações ainda batem com o que entrou, e só a carga lançada contra a que chegou às barras mostra a perda.
    [Fact]
    public void Panel_without_members_is_reported_and_its_load_counts_as_lost()
    {
        var m = Roof(0);
        m.SetLoadPanel(new LoadPanel(2, [new Vector3(0, 0, 1), new Vector3(6, 0, 1), new Vector3(6, 4, 1), new Vector3(0, 4, 1)]));
        m.LoadCases.Single(c => c.Name == "Q").Add(new PanelLoad(2, -0.5));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var c = Assert.Single(PanelShares.Cases(m, set, PanelShares.Of(m)), x => x.Case == "Q");
        Assert.Equal(24, c.Panels, 6);
        Assert.Equal(12, c.ToMembers, 6);
        Assert.True(c.PanelsLost);
        Assert.False(c.Unbalanced);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        Assert.Contains(doc.Outside, l => l.StartsWith("Pano 2: nenhuma barra recebe", StringComparison.Ordinal));
        Assert.Contains(doc.Outside, l => l.StartsWith("Caso \"Q\": 12 kN da carga dos panos (24 kN)", StringComparison.Ordinal));
    }

    // Pano sem barra no plano de uma laje: o cálculo passa a carga à laje (AnalysisModel.PanelsOnPlates), não é perda. Antes, os
    // panos 90 e 91 da cobertura do prédio de 8 pavimentos saíam como carga perdida (alarme falso achado pela thread dos bugs).
    [Fact]
    public void Panel_over_a_slab_without_members_goes_to_the_slab()
    {
        var m = Roof(0);
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7) { Kind = MaterialKind.CastInPlaceConcrete };
        Vector3[] top = [new Vector3(0, 0, 1), new Vector3(6, 0, 1), new Vector3(6, 4, 1), new Vector3(0, 4, 1)];
        m.SetPlate(new Plate(1, top, 0.1, concrete, 1) { Kind = PlateKind.Slab });
        m.SetLoadPanel(new LoadPanel(2, top));
        m.LoadCases.Single(c => c.Name == "Q").Add(new PanelLoad(2, -0.5));
        var share = Assert.Single(PanelShares.Of(m), s => s.Panel == 2);
        Assert.True(share.OnPlates);
        Assert.Equal(0, share.Unassigned);
        Assert.Empty(share.Unloaded);
    }

    [Fact]
    public void Memorial_shows_the_vertical_load_of_each_storey_per_square_metre()
    {
        // Dois pavimentos de 6 × 4 m, lajes de 10 cm (25 kN/m³) e, só no de cima, 1,5 kN/m² de uso em dobro num arranjo que não soma.
        // À mão: laje 2,5·24 = 60 kN; pilares 4·25·0,04·3 = 12 kN por andar; vigas (0,15 × 0,40) 20·25·0,06 = 30 kN, menos a
        // laje dentro das vigas de borda, 20·0,075·0,10·25 = 3,75 kN: 98,25 kN, 4,09 kN/m².
        // Uso: 1,5·24 = 36 kN em cima. A viga baldrame de 6 m entre apoios (9 kN) vai direto a eles: linha da base.
        var m = new StructuralModel();
        var c = new Material("C25", 2.4e7, 25, 1.0e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        static Section Rectangle(double b, double h) => new("r", b * h, b * h * h * h / 12, h * b * b * b / 12, b * b * b * h / 4) { Bounds = new SectionBounds(-b / 2, b / 2, -h / 2, h / 2) };
        var corners = new[] { (0.0, 0.0), (6.0, 0.0), (6.0, 4.0), (0.0, 4.0) };
        var id = 1;
        for (var k = 0; k < 3; k++)
            foreach (var (x, y) in corners)
                m.AddNode(id++, x, y, 3 * k);
        for (var i = 1; i <= 4; i++)
            m.AddSupport(Support.Fixed(m.GetNode(i)));
        id = 1;
        for (var k = 1; k <= 2; k++)
        {
            for (var i = 1; i <= 4; i++)
                m.AddMember(new Member(id++, m.GetNode(4 * (k - 1) + i), m.GetNode(4 * k + i), Rectangle(0.2, 0.2), c));
            for (var i = 0; i < 4; i++)
                m.AddMember(new Member(id++, m.GetNode(4 * k + i + 1), m.GetNode(4 * k + (i + 1) % 4 + 1), Rectangle(0.15, 0.4), c));
            m.SetPlate(new Plate(k, [.. corners.Select(p => new Vector3(p.Item1, p.Item2, 3 * k))], 0.10, c, 1.0));
        }

        m.AddMember(new Member(id, m.GetNode(1), m.GetNode(2), Rectangle(0.15, 0.4), c));
        var g = new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        var half = new LoadCase("Q arranjo") { Nature = LoadNature.Variable };
        q.Add(new PlatePressure(2, -1.5));
        half.Add(new PlatePressure(2, -1.5));
        foreach (var l in new[] { g, q, half })
            m.AddLoadCase(l);
        m.AddLoadGroup(LoadGroup.ArrangementPrefix + "Q", LoadGroupRelation.Alternative, q, half);
        var document = ModelBridge.FromModel(m);
        var core = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var table = ProjectMemorial.LoadsPerStorey(core, set, PanelShares.Of(core))!;
        Assert.Equal(["6", "24,0", "98,3", "36,0", "4,1", "1,5", "5,6"], table.Rows[0]);
        Assert.Equal(["3", "24,0", "98,3", "0,0", "4,1", "0,0", "4,1"], table.Rows[1]);
        Assert.Equal(["base", "—", "9,0", "0,0", "—", "—", "—"], table.Rows[2]);
        Assert.Equal(["total", "48,0", "205,5", "36,0", "4,3", "0,8", "5,0"], table.Rows[3]);

        // Um pano de telhado sobre as vigas do último andar: a média por m² de laje deixa de ter sentido ali e no total.
        core.SetLoadPanel(new LoadPanel(1, [.. corners.Select(p => new Vector3(p.Item1, p.Item2, 6))]));
        table = ProjectMemorial.LoadsPerStorey(core, set, [new PanelShare(1, null, 24, new Dictionary<int, double> { [5] = 24 }, 0, [])])!;
        Assert.Equal(["6", "24,0", "98,3", "36,0", "—", "—", "—"], table.Rows[0]);
        Assert.Equal("4,1", table.Rows[1][6]);
        Assert.Equal("—", table.Rows[3][6]);
    }
}
