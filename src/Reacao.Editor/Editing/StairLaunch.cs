using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Forma da escada lançada por cliques.</summary>
public enum StairShape
{
    Straight,
    L,
    U,
}

/// <summary>Para onde vai a sobra do vão quando o piso desejado não o enche.</summary>
public enum StairLeftover
{
    /// <summary>Patamar na chegada (na escada em L ou U, nas duas pontas de piso).</summary>
    Above,

    /// <summary>Patamar na saída (na escada em L ou U, nas duas pontas de piso).</summary>
    Below,

    /// <summary>Sem patamar: o piso do degrau estica.</summary>
    Tread,
}

/// <summary>Medidas da escada lançada por cliques (m, kN/m², MPa).</summary>
/// <param name="Rise">Desnível quando os cliques estão na mesma cota; 0 usa o próximo nível.</param>
/// <param name="Riser">Espelho desejado: o número de espelhos é o inteiro mais próximo.</param>
/// <param name="Tread">Piso desejado.</param>
/// <param name="Thickness">Espessura da laje do lance; 0 usa a menor, de 10 a 30 cm, com que todos os lances atendem.</param>
/// <param name="Landing">Comprimento do patamar do meio da escada em U; no L ele é quadrado, com a largura.</param>
public sealed record StairLaunchSpec(StairShape Shape, double Width, double Rise, double Riser, double Tread, double Landing, StairLeftover Leftover,
    bool OnGround, double Thickness, double Finish, double Live, double Fck, double BarDiameter);

/// <summary>
/// Escada por cliques na planta ou no 3D (reta, em L ou em U): dos pontos aos lances (<see cref="StairRun"/>), no esquadro das
/// vigas, com os espelhos repartidos entre os lances e a viga do patamar quando ela falta.
/// </summary>
public static class StairLaunch
{
    /// <summary>Sobra menor que isto não vira patamar: o piso absorve.</summary>
    private const double MinLanding = 0.3;

    /// <summary>
    /// Lances pelos pontos: <paramref name="a"/> é o meio da largura na saída, <paramref name="b"/> na chegada (reta) ou no fim do
    /// patamar (L e U), e <paramref name="c"/> na chegada do segundo lance. Pontos dados de cima para baixo são invertidos.
    /// </summary>
    public static (IReadOnlyList<StairRun> Runs, string? Error) Runs(ModelDocument d, Vec3 a, Vec3 b, Vec3? c, StairLaunchSpec s)
    {
        if (!(s.Width > 0 && s.Riser > 0 && s.Tread > 0))
            return ([], "A largura, o espelho e o piso precisam ser maiores que zero.");
        var last = c ?? b;
        if (last.Z < a.Z - 0.05)
            (a, last) = (last, a);
        if (c is null)
            b = last;
        double top;
        if (last.Z > a.Z + 0.05)
            top = last.Z;
        else if (s.Rise > 0)
            top = a.Z + s.Rise;
        else if (NextFloor(d, a.Z) is { } floor)
            top = floor;
        else
            return ([], "Não há nível acima deste ponto. Informe quanto a escada sobe.");

        var u = Square(d, a, b with { Z = c is null ? top : b.Z });
        var v = new Vec3(-u.Y, u.X, 0);
        var length = Vec3.Dot(b - a, u);
        if (length < 0.05)
            return ([], "Os dois primeiros pontos estão um sobre o outro em planta.");
        var risers = Math.Max((int)Math.Round((top - a.Z) / s.Riser), 2);
        var id = StairEdits.NextId(d);
        StairRun Run(int number, Vec3 from, Vec3 to, int n, double below, double above) =>
            new(number, Point(from), Point(to), s.Width, n, s.Thickness > 0 ? s.Thickness : 0.10)
            {
                StartLanding = below, EndLanding = above, Finish = s.Finish, Live = s.Live, Fck = s.Fck, BarDiameter = s.BarDiameter, OnGround = s.OnGround && number == id,
            };

        List<StairRun> runs;
        if (c is null)
        {
            var extra = Extra(length, risers);
            runs = [Run(id, a, (a + u * length) with { Z = top }, risers, s.Leftover == StairLeftover.Below ? extra : 0, s.Leftover == StairLeftover.Below ? 0 : extra)];
        }
        else
        {
            var corner = a + u * length;
            var side = Vec3.Dot(last - corner, v);
            var (toward, landing) = (v * (side < 0 ? -1 : 1), s.Shape == StairShape.L ? s.Width : s.Landing);
            // U: o segundo lance volta ao lado do primeiro. L: sai do canto na perpendicular, com o patamar quadrado nos dois.
            var (foot, along) = s.Shape == StairShape.L
                ? (corner - u * (s.Width / 2) - toward * (s.Width / 2), toward)
                : (corner + toward * Math.Max(Math.Abs(side), s.Width), u * -1);
            var second = Vec3.Dot(last - foot, along);
            var (first, back) = (length - landing, second - landing);
            if (risers < 4 || first < 0.05 || back < 0.05)
                return ([], $"Os lances não cabem com o patamar de {landing:0.##} m: os pontos estão perto demais.");
            var split = Enumerable.Range(2, risers - 3)
                .MinBy(n => (Math.Round(Math.Max(Off(first, n), Off(back, risers - n)), 6), Math.Abs(2 * n - risers)));
            var middle = a.Z + (top - a.Z) * split / risers;
            runs =
            [
                Run(id, a, corner with { Z = middle }, split, Extra(first, split), landing),
                Run(id + 1, foot with { Z = middle }, (foot + along * second) with { Z = top }, risers - split, landing, Extra(back, risers - split)),
            ];
        }

        if (runs.SelectMany(r => r.Validate()).FirstOrDefault() is { } error)
            return ([], error);
        for (var h = 11; s.Thickness <= 0 && h <= 30 && !runs.All(r => StairChecks.Check(r).Ok); h++)
            runs = runs.ConvertAll(r => r with { Thickness = h / 100.0 });
        return (runs, null);

        // Sobra do trecho depois dos pisos desejados, quando ela vira patamar.
        double Extra(double run, int n) => s.Leftover != StairLeftover.Tread && run - (n - 1) * s.Tread >= MinLanding ? run - (n - 1) * s.Tread : 0;
        double Off(double run, int n) => Math.Abs((run - Extra(run, n)) / (n - 1) - s.Tread);
    }

