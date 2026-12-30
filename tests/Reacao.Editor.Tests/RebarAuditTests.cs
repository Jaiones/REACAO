using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Conferência por fora das barras que saem para o memorial e para o Revit (<see cref="RebarAudit"/>) em prédios gerados aqui:
/// o aço em cada seção cobre os esforços, a barra fica dentro do concreto e com o cobrimento.
/// </summary>
public sealed class RebarAuditTests(ITestOutputHelper output)
{
    /// <summary>
    /// O que o detalhamento ainda não resolve, por tipo de achado, com o maior pedido/existente aceito. Quem corrigir baixa ou tira a linha.
    /// </summary>
    private static readonly Dictionary<string, double> Known = new()
    {
        // A primeira barra da laje tem o eixo, e não a face, a um cobrimento da borda.
        ["cobrimento menor"] = 1.35,
    };

    /// <summary>
    /// Prédio de pilares, vigas 15 × 40 e lajes de 12 cm, com o vento em X e em Y como forças nos nós; pilar de 20 × 40 no
    /// primeiro lance e 20 × 30 nos outros, sacada de 1,5 m em cada piso (com 1,8 m, os 12 cm não bastam com o γn do balanço), menos na cobertura, e sapatas armadas.
    /// </summary>
    private static StructuralModel Building(double[] spansX, double[] spansY, int storeys)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        static double[] Lines(double[] spans) => [0, .. spans.Select((_, i) => spans.Take(i + 1).Sum())];
        var (xs, ys) = (Lines(spansX), Lines(spansY));
        int Node(int i, int j, int k) => k * 100 + j * 10 + i + 1;
        var (member, plate) = (1, 1);
        for (var k = 0; k <= storeys; k++)
            for (var j = 0; j < ys.Length; j++)
                for (var i = 0; i < xs.Length; i++)
                    m.AddNode(Node(i, j, k), xs[i], ys[j], 3.0 * k);
        void Add(int a, int b, Section section, MemberRole role) =>
            m.AddMember(new Member(member++, m.GetNode(a), m.GetNode(b), section, c30) { Design = new MemberDesign { Role = role } });
        var (g, q, wx, wy) = (new LoadCase("G"), new LoadCase("Q"), new LoadCase("VX"), new LoadCase("VY"));
        for (var k = 1; k <= storeys; k++)
        {
            for (var j = 0; j < ys.Length; j++)
            {
                for (var i = 0; i < xs.Length; i++)
                {
                    Add(Node(i, j, k - 1), Node(i, j, k), new RectangleSection(0.20, k == 1 ? 0.40 : 0.30).ToCoreSection(), MemberRole.Column);
                    wx.Add(new NodalLoad(m.GetNode(Node(i, j, k)), Fx: 4));
                    wy.Add(new NodalLoad(m.GetNode(Node(i, j, k)), Fy: 4));
                }
            }

            var beam = new RectangleSection(0.15, 0.40).ToCoreSection();
            for (var j = 0; j < ys.Length; j++)
                for (var i = 1; i < xs.Length; i++)
                    Add(Node(i - 1, j, k), Node(i, j, k), beam, MemberRole.Beam);
            for (var i = 0; i < xs.Length; i++)
                for (var j = 1; j < ys.Length; j++)
                    Add(Node(i, j - 1, k), Node(i, j, k), beam, MemberRole.Beam);

            void Slab(double x0, double x1, double y0, double y1)
            {
                Vector3 P(double x, double y) => new(x, y, 3.0 * k);
                m.SetPlate(new Plate(plate, [P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1)], 0.12, c30, 0.4) { Name = $"L{plate}", LocalAxisX = new Vector3(1, 0, 0) });
                g.Add(new PlatePressure(plate, -4.5));
                q.Add(new PlatePressure(plate++, -2.5));
            }

