using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Esticar a estrutura como na troca do pé-direito ou do vão do galpão de referência (IBLab, 10 × 20 m): o que foi
/// digitado em metros na barra e o contorno dos panos acompanham. Só geometria, conferida à mão.
/// </summary>
public class StretchFollowTests
{
    private static readonly Section S = new("S", 0.01, 1e-4, 1e-4, 1e-4);
    private static readonly Material Steel = new("Aço", 2e8, 78.5, 8e7) { Kind = MaterialKind.Steel };

    // Pilar de 5,5 m em três trechos (4,88 + 0,12 + 0,5), como no IBLab: K·L e travamento em 5 m.
    private static StructuralModel Column(MemberDesign design, CriterionLink? link = null)
    {
        var m = new StructuralModel();
        double[] z = [0, 4.88, 5, 5.5];
        var nodes = z.Select((h, i) => m.AddNode(i + 1, 0, 0, h)).ToList();
        for (var i = 1; i <= 3; i++)
            m.AddMember(new Member(i, nodes[i - 1], nodes[i], S, Steel) { Design = design, Criterion = link });
        m.SetPiece(new MemberPiece("Pilar 1", [1, 2, 3]));
        return m;
    }

    [Fact]
    public void Typed_buckling_lengths_and_braces_follow_the_column_and_come_back()
    {
        var typed = new MemberDesign
        {
            BucklingY = BucklingAxis.WithLength(5),
            BucklingZ = BucklingAxis.WithFactor(0.8),
            LateralBuckling = new LateralBuckling
            {
                Top = new FlangeBracing { UnbracedLength = 5 },
                Bottom = new FlangeBracing { BracePositions = [2.44, 5] },
            },
        };
        var history = new DocumentHistory(ModelBridge.FromModel(Column(typed)));

        history.Execute(ModelEdits.MoveNodes([2, 3, 4], 0, 0, 2)); // o nó de 5 m vai para 7 m
        foreach (var m in history.Current.Members.Values)
        {
            Assert.Equal(7, m.Design!.BucklingY!.Length!.Value, 9);
            Assert.Equal(0.8, m.Design.BucklingZ!.Factor);
            Assert.Equal(7, m.Design.LateralBuckling!.Top!.UnbracedLength!.Value, 9);
            Assert.Equal([3.44, 7], m.Design.LateralBuckling.Bottom!.BracePositions!.Select(x => Math.Round(x, 9)));
        }

        history.Execute(ModelEdits.MoveNodes([2, 3, 4], 0, 0, -2));
        Assert.Equal(5, history.Current.Members[1].Design!.BucklingY!.Length!.Value, 9);

        // Mover a barra inteira não muda nada; só o beiral (o topo, acima dos 5 m) também não: o trecho de 5 m é o mesmo.
        history.Execute(ModelEdits.MoveNodes([1, 2, 3, 4], 3, 0, 1));
        history.Execute(ModelEdits.MoveNodes([4], 0, 0, 1));
        Assert.Equal(5, history.Current.Members[1].Design!.BucklingY!.Length!.Value, 9);
    }

    [Fact]
    public void Length_inherited_from_the_criterion_becomes_the_members_own()
    {
        var model = Column(new MemberDesign(), new CriterionLink("Pilar"));
        model.SetDesignCriterion(new DesignCriterion("Pilar", MaterialKind.Steel, new MemberDesign { Role = MemberRole.Column, BucklingY = BucklingAxis.WithLength(5) }));
        var d = ModelEdits.MoveNodes([2, 3, 4], 0, 0, 2).Apply(ModelBridge.FromModel(model));
        Assert.Equal(["buckling.y.factor"], d.Members[1].Criterion!.Own);
        Assert.Equal(7, CriterionEdits.Effective(d, d.Members[1]).BucklingY!.Length!.Value, 9);
        Assert.Equal(MemberRole.Column, CriterionEdits.Effective(d, d.Members[1]).Role);
        Assert.Equal(5, d.DesignCriteria[0].Design.BucklingY!.Length);
    }