    /// <summary>Lança os lances de uma vez (um passo do desfazer), com a viga do patamar do meio quando <paramref name="landingBeams"/> pede e ela falta.</summary>
    public static EditCommand Set(IReadOnlyList<StairRun> runs, string deadCase, string liveCase, bool landingBeams) => new("edit.setStair", d =>
    {
        if (landingBeams && runs.Count > 1)
            d = LandingBeam(LandingBeam(d, runs[0], true), runs[1], false);
        return runs.Aggregate(d, (doc, r) => StairEdits.Set(r, deadCase, liveCase).Apply(doc));
    }, runs.Count > 0 ? runs[0].Id : 0);

    /// <summary>Viga na cota da ponta da escada, de pilar a pilar, quando nada a apoia e há um pilar de cada lado; senão, o modelo como está.</summary>
    private static ModelDocument LandingBeam(ModelDocument d, StairRun stair, bool end)
    {
        if (LineSupports.Of(d.Members.Values, d.Plates.Values, stair, end).Count > 0)
            return d;
        var (a, b) = stair.SupportLine(end);
        var u = new Vec3(b.X - a.X, b.Y - a.Y, 0) * (1 / stair.Width);
        var columns = d.Members.Values.Where(m => double.Hypot(m.End.X - m.Start.X, m.End.Y - m.Start.Y) < 0.02
                && Math.Min(m.Start.Z, m.End.Z) < a.Z - 0.05 && Math.Max(m.Start.Z, m.End.Z) > a.Z + 0.05)
            .Select(m => (At: new Vec3(m.Start.X, m.Start.Y, a.Z), By: new Vec3(m.Start.X - a.X, m.Start.Y - a.Y, 0)))
            .Where(c => Math.Abs(u.X * c.By.Y - u.Y * c.By.X) <= 0.35)
            .Select(c => (c.At, S: Vec3.Dot(c.By, u))).OrderBy(c => c.S).ToList();
        var left = columns.Where(c => c.S <= MinLanding).ToList();
        var right = columns.Where(c => c.S >= stair.Width - MinLanding).ToList();
        if (left.Count == 0 || right.Count == 0 || right[0].S - left[^1].S < 0.05)
            return d;
        var like = d.Members.Values.Where(m => LineSupports.IsHorizontal(m) && m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)
            .GroupBy(m => (m.Section.Name, m.Material.Name)).OrderByDescending(g => g.Count()).FirstOrDefault()?.First();
        if (like is null)
            return d;
        var with = DrawEdits.AddMember(left[^1].At, right[0].At, like.Section, like.Material, role: MemberRole.Beam, nodeAtCrossings: true).Apply(d);
        return LineSupports.Of(with.Members.Values, with.Plates.Values, stair, end).Count > 0 ? with : d;
    }

    /// <summary>Piso seguinte: o nível (ou, sem níveis, a cota de viga ou laje) pelo menos 2 m acima; sem ele, o primeiro acima.</summary>
    public static double? NextFloor(ModelDocument d, double z)
    {
        var above = (d.Levels.Count > 0 ? d.Levels.Select(l => l.Elevation) : DrawEdits.Stories(d).Select(s => s.Elevation)).Where(e => e > z + 0.05).Order().ToList();
        return above.Count == 0 ? null : above.FirstOrDefault(e => e >= z + 2, above[0]);
    }

    /// <summary>Direção do lance em planta: na perpendicular da viga sob uma das pontas, se houver; senão, a dos pontos.</summary>
    private static Vec3 Square(ModelDocument d, Vec3 a, Vec3 b)
    {
        var free = new Vec3(b.X - a.X, b.Y - a.Y, 0);
        if (free.Length < 1e-9)
            return Vec3.UnitX;
        foreach (var p in new[] { a, b })
        {
            foreach (var m in d.Members.Values.Where(m => LineSupports.IsHorizontal(m) && Math.Abs(m.Start.Z - p.Z) <= LineSupports.LevelGap))
            {
                var along = new Vec3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, 0).Normalized();
                var to = new Vec3(p.X - m.Start.X, p.Y - m.Start.Y, 0);
                var s = Vec3.Dot(to, along);
                if (s < -0.05 || s > m.Length + 0.05 || Math.Abs(along.X * to.Y - along.Y * to.X) > 0.15)
                    continue;
                var square = new Vec3(-along.Y, along.X, 0);
                var dot = Vec3.Dot(free, square);
                if (Math.Abs(dot) > 0.7 * free.Length) // a menos de 45° da perpendicular: é nesta viga que o lance chega
                    return square * Math.Sign(dot);
            }
        }

        return free.Normalized();
    }

    private static Vector3 Point(Vec3 p) => new(Math.Round(p.X, 9), Math.Round(p.Y, 9), Math.Round(p.Z, 9));
}
