using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Escada por cliques (reta, L e U), mover, copiar e o símbolo da planta. Contas à mão.</summary>
public sealed class StairLaunchGeometryTests
{
    private static readonly StairLaunchSpec Spec = new(StairShape.Straight, 1.2, 0, 0.175, 0.28, 1.2, StairLeftover.Above, false, 0.12, 1, 3, 25, 0.010);

    /// <summary>
    /// Caixa de escada de 2,6 × 5 m, com pilares 20 × 20 nos cantos de z = 0 a 5,6, vigas em x em y = 0 nas cotas 0, 2,8 e 5,6
    /// e o nível de cima em 2,8.
    /// </summary>
    private static ModelDocument Box()
    {
        var d = ModelDocument.Empty();
        void Add(double x1, double y1, double z1, double x2, double y2, double z2, string section, string role) =>
            d = new AddMemberOp(x1, y1, z1, x2, y2, z2, section, "C25", Funcao: role).ToEdit(d).Apply(d);
        foreach (var x in new[] { 0, 2.6 })
            foreach (var y in new[] { 0, 5.0 })
                foreach (var z in new[] { 0, 2.8 })
                    Add(x, y, z, x, y, z + 2.8, "Ret 20x20", "pilar");
        foreach (var z in new[] { 0, 2.8, 5.6 })
            Add(0, 0, z, 2.6, 0, z, "Ret 20x40", "viga");
        return d;
    }

    [Fact]
    public void Straight_run_squares_to_the_beam_and_the_leftover_becomes_a_landing()
    {
        // 2,8 / 0,175 = 16 espelhos, 15 pisos de 28 cm = 4,2 m; o vão de 4,9 m deixa 0,7 m de patamar.
        var (runs, error) = StairLaunch.Runs(Box(), new(1, 0, 0), new(1.05, 4.9, 0), null, Spec);
        Assert.Null(error);
        var s = Assert.Single(runs);
        Assert.Equal((16, 0.28, 0.7, 0.0), (s.Risers, Math.Round(s.Tread, 9), Math.Round(s.EndLanding, 9), s.StartLanding));
        Assert.Equal((1.0, 4.9, 2.8), (s.End.X, s.End.Y, s.End.Z)); // no esquadro da viga, até o piso de cima

        Assert.Equal(0.7, StairLaunch.Runs(Box(), new(1, 0, 0), new(1, 4.9, 0), null, Spec with { Leftover = StairLeftover.Below }).Runs[0].StartLanding, 9);
        Assert.Equal(4.9 / 15, StairLaunch.Runs(Box(), new(1, 0, 0), new(1, 4.9, 0), null, Spec with { Leftover = StairLeftover.Tread }).Runs[0].Tread, 9);
        // Espessura 0: a menor que atende (um centímetro a menos não passa).
        var auto = StairLaunch.Runs(Box(), new(1, 0, 0), new(1, 4.9, 0), null, Spec with { Thickness = 0 }).Runs[0];
        Assert.True(StairChecks.Check(auto).Ok);
        Assert.InRange(auto.Thickness, 0.12, 0.25);
        Assert.False(StairChecks.Check(auto with { Thickness = auto.Thickness - 0.01 }).Ok);
        // Clicada de cima para baixo no 3D, a escada sai igual.
        Assert.Equal(0, StairLaunch.Runs(Box(), new(1, 4.9, 2.8), new(1, 0, 0), null, Spec).Runs[0].Start.Z);
        Assert.NotNull(StairLaunch.Runs(Box(), new(1, 0, 5.6), new(1, 4.9, 5.6), null, Spec).Error); // sem piso acima
        Assert.NotNull(StairLaunch.Runs(Box(), new(1, 0, 0), new(1, 0, 0), null, Spec).Error);
    }

    [Fact]
    public void U_stair_splits_the_risers_and_creates_the_landing_beam_in_one_undo_step()
    {
        var d = Box();
        var (runs, error) = StairLaunch.Runs(d, new(0.7, 0, 0), new(0.7, 5, 0), new(1.9, 0, 0), Spec with { Shape = StairShape.U });
        Assert.Null(error);
        Assert.Equal(2, runs.Count);
        // Lances iguais: 8 espelhos cada, chegada do primeiro em 1,4 m; o segundo volta 1,2 m ao lado.
        Assert.All(runs, r => Assert.Equal((8, 0.28), (r.Risers, Math.Round(r.Tread, 9))));
        Assert.Equal((0.7, 5.0, 1.4), (runs[0].End.X, runs[0].End.Y, runs[0].End.Z));
        Assert.Equal((1.9, 5.0, 1.4), (runs[1].Start.X, runs[1].Start.Y, runs[1].Start.Z));
        Assert.Equal((1.9, 0.0, 2.8), (runs[1].End.X, runs[1].End.Y, runs[1].End.Z));
        // 5 − 1,2 − 7 × 0,28 = 1,84 m de sobra: na saída do primeiro e na chegada do segundo.
        Assert.Equal((1.84, 1.2), (Math.Round(runs[0].StartLanding, 9), runs[0].EndLanding));
        Assert.Equal((1.2, 1.84), (runs[1].StartLanding, Math.Round(runs[1].EndLanding, 9)));

        var history = new DocumentHistory(d);
        history.Execute(StairLaunch.Set(runs, StairEdits.DeadCase, StairEdits.LiveCase, landingBeams: true));
        var made = history.Current;
        var beam = Assert.Single(made.Members.Values, m => m.Start.Z == m.End.Z && Math.Abs(m.Start.Z - 1.4) < 1e-6);
        Assert.Equal("Ret 20x40", beam.Section.Name.Replace('×', 'x'));
        Assert.All(made.Stairs.SelectMany(s => StairEdits.Ends(made, s)), e => Assert.Equal(0, e.Missing));
        Assert.Equal(4, made.LoadCases.Sum(c => c.Loads.Count(l => l is StairLoad)));
        history.Undo();
        Assert.Equal(d.Members.Count, history.Current.Members.Count);
        Assert.Empty(history.Current.Stairs);
    }