            for (var j = 1; j < ys.Length; j++)
                for (var i = 1; i < xs.Length; i++)
                    Slab(xs[i - 1], xs[i], ys[j - 1], ys[j]);
            if (k < storeys)
                Slab(xs[^1], xs[^1] + 1.5, ys[0], ys[1]); // a sacada tem número maior que o da vizinha
        }

        foreach (var c in new[] { g, q, wx, wy })
            m.AddLoadCase(c);
        m.AddCombination("ELU Q", (g, 1.4), (q, 1.4));
        foreach (var (name, w) in new[] { ("X", wx), ("Y", wy) })
            foreach (var s in new[] { 1, -1 })
                m.AddCombination($"ELU V{name}{(s > 0 ? "+" : "-")}", (g, 1.4), (q, 0.98), (w, 1.4 * s));
        var f = 1;
        for (var j = 0; j < ys.Length; j++)
        {
            for (var i = 0; i < xs.Length; i++)
            {
                m.AddSupport(Support.Fixed(m.GetNode(Node(i, j, 0))));
                m.Foundations = [.. m.Foundations, new Foundation(f++, FoundationKind.Footing, [new FoundationColumn(Node(i, j, 0), 0.20, 0.40)], 1.8, 2.0, 0.50, 0.04, 25_000)
                    { SoilPressure = 300, Bars = [new("a", 0.010, 14), new("b", 0.010, 13)] }];
            }
        }

        return m;
    }

    private static (StructuralModel Model, ResultSet Set) Run(StructuralModel m)
    {
        var document = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        return (ModelBridge.ToModel(document), set);
    }

    [Theory]
    [InlineData(new[] { 5.0 }, new[] { 4.0 }, 2)]
    [InlineData(new[] { 4.5, 3.5 }, new[] { 4.0, 5.0 }, 3)]
    public void Bars_that_leave_the_program_carry_the_forces(double[] spansX, double[] spansY, int storeys)
    {
        var (model, set) = Run(Building(spansX, spansY, storeys));
        var found = RebarAudit.Check(model, set);
        foreach (var f in found)
            output.WriteLine($"{f.Kind}: {f.Element} {f.Where}: pede {f.Required:0.00}, tem {f.Provided:0.00}");
        Assert.All(found, f => Assert.True(Known.TryGetValue(f.Kind, out var limit) && f.Required / Math.Max(f.Provided, 1e-9) <= limit,
            $"{f.Kind}: {f.Element} {f.Where}: pede {f.Required:0.00}, tem {f.Provided:0.00}"));
    }

    [Fact]
    public void Steel_taken_out_of_each_kind_of_element_is_noticed()
    {
        // As mesmas peças com 2 φ6,3 nas vigas 7 e 8 (as laterais de torção, ancoradas, também contam na flexão), 4 φ10 e estribo a cada 30 cm no pilar 1, estribo ralo na viga 6 e 4 φ6,3 na sapata 1.
        var m = Building([5.0], [4.0], 2);
        m.Reinforcements = [.. new[] { 7, 8 }.Select(i => new MemberReinforcement(i) { Bottom = new(2, 0.0063), Top = new(2, 0.0063) }), new(6) { Bottom = new(3, 0.016), Top = new(3, 0.016), Stirrups = new(0.005, 0.40) },
            new(1) { Longitudinal = new(4, 0.010), Stirrups = new(0.005, 0.30) }];
        m.Foundations = [.. m.Foundations.Select(f => f.Id == 1 ? f with { Bars = [new("a", 0.0063, 4), new("b", 0.010, 13)] } : f)];
        var (model, set) = Run(m);
        var found = RebarAudit.Check(model, set).Select(f => (f.Kind, f.Element)).ToHashSet();
        Assert.Contains(("viga, momento positivo", "viga 8"), found);
        Assert.Contains(("viga, barras com torção", "viga 7"), found);
        Assert.Contains(("viga, estribos", "viga 6"), found);
        Assert.Contains(("pilar, passo dos estribos", "pilar 1"), found);
        Assert.Contains(("sapata, direção a", "fundação 1"), found);
        Assert.DoesNotContain(("sapata, direção b", "fundação 1"), found);

        // Com 2 φ6,3 em cima em todas as vigas, a 5 fica sem o negativo (na 8, as laterais ancoradas da torção o cobrem).
        var alone = Building([5.0], [4.0], 2);
        alone.Reinforcements = [.. alone.Members.Where(x => x.Design?.Role == MemberRole.Beam).Select(x => new MemberReinforcement(x.Id) { Top = new(2, 0.0063) })];
        var (second, results) = Run(alone);
        Assert.Contains(RebarAudit.Check(second, results), f => f is { Kind: "viga, momento negativo", Element: "viga 5" });
    }

    /// <summary>
    /// Viga 20 × 50 biengastada de 4 m com 36 kN·m de torque no meio: T = 18 kN·m em cada metade. Com as barras do programa a
    /// medida nada acusa; com 2 φ6,3 em cada face e φ5 c/20 gravados, faltam estribos (17.5.1.5); as laterais, que o programa põe, cobrem as barras (17.5.1.6).
    /// </summary>
    [Fact]
    public void Missing_torsion_steel_is_noticed()
    {
        StructuralModel Twisted()
        {
            var m = new StructuralModel();
            var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
            for (var i = 0; i < 3; i++)
                m.AddNode(i + 1, 2 * i, 0, 0);
            for (var i = 1; i < 3; i++)
                m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), new RectangleSection(0.20, 0.50).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddSupport(Support.Fixed(m.GetNode(1)));
            m.AddSupport(Support.Fixed(m.GetNode(3)));
            var g = new LoadCase("G");
            g.Add(new NodalLoad(m.GetNode(2), Fz: -10, Mx: 36));
            m.AddLoadCase(g);
            m.AddCombination("ELU", (g, 1.0));
            return m;
        }

        List<string> Torsion(StructuralModel m)
        {
            var (model, set) = Run(m);
            var found = RebarAudit.Check(model, set).Where(f => f.Kind.EndsWith("torção", StringComparison.Ordinal)).ToList();
            foreach (var f in found)
                output.WriteLine($"{f.Kind}: {f.Element} {f.Where}: pede {f.Required:0.00}, tem {f.Provided:0.00}");
            return [.. found.Select(f => f.Kind).Distinct().Order()];
        }

        Assert.Empty(Torsion(Twisted()));
        var poor = Twisted();
        poor.Reinforcements = [.. new[] { 1, 2 }.Select(i => new MemberReinforcement(i) { Bottom = new(2, 0.0063), Top = new(2, 0.0063), Stirrups = new(0.005, 0.20) })];
        Assert.Equal(["viga, estribos com torção"], Torsion(poor));
    }

    [Fact]
    public void Section_moment_matches_the_hand_calculation()
    {
        // 20 × 45 (d), 10 cm², C25, CA-50: x = 434,78 / (0,8·0,20·0,85·17857) = 0,1790 m e M = 434,78·(0,45 − 0,4·0,1790) = 164,5 kN·m
        // (NBR 6118:2023, 14.6.4 e 17.2.2).
        Assert.Equal(164.5, RebarAudit.Moment(0.20, 0.45, 10e-4, 0, 0.05, 25), 1);
    }
}
