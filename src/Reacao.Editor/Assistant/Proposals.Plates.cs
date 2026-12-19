using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Acrescenta uma laje ou uma parede (formato 17, ADR 0241) pelo contorno: <c>Contorno</c> com os cantos [x, y, z] em m,
/// <c>Espessura</c> em m, <c>Material</c> do modelo ou do catálogo, <c>Malha</c> em m e <c>Elemento</c> "laje" ou "parede". A
/// parede precisa estar num plano vertical (quem confere é o <see cref="Plate.Validate"/>). A malha é gerada no cálculo.
/// </summary>
public sealed record PlateOp(IReadOnlyList<double[]> Contorno, double Espessura, string Material, double Malha = 0.5,
    string Elemento = "laje") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var outline = Outline();
        Probe(d);
        var kind = Kind() == PlateKind.Wall ? "parede" : "laje";
        return [new ProposalChange($"{kind} nova", "—",
            $"{outline.Count} cantos {string.Join(" ", outline.Select(P))}; espessura {F(Espessura)} m; " +
            $"{Label(ResolveMaterial(d, Material))}; malha {F(Malha)} m")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var add = PlateEdits.AddPlate(Outline(), new PlateSpec(Espessura, ResolveMaterial(d, Material), Malha));
        if (Kind() == PlateKind.Slab)
            return add;
        return new EditCommand("edit.addWall", doc =>
        {
            var next = add.Apply(doc);
            var id = next.Plates.Keys.Max();
            var wall = next.Plates[id] with { Kind = PlateKind.Wall };
            if (wall.Validate() is { Count: > 0 } errors)
                throw new InvalidOperationException(errors[0]);
            return next with { Plates = next.Plates.SetItem(id, wall) };
        }, Contorno.Count);
    }

    // Aplica numa cópia para recusar já na proposta o contorno torto ou a parede fora do prumo.
    private void Probe(ModelDocument d)
    {
        try
        {
            ToEdit(d).Apply(d);
        }
        catch (InvalidOperationException e)
        {
            throw new ProposalException(e.Message.StartsWith("plate.error.", StringComparison.Ordinal) ? e.Message switch
            {
                "plate.error.points" => "O contorno precisa de pelo menos 3 cantos.",
                "plate.error.values" => "Espessura e malha precisam ser maiores que zero.",
                "plate.error.collinear" => "Os cantos do contorno estão alinhados.",
                _ => "Os cantos do contorno não estão no mesmo plano.",
            } : e.Message);
        }
    }

    private List<Vec3> Outline()
    {
        if (Contorno is null || Contorno.Any(p => p is not { Length: 3 }))
            throw new ProposalException("Cada canto do contorno é [x, y, z] em m.");
        Finite("Contorno", [.. Contorno.SelectMany(p => p), Espessura, Malha]);
        return [.. Contorno.Select(p => new Vec3(p[0], p[1], p[2]))];
    }

    private PlateKind Kind() => Plain(Elemento) switch
    {
        "laje" or "slab" or "" => PlateKind.Slab,
        "parede" or "wall" => PlateKind.Wall,
        _ => throw new ProposalException($"Elemento \"{Elemento}\" desconhecido: use laje ou parede."),
    };
}

/// <summary>
/// Troca a cor de um caso de carga (formato 17, ADR 0241): <c>Cor</c> em #RRGGBB, ou nula para voltar à cor automática.
/// </summary>
public sealed record CaseColorOp(string Caso, string? Cor) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        return [new ProposalChange($"cor do caso {c.Name}", c.Color ?? "automática", Value() ?? "automática")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var key = Case(d).Key;
        var color = Value();
        return new EditCommand("edit.setCaseColor", doc =>
        {
            var c = doc.LoadCases.Single(x => x.Key == key);
            return doc with { LoadCases = doc.LoadCases.Replace(c, c with { Color = color }) };
        }, Caso);
    }

    private LoadCaseEntry Case(ModelDocument d) =>
        d.LoadCases.FirstOrDefault(c => Plain(c.Name) == Plain(Caso))
        ?? throw new ProposalException($"Caso \"{Caso}\" não está no modelo.");

    private string? Value()
    {
        if (string.IsNullOrWhiteSpace(Cor) || Plain(Cor) is "automatica" or "auto")
            return null;
        return LayerEdits.IsColor(Cor.Trim()) ? Cor.Trim().ToUpperInvariant()
            : throw new ProposalException($"Cor \"{Cor}\" inválida: use #RRGGBB (por exemplo #FF8800) ou automática.");
    }
}
