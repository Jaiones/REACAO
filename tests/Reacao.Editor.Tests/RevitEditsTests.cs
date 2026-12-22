using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Atualizar o modelo aberto pelo pacote do Revit (ADR 0180, 10.1c): geometria e perfis vêm, cargas e critérios ficam.
public class RevitEditsTests
{
    private static readonly RevitPoint Up = new(0, 0, 1);
    private static readonly RevitMaterial Steel = new("ASTM A572 Grau 50", RevitMaterialKind.Steel);
    private static readonly bool[] Fixed = [true, true, true, true, true, true];

    private static RevitBar Column(int id, double x, double top = 6) =>
        new(id, RevitBarKind.Column, new(x, 0, 0), new(x, 0, top), new(1, 0, 0), "W 310 x 38,7", Steel.Name);

    private static RevitBar Beam(int id, RevitPoint a, RevitPoint b, string section = "W 310 x 38,7") =>
        new(id, RevitBarKind.Beam, a, b, Up, section, Steel.Name);

    /// <summary>Dois pilares de 6 m com viga a 3 m (o pilar 1 e o 2 são divididos) e viga no topo.</summary>
    private static RevitPackage Frame(params RevitBar[] bars) => new()
    {
        Levels = [new("Térreo", 0), new("Cobertura", 6)],
        Materials = [Steel],
        Bars = bars.Length > 0 ? bars : Bars(5),
        Supports = [new(new(0, 0, 0), Fixed)],
    };

    private static RevitBar[] Bars(double span, double height = 3) =>
        [Column(1, 0), Column(2, span), Beam(3, new(0, 0, height), new(span, 0, height)), Beam(4, new(0, 0, 6), new(span, 0, 6))];

