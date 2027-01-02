using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Trecho de parede sobre uma viga: posições a partir do início da barra (m) e peso (kN/m, positivo para baixo).</summary>
/// <remarks><c>Item</c>: item da biblioteca de cargas de onde veio o peso por área (a altura efetiva vira o fator da origem).</remarks>
public sealed record WallOnBeam(int Barra, double De, double Ate, double Peso)
{
    public string? Item { get; init; }
}

/// <summary>Trecho de parede sobre a laje, sem viga embaixo: pontas em planta (m) e peso (kN/m, positivo para baixo).</summary>
public sealed record WallOnSlab(int Laje, double X1, double Y1, double X2, double Y2, double Peso)
{
    public string? Item { get; init; }
}

/// <summary>
/// Peso das paredes apoiadas num nível (cota da viga ou da laje que as recebe), num caso permanente só delas, criado aqui se
/// não existe. Troca as cargas que o caso já tem nas vigas e nas lajes desse nível: propor de novo não soma a parede duas vezes.
/// </summary>
public sealed record WallLoadsOp(string Caso, double Cota, IReadOnlyList<WallOnBeam> Vigas, IReadOnlyList<WallOnSlab> Lajes) : ProposalOperation
{
    private const double SameLevel = 0.01;

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Check(d);
        var changes = new List<ProposalChange>();
        if (c is null)
            changes.Add(new ProposalChange($"caso {Caso.Trim()}", "—", "permanente"));
        else if (c.Loads.Count(l => At(d, l, Cota)) is > 0 and var old)
            changes.Add(new ProposalChange($"caso {c.Name}, nível {F(Cota)} m", $"{old} carga(s)", "trocadas pelas desta proposta"));
        changes.AddRange((Vigas ?? []).Select(v => new ProposalChange($"caso {Caso.Trim()}, barra {v.Barra}, parede", "—",
            $"{F(v.Peso)} kN/m para baixo" + (Whole(d.Members[v.Barra], v) ? "" : $", de {F(v.De)} a {F(v.Ate)} m"))));
        changes.AddRange((Lajes ?? []).Select(l => new ProposalChange($"caso {Caso.Trim()}, laje {l.Laje}, parede", "—",
            $"{F(l.Peso)} kN/m para baixo, de ({F(l.X1)}; {F(l.Y1)}) a ({F(l.X2)}; {F(l.Y2)})")));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Check(d);
        return new EditCommand("edit.addMemberLoads", doc =>
        {
            if (Check(doc) is null)
                doc = new AddLoadCaseOp(Caso, "permanente").ToEdit(doc).Apply(doc);
            var i = doc.LoadCases.FindIndex(c => Same(c.Name, Caso));
            var c = doc.LoadCases[i];
            return doc with { LoadCases = doc.LoadCases.SetItem(i, c with { Loads = c.Loads.RemoveAll(l => At(doc, l, Cota)).AddRange(Loads(doc)) }) };
        }, (Vigas?.Count ?? 0) + (Lajes?.Count ?? 0));
    }

    /// <summary>As cargas do núcleo que a operação lança.</summary>
    internal IEnumerable<object> Loads(ModelDocument d)
    {
        foreach (var v in Vigas ?? [])
        {
            var m = d.Members[v.Barra];
            yield return Whole(m, v) ? new MemberUniformLoad(m, LoadDirection.GlobalZ, -v.Peso) { Source = Source(v.Item, v.Peso) }
                : new MemberDistributedLoad(m, LoadDirection.GlobalZ, -v.Peso, -v.Peso, Math.Max(v.De, 0), Math.Min(v.Ate, m.Length)) { Source = Source(v.Item, v.Peso) };
        }

        foreach (var l in Lajes ?? [])
        {
            var z = d.Plates[l.Laje].Outline[0].Z;
            yield return new PlateLineLoad(l.Laje, new Vector3(l.X1, l.Y1, z), new Vector3(l.X2, l.Y2, z), -l.Peso) { Source = Source(l.Item, l.Peso) };
        }
    }

    // Como o Identificar da conferência: o fator (altura efetiva da parede) sai do peso lançado.
    private static LoadSource? Source(string? item, double weight) =>
        Catalog.LoadLibrary.Nbr.FirstOrDefault(i => i.Id == item) is { Unit: "kN/m²" } x ? x.Source(Math.Round(weight / x.Value, 3)) : null;

    /// <summary>Cota da viga ou da laje que recebe a carga; nula para as outras cargas.</summary>
    internal static double? Level(ModelDocument d, object load) =>
        ModelEdits.MemberOf(load) is { } m && d.Members.TryGetValue(m, out var member) ? member.Start.Z
        : load is PlateLineLoad l && d.Plates.TryGetValue(l.Plate, out var plate) ? plate.Outline[0].Z : null;

    internal static bool At(ModelDocument d, object load, double z) => Level(d, load) is { } at && Math.Abs(at - z) <= SameLevel;

    private static bool Whole(Member m, WallOnBeam v) => v.De <= 0.02 && v.Ate >= m.Length - 0.02;

    private static bool Same(string a, string b) => string.Equals(a, b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private LoadCaseEntry? Check(ModelDocument d)
    {
        if (string.IsNullOrWhiteSpace(Caso))
            throw new ProposalException("Dê um nome ao caso das paredes.");
        Finite("Cota", Cota);
        foreach (var v in Vigas ?? [])
        {
            if (!d.Members.TryGetValue(v.Barra, out var m))
                throw new ProposalException($"A barra {v.Barra} não existe.");
            Finite("Carga de parede", v.De, v.Ate, v.Peso);
            if (v.Peso <= 0 || v.De < -0.02 || v.Ate > m.Length + 0.02 || v.Ate - v.De < 1e-3)
                throw new ProposalException($"Parede na barra {v.Barra}: o trecho de {F(v.De)} a {F(v.Ate)} m precisa caber na barra ({F(m.Length)} m) e o peso, ser positivo.");
        }

        foreach (var l in Lajes ?? [])
        {
            if (!d.Plates.ContainsKey(l.Laje))
                throw new ProposalException($"A laje {l.Laje} não existe.");
            Finite("Carga de parede", l.X1, l.Y1, l.X2, l.Y2, l.Peso);
            if (l.Peso <= 0 || double.Hypot(l.X2 - l.X1, l.Y2 - l.Y1) < 1e-3)
                throw new ProposalException($"Parede na laje {l.Laje}: o trecho precisa de comprimento e o peso, ser positivo.");
        }

        var c = d.LoadCases.FirstOrDefault(x => Same(x.Name, Caso));
        if (c is { Nature: not LoadNature.Permanent })
            throw new ProposalException($"O caso \"{c.Name}\" não é permanente: use outro nome para o caso das paredes.");
        return c;
    }
}
