using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Uma ponta da escada: a reação de serviço por metro de largura (kN/m), quem a recebe e a largura sem apoio (m).</summary>
public sealed record StairEnd(double Dead, double Live, IReadOnlyList<LineSupport> On, double Missing)
{
    /// <summary>"viga 12, laje 3", ou nulo quando nada recebe a carga.</summary>
    public IReadOnlyList<int> Beams => On.Where(s => s.Member is not null).Select(s => s.Member!.Id).Distinct().ToList();

    public IReadOnlyList<int> Slabs => On.Where(s => s.Plate is not null).Select(s => s.Plate!.Id).Distinct().ToList();
}

/// <summary>Medidas de um lance entre duas vigas; o número de espelhos sai do desnível e do espelho desejado.</summary>
/// <param name="Offset">Do início da viga de baixo à borda do lance (m).</param>
/// <param name="Riser">Espelho desejado (m).</param>
public sealed record StairSpec(double Offset, double Width, double Riser, double Thickness, double StartLanding, double EndLanding,
    double Finish, double Live, double Fck, double BarDiameter);

/// <summary>Escadas do modelo (formato 61, ADR 0283): lançar, trocar e apagar, com a carga delas nos casos.</summary>
public static class StairEdits
{
    /// <summary>Caso permanente das escadas, criado quando o usuário não escolhe outro.</summary>
    public const string DeadCase = "Escadas";

    /// <summary>Caso de uso criado quando o modelo não tem nenhum variável.</summary>
    public const string LiveCase = "Uso";

    /// <summary>
    /// Lança (ou troca, pelo número) a escada e põe a carga dela nos dois casos, pelo nome; o que não existe é criado. A carga de
    /// uso deve ir no caso de uso do próprio pavimento: num caso separado, as combinações a tratariam como outra ação.
    /// </summary>
    public static EditCommand Set(StairRun stair, string deadCase, string liveCase) => new("edit.setStair", d =>
    {
        if (stair.Validate() is [var error, ..])
            throw new InvalidOperationException(error);
        d = Ensure(Ensure(d, deadCase, LoadNature.Permanent), liveCase, LoadNature.Variable);
        return d with
        {
            Stairs = d.Stairs.RemoveAll(s => s.Id == stair.Id).Add(stair).Sort((a, b) => a.Id.CompareTo(b.Id)),
            LoadCases = d.LoadCases.Select(c =>
            {
                var loads = Without(c, stair.Id).Loads;
                if (Same(c.Name, deadCase))
                    loads = loads.Add(new StairLoad(stair.Id, 1, 0));
                if (Same(c.Name, liveCase))
                    loads = loads.Add(new StairLoad(stair.Id, 0, 1));
                return c with { Loads = loads };
            }).ToImmutableList(),
        };
    }, stair.Id);

    /// <summary>Muda medidas de escadas já lançadas; as cargas seguem nos mesmos casos.</summary>
    public static EditCommand Change(IReadOnlyCollection<int> ids, Func<StairRun, StairRun> change) => new("edit.setStair", d => d with
    {
        Stairs = d.Stairs.Select(s =>
        {
            if (!ids.Contains(s.Id))
                return s;
            var next = change(s);
            return next.Validate() is [var error, ..] ? throw new InvalidOperationException(error) : next;
        }).ToImmutableList(),
    }, string.Join(", ", ids));

    /// <summary>Caso que recebe a parte permanente (ou a de uso) da escada, ou nulo quando ela não está em nenhum.</summary>
    public static string? CaseOf(ModelDocument d, int id, bool live) =>
        d.LoadCases.FirstOrDefault(c => c.Loads.Any(l => l is StairLoad s && s.Stair == id && (live ? s.Live : s.Dead) != 0))?.Name;

    /// <summary>Apaga a escada e a carga dela em todos os casos.</summary>
    public static EditCommand Remove(int id) => new("edit.removeStair", d => d with
    {
        Stairs = d.Stairs.RemoveAll(s => s.Id == id),
        LoadCases = d.LoadCases.Select(c => Without(c, id)).ToImmutableList(),
    }, id);

    /// <summary>Número da próxima escada.</summary>
    public static int NextId(ModelDocument d) => d.Stairs.Select(s => s.Id).DefaultIfEmpty(0).Max() + 1;