    [Fact]
    public void L_stair_turns_at_a_square_landing()
    {
        // Canto em (0, 4): o segundo lance sai para +x, com o patamar de 1,2 × 1,2 m nos dois lances.
        var (runs, error) = StairLaunch.Runs(ModelDocument.Empty(), new(0, 0, 0), new(0, 4, 0), new(3, 3.4, 0), Spec with { Shape = StairShape.L, Rise = 2.8 });
        Assert.Null(error);
        Assert.Equal((0.0, 4.0), (runs[0].End.X, runs[0].End.Y));
        Assert.Equal((-0.6, 3.4), (Math.Round(runs[1].Start.X, 9), Math.Round(runs[1].Start.Y, 9)));
        Assert.Equal((3.0, 3.4, 2.8), (runs[1].End.X, Math.Round(runs[1].End.Y, 9), runs[1].End.Z));
        Assert.Equal(16, runs.Sum(r => r.Risers));
        Assert.Equal(runs[0].Riser, runs[1].Riser, 9);
        Assert.NotNull(StairLaunch.Runs(ModelDocument.Empty(), new(0, 0, 0), new(0, 1, 0), new(3, 0, 0), Spec with { Shape = StairShape.L, Rise = 2.8 }).Error);
    }

    [Fact]
    public void Moving_copying_and_deleting_take_the_load_along()
    {
        var d = StairEdits.Set(StairLaunch.Runs(Box(), new(1, 0, 0), new(1, 4.9, 0), null, Spec with { OnGround = true }).Runs[0], "Escadas", "Uso").Apply(Box());
        var pick = SelectionSet.Of(stairs: [1]);
        var moved = DrawEdits.Move(pick, new Vec3(0.5, 0, 0)).Apply(d);
        Assert.Equal(1.5, Assert.Single(moved.Stairs).End.X);

        var up = DrawEdits.Copy(pick, new Vec3(0, 0, 2.8)).Apply(d);
        Assert.Equal([1, 2], up.Stairs.Select(s => s.Id));
        Assert.Equal((2.8, 5.6, false, 16), (up.Stairs[1].Start.Z, up.Stairs[1].End.Z, up.Stairs[1].OnGround, up.Stairs[1].Risers));
        Assert.All(up.LoadCases.Where(c => c.Name is "Escadas" or "Uso"), c => Assert.Equal([1, 2], c.Loads.OfType<StairLoad>().Select(l => l.Stair)));

        // Pavimento de 2,8 m copiado para um de 3,5 m: 20 espelhos de 17,5 cm.
        var stretched = DrawEdits.CopyStory(new Story("1", 2.8, 0), [new Story("2", 6.3, 2.8)], false).Apply(d);
        Assert.Equal((20, 0.175), (stretched.Stairs[1].Risers, Math.Round(stretched.Stairs[1].Riser, 9)));

        var gone = ModelEdits.DeleteSelection(pick).Apply(d);
        Assert.Empty(gone.Stairs);
        Assert.All(gone.LoadCases, c => Assert.DoesNotContain(c.Loads, l => l is StairLoad));
    }

    [Fact]
    public void Plan_shows_the_flights_of_the_floor_and_picks_them()
    {
        var d = Box();
        var runs = StairLaunch.Runs(d, new(0.7, 0, 0), new(0.7, 5, 0), new(1.9, 0, 0), Spec with { Shape = StairShape.U }).Runs;
        int[] At(double z, double? next) => StairSymbol.InPlan(runs, z, next).Select(r => r.Id).ToArray();
        Assert.Equal([1, 2], At(0, 2.8));    // saem deste piso até o de cima
        Assert.Equal([2], At(2.8, 5.6));     // chega neste
        Assert.Empty(At(5.6, null));
        // 8 espelhos: a primeira linha no pé do lance e a última na chegada, 7 pisos depois.
        var symbol = StairSymbol.Of(runs[0]);
        Assert.Equal(8, symbol.Lines.Count);
        Assert.Equal(1.96, symbol.Lines[^1].A.Y - symbol.Lines[0].A.Y, 9);
    }
}