    /// <summary>O fechamento que começa à meia altura do pilar (sem nó ali) ficava no vão antigo e perdia carga de vento.</summary>
    [Fact]
    public void Panel_corner_on_a_member_follows_that_point()
    {
        var m = new StructuralModel();
        var (a, b, c, e) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 5), m.AddNode(3, 10, 0, 0), m.AddNode(4, 10, 0, 5));
        m.AddMember(new Member(1, a, b, S, Steel));
        m.AddMember(new Member(2, c, e, S, Steel));
        m.SetLoadPanel(new LoadPanel(1, [new(0, 0, 2.5), new(10, 0, 2.5), new(10, 0, 5), new(0, 0, 5)]));
        var d = ModelEdits.MoveNodes([3, 4], 5, 0, 0).Apply(ModelBridge.FromModel(m));
        Assert.Equal([0, 15, 15, 0], d.LoadPanels[1].Outline.Select(v => v.X));
        d = ModelEdits.MoveNodes([2, 4], 0, 0, 2).Apply(d);
        Assert.Equal([3.5, 3.5, 7, 7], d.LoadPanels[1].Outline.Select(v => v.Z));
    }

    /// <summary>
    /// Sacada em balanço do prédio de referência (Paiva, UFRJ, 2023): só a borda na viga tem nós. Ao subir o nível, a laje
    /// ficava inclinada; ao abrir o vão, a ponta ficava para trás.
    /// </summary>
    [Fact]
    public void Free_corners_of_a_cantilever_slab_follow_the_beam()
    {
        var m = new StructuralModel();
        var (a, b) = (m.AddNode(1, 7.98, 0, 2.85), m.AddNode(2, 7.98, 3, 2.85));
        m.AddMember(new Member(1, a, b, S, Steel));
        m.SetPlate(new Plate(1, [new(7.98, 0, 2.85), new(9.34, 0, 2.85), new(9.34, 3, 2.85), new(7.98, 3, 2.85)], 0.1, SampleModels.Concrete, 0.5));
        var d = ModelEdits.MoveNodes([1, 2], 1.6, 0, 0.57).Apply(ModelBridge.FromModel(m));
        Assert.All(d.Plates[1].Outline, v => Assert.Equal(3.42, v.Z, 9));
        Assert.Equal([9.58, 10.94, 10.94, 9.58], d.Plates[1].Outline.Select(v => Math.Round(v.X, 9)));
        // Só um nó da viga: a ponta mais perto dele vai junto e a sacada continua com 1,36 m.
        d = ModelEdits.MoveNodes([2], 0, 1, 0).Apply(d);
        Assert.Equal([0, 0, 4, 4], d.Plates[1].Outline.Select(v => v.Y));
    }

    /// <summary>Planta em L: o caso "canto" tem a mesma direção e o mesmo Cpi do caso normal e saía velho logo depois de gerado.</summary>
    [Fact]
    public void Fresh_wind_of_an_L_plan_is_not_stale()
    {
        (double X, double Y)[] plan = [(0, 0), (30, 0), (30, 10), (10, 10), (10, 25), (0, 25)];
        var m = new StructuralModel();
        for (var i = 0; i < plan.Length; i++)
        {
            var (p, q) = (plan[i], plan[(i + 1) % plan.Length]);
            m.SetLoadPanel(new LoadPanel(i + 1, [new(p.X, p.Y, 0), new(q.X, q.Y, 0), new(q.X, q.Y, 6), new(p.X, p.Y, 6)]));
        }

        m.SetLoadPanel(new LoadPanel(100, [.. plan.Select(p => new Vector3(p.X, p.Y, 6))]));
        m.Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] };
        var cases = WindCaseGenerator.Generate(m).Cases.Select(c => c.Case).ToList();
        Assert.Contains(cases, c => c.Name.EndsWith("canto", StringComparison.Ordinal));
        cases.ForEach(c => m.AddLoadCase(c));
        Assert.Empty(AnalysisRunner.StaleWindCases(m));
    }
}