    /// <summary>Modelo lido do Revit com carga em todas as barras, carga nodal e critério próprio na viga 3.</summary>
    private static ModelDocument Loaded()
    {
        var model = RevitExchange.Import(Frame()).Model;
        var load = new LoadCase("Q", includeSelfWeight: false);
        foreach (var m in model.Members)
            load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -10));
        load.Add(new NodalLoad(model.GetMember(4).End, Fz: -50));
        model.AddLoadCase(load);
        return ModelBridge.FromModel(model);
    }

    [Fact]
    public void Same_package_changes_nothing()
    {
        var d = Loaded();
        var u = RevitEdits.Update(d, Frame());
        Assert.Equal((0, 0, 4), (u.Added, u.Changed, u.Unchanged));
        Assert.Empty(u.NotInRevit);
        Assert.Equal(d.Nodes.Keys, u.Document.Nodes.Keys);
        Assert.Equal(d.Members.Keys, u.Document.Members.Keys);
        Assert.False(new DocumentHistory(d).Execute(RevitEdits.Command(u)));
    }

    [Fact]
    public void Moved_column_takes_its_nodes_and_keeps_the_loads()
    {
        var d = Loaded();
        var u = RevitEdits.Update(d, Frame(Bars(7)));

        Assert.Equal((0, 3), (u.Added, u.Changed));
        Assert.Equal(d.Nodes.Keys, u.Document.Nodes.Keys);
        Assert.Equal(d.Members.Keys, u.Document.Members.Keys);
        var column = u.Document.Members[2];
        Assert.Equal((7, 7), (column.Start.X, column.End.X));
        Assert.All(u.Document.Pieces.Single(p => p.Members.Contains(2)).Members, id => Assert.Equal(7, u.Document.Members[id].End.X));
        Assert.Equal(d.LoadCases.Single().Loads.Count, u.Document.LoadCases.Single().Loads.Count);
        AssertSameAsImport(u.Document, Frame(Bars(7)));
    }

    [Fact]
    public void Beam_raised_along_the_columns_moves_the_joints()
    {
        var u = RevitEdits.Update(Loaded(), Frame(Bars(5, height: 4)));
        Assert.Equal(1, u.Changed);
        Assert.Equal(6, u.Document.Nodes.Count);
        AssertSameAsImport(u.Document, Frame(Bars(5, height: 4)));
    }

    [Fact]
    public void New_profile_and_rotation_reach_every_segment()
    {
        var bars = Bars(5);
        bars[0] = bars[0] with { Section = "W 360 x 51,0", Up = new(0, 1, 0) };
        var d = Loaded();
        var u = RevitEdits.Update(d, Frame(bars));

        Assert.Equal(1, u.Changed);
        var segments = u.Document.Pieces.Single(p => p.Members.Contains(1)).Members;
        Assert.Equal(2, segments.Count);
        Assert.All(segments, id => Assert.Equal("W 360 x 51,0", u.Document.Members[id].Section.Profile!.Designation));
        Assert.Equal("W 310 x 38,7", u.Document.Members[2].Section.Profile!.Designation);
        Assert.Equal(d.LoadCases.Single().Loads.Count, u.Document.LoadCases.Single().Loads.Count);
        AssertSameAsImport(u.Document, Frame(bars));
    }

    [Fact]
    public void New_beam_splits_the_columns_and_shares_their_loads()
    {
        var d = Loaded();
        RevitBar[] bars = [.. Bars(5), Beam(30, new(0, 0, 1.5), new(5, 0, 1.5))];
        var u = RevitEdits.Update(d, Frame(bars));

        Assert.Equal((1, 0, 4), (u.Added, u.Changed, u.Unchanged));
        Assert.Contains(30, u.Document.Members.Keys);
        Assert.Equal(3, u.Document.Pieces.Single(p => p.Members.Contains(1)).Members.Count);
        double Total(ModelDocument x) => x.LoadCases.Single().Loads.OfType<MemberUniformLoad>().Sum(l => l.Member.Length * l.Value);
        Assert.Equal(Total(d), Total(u.Document), 9);
        AssertSameAsImport(u.Document, Frame(bars));
    }

    [Fact]
    public void Bar_leaving_a_joint_gets_its_own_node()
    {
        var bars = Bars(5);
        bars[3] = Beam(4, new(0, 0, 6), new(5, 2, 6)); // a viga do topo sai do pilar 2
        var u = RevitEdits.Update(Loaded(), Frame(bars));

        Assert.Equal(1, u.Changed);
        Assert.Equal(7, u.Document.Nodes.Count);
        AssertSameAsImport(u.Document, Frame(bars));
    }

    [Fact]
    public void Bars_missing_in_revit_are_listed_and_kept()
    {
        var d = Loaded();
        var u = RevitEdits.Update(d, Frame(Bars(5)[..3]));
        Assert.Equal([4], u.NotInRevit);
        Assert.Contains(4, u.Document.Members.Keys);
    }

    [Fact]
    public void Number_of_a_segment_is_not_taken_by_a_new_bar()
    {
        var d = Loaded();
        var segment = d.Members.Keys.Max(); // segundo trecho de um pilar
        var u = RevitEdits.Update(d, Frame([.. Bars(5), Beam(segment, new(0, 3, 0), new(5, 3, 0))]));
        Assert.Equal(0, u.Added);
        Assert.Contains(u.Warnings, w => w.Contains($"Barra {segment}", StringComparison.Ordinal));
        Assert.Equal(d.Members.Count, u.Document.Members.Count);
    }

    /// <summary>A atualização leva ao mesmo modelo que importar do zero: o Revit não veria nada a mudar.</summary>
    private static void AssertSameAsImport(ModelDocument d, RevitPackage package)
    {
        var plan = RevitPlan.Compare(package, RevitExchange.Export(ModelBridge.ToModel(d)).Package, package.Bars.Select(b => new RevitSection(b.Section)).ToList());
        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.OnlyInRevit);
        Assert.Equal(package.Bars.Count, plan.Unchanged);
        Assert.Equal(RevitExchange.Import(package).Model.Nodes.Count, d.Nodes.Count);
    }
}