    /// <summary>Casos que podem receber a carga de uso da escada: os variáveis de uso normal.</summary>
    public static IReadOnlyList<LoadCaseEntry> LiveCases(ModelDocument d) =>
        CombinationEdits.PartialKeys(d) is var partial
            ? d.LoadCases.Where(c => c.Nature == LoadNature.Variable && c.Occurrence == LoadOccurrence.Normal && c.Imperfection is null && !partial.Contains(c.Key)).ToList() : [];

    /// <summary>
    /// Lance entre duas vigas horizontais e paralelas, na perpendicular delas, a partir de <see cref="StairSpec.Offset"/> do início
    /// da de baixo. Mensagem no lugar do lance quando as duas não servem.
    /// </summary>
    public static (StairRun? Stair, string? Error) Between(ModelDocument d, int beamA, int beamB, StairSpec spec, int? id = null)
    {
        if (!d.Members.TryGetValue(beamA, out var a) || !d.Members.TryGetValue(beamB, out var b))
            return (null, $"A barra {(d.Members.ContainsKey(beamA) ? beamB : beamA)} não existe.");
        if (!LineSupports.IsHorizontal(a) || !LineSupports.IsHorizontal(b))
            return (null, $"A barra {(LineSupports.IsHorizontal(a) ? beamB : beamA)} não é uma viga horizontal.");
        var (lower, upper) = a.Start.Z <= b.Start.Z ? (a, b) : (b, a);
        var along = Direction(lower);
        if (Math.Abs(Vector3.Cross(along, Direction(upper)).Z) > 0.05)
            return (null, $"As vigas {lower.Id} e {upper.Id} não são paralelas.");
        if (!(spec.Riser > 0))
            return (null, "O espelho precisa ser maior que zero.");
        var start = Point(lower.Start) + along * (spec.Offset + spec.Width / 2);
        var toUpper = Point(upper.Start) - start;
        var end = start + (toUpper - along * Vector3.Dot(toUpper, along));
        if (double.Hypot(end.X - start.X, end.Y - start.Y) < 0.05)
            return (null, $"As vigas {lower.Id} e {upper.Id} estão uma sobre a outra em planta.");
        var stair = new StairRun(id ?? NextId(d), start, end, spec.Width, Math.Max((int)Math.Round((end.Z - start.Z) / spec.Riser), 2), spec.Thickness)
        {
            StartLanding = spec.StartLanding, EndLanding = spec.EndLanding, Finish = spec.Finish, Live = spec.Live, Fck = spec.Fck, BarDiameter = spec.BarDiameter,
        };
        return stair.Validate() is [var error, ..] ? (null, error) : (stair, null);

        static Vector3 Point(Node n) => new(n.X, n.Y, n.Z);
        static Vector3 Direction(Member m) => new Vector3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, 0).Normalized();
    }

    /// <summary>As duas pontas da escada (a de baixo primeiro), com a reação e quem a recebe; no terreno, nada recebe nem falta.</summary>
    public static IReadOnlyList<StairEnd> Ends(ModelDocument d, StairRun stair)
    {
        var (dead, live) = (stair.Reactions(1, 0), stair.Reactions(0, 1));
        return [End(false, dead.Start, live.Start), End(true, dead.End, live.End)];

        StairEnd End(bool end, double g, double q)
        {
            if (!end && stair.OnGround)
                return new(g, q, [], 0);
            var on = LineSupports.Of(d.Members.Values, d.Plates.Values, stair, end);
            return new(g, q, on, stair.Width - on.Sum(s => s.To - s.From) is > 0.025 and var missing ? missing : 0);
        }
    }

    private static LoadCaseEntry Without(LoadCaseEntry c, int id) => c with { Loads = c.Loads.RemoveAll(l => l is StairLoad s && s.Stair == id) };

    private static ModelDocument Ensure(ModelDocument d, string name, LoadNature nature)
    {
        if (d.LoadCases.FirstOrDefault(c => Same(c.Name, name)) is not { } c)
            return PropertyEdits.AddLoadCase(name.Trim(), nature).Apply(d);
        return c.Nature == nature ? d
            : throw new InvalidOperationException($"O caso \"{c.Name}\" não é {(nature == LoadNature.Permanent ? "permanente" : "variável")}: escolha outro para a escada.");
    }

    private static bool Same(string a, string b) => string.Equals(a, b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
